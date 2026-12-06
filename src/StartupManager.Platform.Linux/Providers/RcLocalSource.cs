using System.Security.Cryptography;
using System.Text;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Linux.Providers;

/// <summary>
/// Commands in /etc/rc.local. Disabled entries are kept in the file behind a
/// marker comment so the id stays stable and the entry can be re-enabled.
/// </summary>
internal sealed class RcLocalSource : ILinuxStartupSource
{
    private const string ScriptPath = "/etc/rc.local";
    private const string OffMarker = "# qihang-off: ";

    public string Key => "rclocal";

    public bool IsAvailable => File.Exists(ScriptPath);

    public Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var result = new List<StartupItem>();
        var text = PathUtil.ReadTextOrNull(ScriptPath);
        if (text is null) return Task.FromResult<IReadOnlyList<StartupItem>>(result);

        var lineNumber = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed.StartsWith("#!")) continue;
            if (trimmed.StartsWith("exit", StringComparison.OrdinalIgnoreCase)) continue;

            var enabled = true;
            var command = trimmed;

            if (trimmed.StartsWith(OffMarker, StringComparison.Ordinal))
            {
                enabled = false;
                command = trimmed[OffMarker.Length..].Trim();
            }
            else if (trimmed.StartsWith('#'))
            {
                continue; // unrelated comment
            }

            if (command.Length == 0) continue;

            result.Add(new StartupItem
            {
                Id = "rclocal:" + Hash(command),
                Name = command.Length <= 72 ? command : command[..72] + "…",
                Source = StartupSource.RcLocal,
                Scope = StartupScope.System,
                CommandLine = command,
                ExecutablePath = PathUtil.ExecutableOf(command),
                Enabled = enabled,
                State = StartupRunState.Unknown,
                Details = $"/etc/rc.local 第 {lineNumber} 行",
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = Key,
                    ["command"] = command,
                    ["line"] = lineNumber.ToString()
                }
            });
        }

        return Task.FromResult<IReadOnlyList<StartupItem>>(result);
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        var command = CommandOf(item);
        if (command.Length == 0) return Task.FromResult(OperationResult.Fail("找不到原始命令。"));

        var text = PathUtil.ReadTextOrNull(ScriptPath);
        if (text is null) return Task.FromResult(OperationResult.Fail("无法读取 /etc/rc.local。"));

        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var index = lines.FindIndex(l => string.Equals(CommandOfLine(l), command, StringComparison.Ordinal));
        if (index < 0) return Task.FromResult(OperationResult.Fail("没有找到该命令。"));

        var line = lines[index];
        var trimmed = line.TrimStart();
        var indent = line[..(line.Length - trimmed.Length)];
        lines[index] = enabled ? indent + command : indent + OffMarker + command;

        return Task.FromResult(PathUtil.WriteText(ScriptPath, string.Join('\n', lines))
            ? OperationResult.Ok(enabled ? "已启用该 rc.local 命令" : "已禁用该 rc.local 命令")
            : OperationResult.Fail("写入失败（需要 root）。"));
    }

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var command = CommandOf(item);
        if (command.Length == 0) return Task.FromResult(OperationResult.Fail("无法解析命令。"));

        return Task.FromResult(RunShell(command));
    }

    public Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("rc.local 命令没有可停止的进程。"));

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var command = CommandOf(item);
        if (command.Length == 0) return Task.FromResult(OperationResult.Fail("找不到原始命令。"));

        var text = PathUtil.ReadTextOrNull(ScriptPath);
        if (text is null) return Task.FromResult(OperationResult.Fail("无法读取 /etc/rc.local。"));

        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var removed = lines.RemoveAll(l => string.Equals(CommandOfLine(l), command, StringComparison.Ordinal));

        return Task.FromResult(removed > 0 && PathUtil.WriteText(ScriptPath, string.Join('\n', lines))
            ? OperationResult.Ok("已移除该 rc.local 命令")
            : OperationResult.Fail("没有找到该命令，或写入失败（需要 root）。"));
    }

    public bool CanStart(StartupItem item) => true;

    public bool CanStop(StartupItem item) => false;

    public bool CanToggle(StartupItem item) => true;

    public bool CanDelete(StartupItem item) => false;

    private static string CommandOf(StartupItem item)
        => item.Metadata.GetValueOrDefault("command") ?? string.Empty;

    private static string? CommandOfLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.StartsWith(OffMarker, StringComparison.Ordinal))
        {
            return trimmed[OffMarker.Length..].Trim();
        }

        if (trimmed.StartsWith('#')) return null;
        return trimmed;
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
}
