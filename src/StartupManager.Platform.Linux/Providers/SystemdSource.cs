using System.Text;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Linux.Providers;

internal sealed class SystemdSource : ILinuxStartupSource
{
    public string Key => "systemd";

    public bool IsAvailable => CommandRunner.Exists("systemctl");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var items = new List<StartupItem>();
        items.AddRange(await ScanScopeAsync(user: false, cancellationToken).ConfigureAwait(false));
        items.AddRange(await ScanScopeAsync(user: true, cancellationToken).ConfigureAwait(false));
        return items;
    }

    private async Task<List<StartupItem>> ScanScopeAsync(bool user, CancellationToken cancellationToken)
    {
        var result = new List<StartupItem>();
        var prefix = user ? new[] { "--user" } : Array.Empty<string>();

        var files = await CommandRunner.RunAsync(
            "systemctl",
            prefix.Concat(["--type=service", "list-unit-files", "--no-legend", "--no-pager"]),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!files.Success) return result;

        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in files.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !parts[0].EndsWith(".service", StringComparison.Ordinal)) continue;
            states[parts[0]] = parts[1];
        }

        if (states.Count == 0) return result;

        var running = new HashSet<string>(StringComparer.Ordinal);
        var units = await CommandRunner.RunAsync(
            "systemctl",
            prefix.Concat(["--type=service", "list-units", "--state=running", "--no-legend", "--no-pager"]),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (units.Success)
        {
            foreach (var line in units.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0) running.Add(parts[0]);
            }
        }

        foreach (var (unit, state) in states)
        {
            var unitPath = ResolveUnitPath(unit, user);
            var (description, execStart) = ReadUnit(unitPath);
            var protectedUnit = LinuxProtection.IsProtectedUnit(unit);

            result.Add(new StartupItem
            {
                Id = (user ? "systemd-user:" : "systemd:") + unit,
                Name = unit,
                Source = user ? StartupSource.SystemdUser : StartupSource.Systemd,
                Scope = user ? StartupScope.User : StartupScope.System,
                CommandLine = execStart,
                ExecutablePath = PathUtil.ExecutableOf(execStart),
                Enabled = state is "enabled" or "enabled-runtime",
                State = running.Contains(unit) ? StartupRunState.Running : StartupRunState.NotRunning,
                Details = description,
                IsProtected = protectedUnit,
                ProtectionReason = LinuxProtection.ReasonFor(unit),
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = Key,
                    ["unit"] = unit,
                    ["scope"] = user ? "user" : "system",
                    ["unitPath"] = unitPath ?? string.Empty
                }
            });
        }

        return result;
    }

    public async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");

        var (user, unit) = Read(item);
        var args = new List<string>();
        if (user) args.Add("--user");
        args.Add(enabled ? "enable" : "disable");
        args.Add(unit);

        var result = await CommandRunner.RunAsync("systemctl", args, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success
            ? OperationResult.Ok(enabled ? $"已启用 {unit}" : $"已禁用 {unit}")
            : OperationResult.Fail(ErrorMessage(result, unit));
    }

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var (user, unit) = Read(item);
        var args = new List<string>();
        if (user) args.Add("--user");
        args.Add("start");
        args.Add(unit);

        var result = await CommandRunner.RunAsync("systemctl", args, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? OperationResult.Ok($"已启动 {unit}") : OperationResult.Fail(ErrorMessage(result, unit));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var (user, unit) = Read(item);
        var args = new List<string>();
        if (user) args.Add("--user");
        args.Add("stop");
        args.Add(unit);

        var result = await CommandRunner.RunAsync("systemctl", args, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? OperationResult.Ok($"已停止 {unit}") : OperationResult.Fail(ErrorMessage(result, unit));
    }

    public async Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");

        var (user, unit) = Read(item);
        var path = item.Metadata.TryGetValue("unitPath", out var p) ? p : string.Empty;

        // Only files the administrator added under /etc can be removed safely.
        var allowed = !user && path.StartsWith("/etc/systemd/system/", StringComparison.Ordinal);
        if (!allowed) return OperationResult.Fail("该单元属于系统软件包，不能在此删除。");

        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"删除失败：{ex.Message}");
        }

        await CommandRunner.RunAsync("systemctl", ["daemon-reload"], cancellationToken: cancellationToken).ConfigureAwait(false);
        return OperationResult.Ok($"已删除 {unit}");
    }

    public bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => !item.IsProtected;

    public bool CanDelete(StartupItem item)
        => !item.IsProtected
           && item.Scope == StartupScope.System
           && item.Metadata.TryGetValue("unitPath", out var path)
           && path.StartsWith("/etc/systemd/system/", StringComparison.Ordinal);

    private static (bool User, string Unit) Read(StartupItem item)
    {
        var user = item.Metadata.TryGetValue("scope", out var scope) && scope == "user";
        var unit = item.Metadata.TryGetValue("unit", out var value) ? value : item.Name;
        return (user, unit);
    }

    private static string ErrorMessage(CommandResult result, string unit)
    {
        var detail = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        detail = detail.Trim();
        return string.IsNullOrEmpty(detail) ? $"操作 {unit} 失败（退出码 {result.ExitCode}）" : detail;
    }

    private static string? ResolveUnitPath(string unit, bool user)
    {
        var candidates = user
            ? new[]
            {
                Path.Combine(PathUtil.Home, ".config/systemd/user", unit),
                $"/etc/systemd/user/{unit}",
                $"/usr/lib/systemd/user/{unit}"
            }
            : new[]
            {
                $"/etc/systemd/system/{unit}",
                $"/run/systemd/system/{unit}",
                $"/usr/lib/systemd/system/{unit}",
                $"/lib/systemd/system/{unit}"
            };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static (string? Description, string ExecStart) ReadUnit(string? path)
    {
        if (path is null) return (null, string.Empty);

        try
        {
            string? description = null;
            var exec = new StringBuilder();
            var inExec = false;

            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.StartsWith("Description=", StringComparison.Ordinal))
                {
                    description = line["Description=".Length..].Trim();
                }
                else if (line.StartsWith("ExecStart=", StringComparison.Ordinal))
                {
                    exec.Append(line["ExecStart=".Length..].Trim());
                    inExec = true;
                }
                else if (inExec && raw.EndsWith('\\'))
                {
                    exec.Append(' ').Append(line.TrimEnd('\\').Trim());
                }
                else if (inExec)
                {
                    inExec = false;
                }
            }

            return (description, exec.ToString());
        }
        catch
        {
            return (null, string.Empty);
        }
    }
}
