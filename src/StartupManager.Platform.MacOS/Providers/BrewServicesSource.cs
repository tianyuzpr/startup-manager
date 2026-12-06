using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.MacOS.Providers;

/// <summary>Services registered with Homebrew's service manager.</summary>
internal sealed class BrewServicesSource : IMacStartupSource
{
    public string Key => "brew";

    public bool IsAvailable => CommandRunner.Exists("brew");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var result = await CommandRunner.RunAsync(
            "brew", ["services", "list"], timeoutMs: 20_000, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success) return [];

        var items = new List<StartupItem>();
        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (parts[0].Equals("Name", StringComparison.OrdinalIgnoreCase)) continue;

            var name = parts[0];
            var status = parts[1];
            var running = status.Equals("started", StringComparison.OrdinalIgnoreCase);
            var stopped = status.Equals("stopped", StringComparison.OrdinalIgnoreCase);

            items.Add(new StartupItem
            {
                Id = "brew:" + name,
                Name = name,
                Source = StartupSource.BrewService,
                Scope = StartupScope.User,
                CommandLine = string.Empty,
                Enabled = !stopped,
                State = running ? StartupRunState.Running : StartupRunState.NotRunning,
                Details = $"brew services · {status}",
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = Key,
                    ["name"] = name
                }
            });
        }

        return items;
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("Homebrew 服务请使用启动/停止操作。"));

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync(
            "brew", ["services", "start", name], timeoutMs: 30_000, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已启动 {name}") : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var result = await CommandRunner.RunAsync(
            "brew", ["services", "stop", name], timeoutMs: 30_000, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已停止 {name}") : OperationResult.Fail(Detail(result));
    }

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("Homebrew 服务请使用 brew uninstall 卸载。"));

    public bool CanStart(StartupItem item) => item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => false;

    public bool CanDelete(StartupItem item) => false;

    private static string Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(text) ? $"失败（退出码 {result.ExitCode}）" : text.Trim();
    }
}
