using System.Security.Cryptography;
using System.Text;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Linux.Providers;

/// <summary>@reboot entries in the user crontab and in /etc/crontab + /etc/cron.d.</summary>
internal sealed class CronRebootSource : ILinuxStartupSource
{
    public string Key => "cron";

    public bool IsAvailable => CommandRunner.Exists("crontab") || File.Exists("/etc/crontab");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var result = new List<StartupItem>();

        var userText = (await CommandRunner.RunAsync("crontab", ["-l"], cancellationToken: cancellationToken)
            .ConfigureAwait(false)).StdOut;

        var lineNumber = 0;
        foreach (var raw in userText.Split('\n'))
        {
            lineNumber++;
            if (!IsRebootLine(raw)) continue;
            result.Add(Build(raw, StartupScope.User, file: null, lineNumber, command: CommandOf(raw, system: false)));
        }

        foreach (var file in SystemCronFiles())
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch
            {
                continue;
            }

            var number = 0;
            foreach (var raw in text.Split('\n'))
            {
                number++;
                if (!IsRebootLine(raw)) continue;
                result.Add(Build(raw, StartupScope.System, file, number, CommandOf(raw, system: true)));
            }
        }

        return result;
    }

    public async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        var key = KeyOf(item);
        var scope = item.Metadata.GetValueOrDefault("scope");

        if (scope == "user")
        {
            var current = await CommandRunner.RunAsync("crontab", ["-l"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var text = current.StdOut;
            var updated = ToggleLine(text, key, system: false, enabled);
            if (updated is null) return OperationResult.Fail("没有在 crontab 中找到该条目。");

            var write = await CommandRunner.RunAsync(
                "crontab", ["-"], standardInput: updated, cancellationToken: cancellationToken).ConfigureAwait(false);
            return write.Success
                ? OperationResult.Ok(enabled ? "已启用该 cron 条目" : "已禁用该 cron 条目")
                : OperationResult.Fail(Detail(write));
        }

        var file = item.Metadata.GetValueOrDefault("file");
        if (string.IsNullOrWhiteSpace(file)) return OperationResult.Fail("找不到 cron 文件。");

        var content = PathUtil.ReadTextOrNull(file);
        if (content is null) return OperationResult.Fail("无法读取 cron 文件（可能需要 root）。");

        var changed = ToggleLine(content, key, system: true, enabled);
        if (changed is null) return OperationResult.Fail("没有在文件中找到该条目。");

        return PathUtil.WriteText(file, changed)
            ? OperationResult.Ok(enabled ? "已启用该 cron 条目" : "已禁用该 cron 条目")
            : OperationResult.Fail("写入失败（需要 root）。");
    }

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var command = item.Metadata.GetValueOrDefault("command");
        if (string.IsNullOrWhiteSpace(command)) return Task.FromResult(OperationResult.Fail("无法解析命令。"));

        return Task.FromResult(RunShell(command));
    }

    public Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("cron 条目没有可停止的进程。"));

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var key = KeyOf(item);
        var scope = item.Metadata.GetValueOrDefault("scope");

        if (scope == "user")
        {
            var text = CommandRunner.RunAsync("crontab", ["-l"], cancellationToken: cancellationToken)
                .GetAwaiter().GetResult().StdOut;
            var updated = RemoveLine(text, key, system: false);
            if (updated is null) return Task.FromResult(OperationResult.Fail("没有找到该条目。"));

            var write = CommandRunner.RunAsync("crontab", ["-"], standardInput: updated, cancellationToken: cancellationToken)
                .GetAwaiter().GetResult();
            return Task.FromResult(write.Success
                ? OperationResult.Ok("已删除该 cron 条目")
                : OperationResult.Fail(Detail(write)));
        }

        var file = item.Metadata.GetValueOrDefault("file");
        if (string.IsNullOrWhiteSpace(file)) return Task.FromResult(OperationResult.Fail("找不到 cron 文件。"));

        var content = PathUtil.ReadTextOrNull(file);
        if (content is null) return Task.FromResult(OperationResult.Fail("无法读取 cron 文件。"));

        var changed = RemoveLine(content, key, system: true);
        if (changed is null) return Task.FromResult(OperationResult.Fail("没有找到该条目。"));

        return Task.FromResult(PathUtil.WriteText(file, changed)
            ? OperationResult.Ok("已删除该 cron 条目")
            : OperationResult.Fail("写入失败（需要 root）。"));
    }

    public bool CanStart(StartupItem item) => item.Metadata.ContainsKey("command");

    public bool CanStop(StartupItem item) => false;

    public bool CanToggle(StartupItem item) => true;

    public bool CanDelete(StartupItem item) => true;

    private static StartupItem Build(string raw, StartupScope scope, string? file, int line, string command)
    {
        // The id must survive enable/disable, so hash the command (which does
        // not change when the line is commented out) rather than the raw line.
        var key = command.Trim();
        var hash = Hash(key);
        return new StartupItem
        {
            Id = scope == StartupScope.User ? $"cron:user:{hash}" : $"cron:sys:{Hash(file ?? string.Empty)}:{hash}",
            Name = Trim(command, 72),
            Source = StartupSource.CronReboot,
            Scope = scope,
            CommandLine = command,
            ExecutablePath = PathUtil.ExecutableOf(command),
            Enabled = !raw.TrimStart().StartsWith('#'),
            State = StartupRunState.Unknown,
            Details = file is null ? "用户 crontab" : file,
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "cron",
                ["scope"] = scope == StartupScope.User ? "user" : "system",
                ["raw"] = raw,
                ["file"] = file ?? string.Empty,
                ["line"] = line.ToString(),
                ["command"] = command,
                ["key"] = key
            }
        };
    }

    private static bool IsRebootLine(string raw)
    {
        var text = raw.TrimStart();
        if (text.StartsWith('#')) text = text[1..].TrimStart();
        return text.StartsWith("@reboot", StringComparison.OrdinalIgnoreCase);
    }

    private static string CommandOf(string raw, bool system)
    {
        var text = raw.TrimStart();
        if (text.StartsWith('#')) text = text[1..].TrimStart();
        if (!text.StartsWith("@reboot", StringComparison.OrdinalIgnoreCase)) return string.Empty;

        var rest = text["@reboot".Length..].TrimStart();
        if (system)
        {
            var space = rest.IndexOf(' ');
            rest = space < 0 ? string.Empty : rest[(space + 1)..].TrimStart();
        }

        return rest;
    }

    private static string KeyOf(StartupItem item)
        => item.Metadata.GetValueOrDefault("key")
           ?? item.Metadata.GetValueOrDefault("command")
           ?? string.Empty;

    private static string? ToggleLine(string text, string key, bool system, bool enabled)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var index = lines.FindIndex(l =>
            IsRebootLine(l) && string.Equals(CommandOf(l, system).Trim(), key, StringComparison.Ordinal));

        if (index < 0) return null;

        var line = lines[index];
        var trimmed = line.TrimStart();
        var indented = line[..(line.Length - trimmed.Length)];
        var commented = trimmed.StartsWith('#');

        if (enabled && commented)
        {
            lines[index] = indented + trimmed[1..].TrimStart();
        }
        else if (!enabled && !commented)
        {
            lines[index] = indented + "# " + trimmed;
        }

        return string.Join('\n', lines);
    }

    private static string? RemoveLine(string text, string key, bool system)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var removed = lines.RemoveAll(l =>
            IsRebootLine(l) && string.Equals(CommandOf(l, system).Trim(), key, StringComparison.Ordinal));

        return removed > 0 ? string.Join('\n', lines) : null;
    }

    private static IEnumerable<string> SystemCronFiles()
    {
        if (File.Exists("/etc/crontab")) yield return "/etc/crontab";

        if (Directory.Exists("/etc/cron.d"))
        {
            foreach (var file in Directory.EnumerateFiles("/etc/cron.d"))
            {
                var name = Path.GetFileName(file);
                if (name.Contains('.')) continue;
                yield return file;
            }
        }
    }

    private static OperationResult RunShell(string command)
    {
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(command);
            using var process = System.Diagnostics.Process.Start(info);
            return process is not null
                ? OperationResult.Ok("已在后台执行该命令")
                : OperationResult.Fail("无法启动命令。");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(ex.Message);
        }
    }

    private static string Hash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes)[..12].ToLowerInvariant();
    }

    private static string Trim(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";

    private static string Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(text) ? $"失败（退出码 {result.ExitCode}）" : text.Trim();
    }
}
