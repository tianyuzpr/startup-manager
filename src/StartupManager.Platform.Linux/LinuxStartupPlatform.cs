using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;

namespace StartupManager.Platform.Linux;

public sealed class LinuxStartupPlatform : StartupPlatformBase
{
    private readonly ILinuxStartupSource[] _sources =
    [
        new Providers.SystemdSource(),
        new Providers.XdgAutostartSource(),
        new Providers.InitScriptSource(),
        new Providers.CronRebootSource(),
        new Providers.RcLocalSource()
    ];

    public override StartupPlatform Platform => StartupPlatform.Linux;

    public override string DisplayName => "Linux";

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
                // One broken location must not hide the others.
            }
        }

        return items
            .GroupBy(i => i.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(i => i.Source)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public override async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken = default)
    {
        var source = SourceOf(item);
        return source is null
            ? OperationResult.Fail("未知的启动项来源。")
            : await source.SetEnabledAsync(item, enabled, cancellationToken).ConfigureAwait(false);
    }

    public override async Task<OperationResult> StartAsync(
        StartupItem item, CancellationToken cancellationToken = default)
    {
        var source = SourceOf(item);
        return source is null
            ? OperationResult.Fail("未知的启动项来源。")
            : await source.StartAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public override async Task<OperationResult> StopAsync(
        StartupItem item, CancellationToken cancellationToken = default)
    {
        var source = SourceOf(item);
        return source is null
            ? OperationResult.Fail("未知的启动项来源。")
            : await source.StopAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public override async Task<OperationResult> DeleteAsync(
        StartupItem item, CancellationToken cancellationToken = default)
    {
        var source = SourceOf(item);
        return source is null
            ? OperationResult.Fail("未知的启动项来源。")
            : await source.DeleteAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public override bool CanStart(StartupItem item) => SourceOf(item)?.CanStart(item) ?? false;

    public override bool CanStop(StartupItem item) => SourceOf(item)?.CanStop(item) ?? false;

    public override bool CanToggle(StartupItem item) => SourceOf(item)?.CanToggle(item) ?? false;

    public override bool CanDelete(StartupItem item) => SourceOf(item)?.CanDelete(item) ?? false;

    private ILinuxStartupSource? SourceOf(StartupItem item)
        => item.Metadata.TryGetValue("source", out var key)
            ? _sources.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal))
            : null;
}
