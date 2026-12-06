using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;

namespace StartupManager.Platform.Windows;

internal interface IWindowsStartupSource
{
    string Key { get; }

    bool IsAvailable { get; }

    Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken);

    Task<OperationResult> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken);

    Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken);

    Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken);

    Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken);

    bool CanStart(StartupItem item);

    bool CanStop(StartupItem item);

    bool CanToggle(StartupItem item);

    bool CanDelete(StartupItem item);
}
