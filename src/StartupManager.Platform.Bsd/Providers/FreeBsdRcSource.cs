using System.Text.RegularExpressions;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Bsd.Providers;

/// <summary>FreeBSD-style rc.d services driven by /etc/rc.conf.</summary>
internal sealed class FreeBsdRcSource : IBsdStartupSource
{
    private const string RcConf = "/etc/rc.conf";
    private const string RcConfLocal = "/etc/rc.conf.local";

    private static readonly HashSet<string> Protected = new(StringComparer.Ordinal)
    {
        "sshd", "network", "netif", "devfs", "fsck", "root", "var", "tmp",
        "syslogd", "cron", "dbus", "moused", "ntpd", "pf", "ipfw"
    };

    public string Key => "freebsd-rc";

    public bool IsAvailable => File.Exists(RcConf) && Directory.Exists("/etc/rc.d");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var enabledMap = ReadEnabledMap();
        var scripts = Scripts();
        var result = new List<StartupItem>();

        var index = 0;
        foreach (var path in scripts)
        {
            var name = Path.GetFileName(path);
            var enabled = enabledMap.GetValueOrDefault(name);

            var state = StartupRunState.Unknown;
            if (enabled && index++ < 60)
            {
                var status = await CommandRunner.RunAsync(
                    "service", [name, "status"], timeoutMs: 3000, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                state = status.ExitCode == 0 ? StartupRunState.Running : StartupRunState.NotRunning;
            }

            var isProtected = Protected.Contains(name);

            result.Add(new StartupItem
            {
                Id = "freebsd-rc:" + name,
                Name = name,
                Source = StartupSource.FreeBsdRc,
                Scope = StartupScope.System,
                CommandLine = path,
                ExecutablePath = path,
                Enabled = enabled,
                State = state,
                Details = "/etc/rc.d 服务脚本",
                IsProtected = isProtected,
                ProtectionReason = isProtected ? "系统关键服务，禁止在此修改。" : null,
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = Key,
                    ["name"] = name
                }
            });
        }

        return result;
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return Task.FromResult(OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。"));

        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var ok = WriteEnabled(name, enabled);

        return Task.FromResult(ok
            ? OperationResult.Ok(enabled ? $"已启用 {name}" : $"已禁用 {name}")
            : OperationResult.Fail("无法写入 /etc/rc.conf（需要 root）。"));
    }

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync("service", [name, "start"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已启动 {name}") : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync("service", [name, "stop"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已停止 {name}") : OperationResult.Fail(Detail(result));
    }

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("rc.d 脚本由系统软件包管理，不能在此删除。"));

    public bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => !item.IsProtected;

    public bool CanDelete(StartupItem item) => false;

    private static List<string> Scripts()
    {
        var result = new List<string>();
        foreach (var dir in new[] { "/etc/rc.d", "/usr/local/etc/rc.d" })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                result.AddRange(Directory.EnumerateFiles(dir).Where(PathUtil.IsExecutable));
            }
            catch
            {
                // ignored
            }
        }

        return result.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    private static Dictionary<string, bool> ReadEnabledMap()
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var file in new[] { RcConf, RcConfLocal })
        {
            var text = PathUtil.ReadTextOrNull(file);
            if (text is null) continue;

            foreach (var line in text.Split('\n'))
            {
                var match = Regex.Match(
                    line.Trim(),
                    @"^([A-Za-z0-9_]+)_enable=(?:""?)(YES|NO|yes|no)(?:""?)\s*$");
                if (!match.Success) continue;
                map[match.Groups[1].Value] = match.Groups[2].Value.Equals("YES", StringComparison.OrdinalIgnoreCase);
            }
        }

        return map;
    }

    private static bool WriteEnabled(string name, bool enabled)
    {
        var text = PathUtil.ReadTextOrNull(RcConf) ?? string.Empty;
        var value = enabled ? "YES" : "NO";
        var pattern = $@"^(?<indent>\s*){Regex.Escape(name)}_enable=.*$";

        if (Regex.IsMatch(text, pattern, RegexOptions.Multiline))
        {
            text = Regex.Replace(
                text, pattern, "${indent}" + name + $"_enable=\"{value}\"", RegexOptions.Multiline);
        }
        else
        {
            text = text.TrimEnd() + $"\n{name}_enable=\"{value}\"\n";
        }

        return PathUtil.WriteText(RcConf, text);
    }

    private static string Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(text) ? $"失败（退出码 {result.ExitCode}）" : text.Trim();
    }
}
