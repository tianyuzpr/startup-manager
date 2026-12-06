using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Bsd.Providers;

/// <summary>OpenBSD services managed through rcctl.</summary>
internal sealed class OpenBsdRcctlSource : IBsdStartupSource
{
    public string Key => "openbsd-rcctl";

    public bool IsAvailable => CommandRunner.Exists("rcctl");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var all = await ReadListAsync("all", cancellationToken).ConfigureAwait(false);
        if (all.Count == 0) return [];

        var enabled = await ReadSetAsync("on", cancellationToken).ConfigureAwait(false);
        var running = await ReadSetAsync("started", cancellationToken).ConfigureAwait(false);

        return all.Select(name => new StartupItem
        {
            Id = "openbsd-rcctl:" + name,
            Name = name,
            Source = StartupSource.OpenBsdRcctl,
            Scope = StartupScope.System,
            CommandLine = string.Empty,
            Enabled = enabled.Contains(name),
            State = running.Contains(name) ? StartupRunState.Running : StartupRunState.NotRunning,
            Details = "rcctl 服务",
            IsProtected = false,
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = Key,
                ["name"] = name
            }
        }).ToList();
    }

    public async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync(
            "rcctl", [enabled ? "enable" : "disable", name], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success
            ? OperationResult.Ok(enabled ? $"已启用 {name}" : $"已禁用 {name}")
            : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync("rcctl", ["start", name], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已启动 {name}") : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync("rcctl", ["stop", name], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已停止 {name}") : OperationResult.Fail(Detail(result));
    }

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("rcctl 服务由系统软件包管理，不能在此删除。"));

    public bool CanStart(StartupItem item) => item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => true;

    public bool CanDelete(StartupItem item) => false;

    private static async Task<List<string>> ReadListAsync(string what, CancellationToken cancellationToken)
    {
        var result = await CommandRunner.RunAsync("rcctl", ["ls", what], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success
            ? result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : [];
    }

    private static async Task<HashSet<string>> ReadSetAsync(string what, CancellationToken cancellationToken)
    {
        var list = await ReadListAsync(what, cancellationToken).ConfigureAwait(false);
        return list.ToHashSet(StringComparer.Ordinal);
    }

    private static string Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(text) ? $"失败（退出码 {result.ExitCode}）" : text.Trim();
    }
}
