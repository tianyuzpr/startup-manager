using StartupManager.Core.Models;

namespace StartupManager.Core.Abstractions;

public sealed record OperationResult(bool Success, string Message)
{
    public static OperationResult Ok(string message) => new(true, message);

    public static OperationResult Fail(string message) => new(false, message);
}

/// <summary>
/// A platform startup manager: scan every supported location, then act on the
/// items it produced. Implementations must tolerate a missing tool (systemctl,
/// launchctl, service, ...) and simply omit that source.
/// </summary>
public interface IStartupPlatform
{
    StartupPlatform Platform { get; }

    string DisplayName { get; }

    Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken = default);

    Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken = default);

    Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken = default);

    Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken = default);

    bool CanStart(StartupItem item);

    bool CanStop(StartupItem item);

    bool CanToggle(StartupItem item);

    bool CanDelete(StartupItem item);
}

public abstract class StartupPlatformBase : IStartupPlatform
{
    public abstract StartupPlatform Platform { get; }

    public abstract string DisplayName { get; }

    public abstract Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken = default);

    public virtual Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Fail("该启动项不支持启用/禁用。"));

    public virtual Task<OperationResult> StartAsync(
        StartupItem item, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Fail("该启动项不支持启动。"));

    public virtual Task<OperationResult> StopAsync(
        StartupItem item, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Fail("该启动项不支持停止。"));

    public virtual Task<OperationResult> DeleteAsync(
        StartupItem item, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Fail("该启动项不支持删除。"));

    public virtual bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public virtual bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public virtual bool CanToggle(StartupItem item) => !item.IsProtected;

    public virtual bool CanDelete(StartupItem item) => !item.IsProtected;

    /// <summary>Find the item by id again, so callers can pass a stale object.</summary>
    protected static async Task<StartupItem?> RescanAsync(
        IStartupPlatform platform, string id, CancellationToken cancellationToken)
    {
        var items = await platform.ScanAsync(cancellationToken).ConfigureAwait(false);
        return items.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.Ordinal));
    }
}
