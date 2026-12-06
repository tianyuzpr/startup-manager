using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;

namespace StartupManager.Platform.MacOS;

public sealed class MacStartupPlatform : StartupPlatformBase
{
    private readonly IMacStartupSource[] _sources =
    [
        new Providers.LaunchdSource(),
        new Providers.LoginItemsSource(),
        new Providers.BrewServicesSource()
    ];

    public override StartupPlatform Platform => StartupPlatform.MacOS;

    public override string DisplayName => "macOS";

    public override async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<StartupItem>();

        foreach (var source in _sources)
        {
            if (!source.IsAvailable) continue;

            try
            {
                items.AddRange(await source.ScanAsync(cancellationToken).ConfigureAwait(false));
            }
            catch
            {
                // Keep the remaining sources usable.
            }
        }

        return items
            .GroupBy(i => i.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(i => i.Source)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public override Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken = default)
        => Dispatch(item, s => s.SetEnabledAsync(item, enabled, cancellationToken));

    public override Task<OperationResult> StartAsync(
        StartupItem item, CancellationToken cancellationToken = default)
        => Dispatch(item, s => s.StartAsync(item, cancellationToken));

    public override Task<OperationResult> StopAsync(
        StartupItem item, CancellationToken cancellationToken = default)
        => Dispatch(item, s => s.StopAsync(item, cancellationToken));

    public override Task<OperationResult> DeleteAsync(
        StartupItem item, CancellationToken cancellationToken = default)
        => Dispatch(item, s => s.DeleteAsync(item, cancellationToken));

    public override bool CanStart(StartupItem item) => SourceOf(item)?.CanStart(item) ?? false;

    public override bool CanStop(StartupItem item) => SourceOf(item)?.CanStop(item) ?? false;

    public override bool CanToggle(StartupItem item) => SourceOf(item)?.CanToggle(item) ?? false;

    public override bool CanDelete(StartupItem item) => SourceOf(item)?.CanDelete(item) ?? false;

    private Task<OperationResult> Dispatch(
        StartupItem item, Func<IMacStartupSource, Task<OperationResult>> action)
    {
        var source = SourceOf(item);
        return source is null
            ? Task.FromResult(OperationResult.Fail("未知的启动项来源。"))
            : action(source);
    }

    private IMacStartupSource? SourceOf(StartupItem item)
        => item.Metadata.TryGetValue("source", out var key)
            ? _sources.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal))
            : null;
}
