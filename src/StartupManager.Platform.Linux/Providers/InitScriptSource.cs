using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Linux.Providers;

/// <summary>
/// Classic init scripts under /etc/init.d, covering SysV, OpenRC and runit.
/// Which verb to use is decided once per scan.
/// </summary>
internal sealed class InitScriptSource : ILinuxStartupSource
{
    private enum Flavor { SysV, OpenRC, Runit }

    private readonly Flavor _flavor;

    public InitScriptSource() => _flavor = DetectFlavor();

    public string Key => "init";

    public bool IsAvailable => Directory.Exists("/etc/init.d") && Scripts().Count > 0;

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var scripts = Scripts();
        var enabledSet = await EnabledAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<StartupItem>();

        var index = 0;
        foreach (var path in scripts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            var enabled = enabledSet.Contains(name);

            var state = StartupRunState.Unknown;
            if (enabled && index++ < 80)
            {
                state = await StatusAsync(name, cancellationToken).ConfigureAwait(false);
            }

            var protectedScript = LinuxProtection.IsProtectedUnit(name + ".service")
                                  || name is "networking" or "ssh" or "sshd" or "cron" or "crond";

            result.Add(new StartupItem
            {
                Id = "init:" + name,
                Name = name,
                Source = _flavor == Flavor.OpenRC ? StartupSource.OpenRC
                    : _flavor == Flavor.Runit ? StartupSource.Runit
                    : StartupSource.SysVInit,
                Scope = StartupScope.System,
                CommandLine = path,
                ExecutablePath = path,
                Enabled = enabled,
                State = state,
                Details = _flavor switch
                {
                    Flavor.OpenRC => "OpenRC 服务脚本",
                    Flavor.Runit => "runit 服务脚本",
                    _ => "SysV init 服务脚本"
                },
                IsProtected = protectedScript,
                ProtectionReason = protectedScript ? "系统关键服务，禁止在此修改。" : null,
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = Key,
                    ["name"] = name,
                    ["flavor"] = _flavor.ToString()
                }
            });
        }

        return result;
    }

    public async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");

        var name = Name(item);
        var (file, args) = _flavor switch
        {
            Flavor.OpenRC => ("rc-update", enabled ? new[] { "add", name, "default" } : new[] { "del", name, "default" }),
            Flavor.Runit => (string.Empty, Array.Empty<string>()),
            _ => (CommandRunner.Exists("update-rc.d") ? "update-rc.d" : "chkconfig",
                CommandRunner.Exists("update-rc.d")
                    ? new[] { name, enabled ? "enable" : "disable" }
                    : new[] { name, enabled ? "on" : "off" })
        };

        if (_flavor == Flavor.Runit)
        {
            var link = $"/etc/service/{name}";
            var target = $"/etc/init.d/{name}";
            try
            {
                if (enabled)
                {
                    if (!Directory.Exists("/etc/service")) return OperationResult.Fail("找不到 /etc/service。");
                    if (!File.Exists(link)) File.CreateSymbolicLink(link, target);
                }
                else if (File.Exists(link) || Directory.Exists(link))
                {
                    File.Delete(link);
                }

                return OperationResult.Ok(enabled ? $"已启用 {name}" : $"已禁用 {name}");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail($"修改 runit 服务失败：{ex.Message}");
            }
        }

        var result = await CommandRunner.RunAsync(file, args, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success
            ? OperationResult.Ok(enabled ? $"已启用 {name}" : $"已禁用 {name}")
            : OperationResult.Fail(Describe(result));
    }

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var name = Name(item);
        var (file, args) = _flavor switch
        {
            Flavor.OpenRC => ("rc-service", new[] { name, "start" }),
            Flavor.Runit => ("sv", new[] { "up", name }),
            _ => ("service", new[] { name, "start" })
        };

        var result = await CommandRunner.RunAsync(file, args, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? OperationResult.Ok($"已启动 {name}") : OperationResult.Fail(Describe(result));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var name = Name(item);
        var (file, args) = _flavor switch
        {
            Flavor.OpenRC => ("rc-service", new[] { name, "stop" }),
            Flavor.Runit => ("sv", new[] { "down", name }),
            _ => ("service", new[] { name, "stop" })
        };

        var result = await CommandRunner.RunAsync(file, args, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? OperationResult.Ok($"已停止 {name}") : OperationResult.Fail(Describe(result));
    }

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("init 脚本由系统软件包管理，不能在此删除。"));

    public bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => !item.IsProtected;

    public bool CanDelete(StartupItem item) => false;

    private static Flavor DetectFlavor()
    {
        if (CommandRunner.Exists("rc-update") || CommandRunner.Exists("rc-service")) return Flavor.OpenRC;

        if (CommandRunner.Exists("sv")
            && (Directory.Exists("/etc/service") || Directory.Exists("/var/service")))
        {
            return Flavor.Runit;
        }

        return Flavor.SysV;
    }

    private static List<string> Scripts()
    {
        try
        {
            return Directory.EnumerateFiles("/etc/init.d")
                .Where(PathUtil.IsExecutable)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private async Task<HashSet<string>> EnabledAsync(CancellationToken cancellationToken)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);

        if (_flavor == Flavor.OpenRC)
        {
            var result = await CommandRunner.RunAsync("rc-update", ["show"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (result.Success)
            {
                foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = line.Split('|')[0].Trim();
                    if (name.Length > 0) set.Add(name);
                }
            }

            return set;
        }

        if (_flavor == Flavor.Runit)
        {
            foreach (var dir in new[] { "/etc/service", "/var/service" })
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                    {
                        set.Add(Path.GetFileName(entry));
                    }
                }
                catch
                {
                    // ignored
                }
            }

            return set;
        }

        // SysV: an S?? symlink in any runlevel directory means enabled.
        for (var level = 0; level <= 6; level++)
        {
            var dir = $"/etc/rc{level}.d";
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir, "S*"))
                {
                    set.Add(Path.GetFileName(entry)[3..]);
                }
            }
            catch
            {
                // ignored
            }
        }

        return set;
    }

    private async Task<StartupRunState> StatusAsync(string name, CancellationToken cancellationToken)
    {
        var (file, args) = _flavor switch
        {
            Flavor.OpenRC => ("rc-service", new[] { name, "status" }),
            Flavor.Runit => ("sv", new[] { "status", name }),
            _ => ("service", new[] { name, "status" })
        };

        var result = await CommandRunner.RunAsync(file, args, timeoutMs: 3000, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (_flavor == Flavor.Runit)
        {
            return result.StdOut.Contains("run:", StringComparison.OrdinalIgnoreCase)
                ? StartupRunState.Running
                : StartupRunState.NotRunning;
        }

        if (result.ExitCode == 0) return StartupRunState.Running;
        if (result.ExitCode is 1 or 3) return StartupRunState.NotRunning;
        return StartupRunState.Unknown;
    }

    private static string Name(StartupItem item)
        => item.Metadata.TryGetValue("name", out var name) ? name : item.Name;

    private static string Describe(CommandResult result)
    {
        var detail = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        detail = detail.Trim();
        return string.IsNullOrEmpty(detail) ? $"操作失败（退出码 {result.ExitCode}）" : detail;
    }
}
