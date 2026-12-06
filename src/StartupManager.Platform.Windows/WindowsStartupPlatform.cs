using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;

namespace StartupManager.Platform.Windows;

public sealed class WindowsStartupPlatform : StartupPlatformBase
{
    private readonly IWindowsStartupSource[] _sources =
    [
        new Providers.RegistryRunSource(),
        new Providers.StartupFolderSource(),
        new Providers.ServiceSource(),
        new Providers.ScheduledTaskSource()
    ];

    public override StartupPlatform Platform => StartupPlatform.Windows;

    public override string DisplayName => "Windows";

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
                // Windows providers are best-effort: a locked key or a missing
                // task must not hide the rest.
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
        StartupItem item, Func<IWindowsStartupSource, Task<OperationResult>> action)
    {
        var source = SourceOf(item);
        return source is null ? Task.FromResult(OperationResult.Fail("未知的启动项来源。")) : action(source);
    }

    private IWindowsStartupSource? SourceOf(StartupItem item)
        => item.Metadata.TryGetValue("source", out var key)
            ? _sources.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal))
            : null;
}
