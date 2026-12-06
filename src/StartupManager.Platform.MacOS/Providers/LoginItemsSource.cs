using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.MacOS.Providers;

/// <summary>Login items registered through System Events (the old login item list).</summary>
internal sealed class LoginItemsSource : IMacStartupSource
{
    public string Key => "loginitem";

    public bool IsAvailable => CommandRunner.Exists("osascript");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var result = await CommandRunner.RunAsync(
            "osascript",
            ["-e", "tell application \"System Events\" to get the name of every login item"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Success) return [];

        var raw = result.StdOut.Trim();
        if (raw.Length == 0) return [];

        var names = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return names.Select(name => new StartupItem
        {
            Id = "loginitem:" + name,
            Name = name,
            Source = StartupSource.LoginItem,
            Scope = StartupScope.User,
            CommandLine = string.Empty,
            Enabled = true,
            State = StartupRunState.Unknown,
            Details = "System Events 登录项",
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = Key,
                ["name"] = name
            }
        }).ToList();
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("登录项不支持单独启用/禁用，请在系统设置中管理。"));

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("登录项不支持手动启动。"));

    public Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("登录项不支持手动停止。"));

    public async Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var name = item.Metadata.GetValueOrDefault("name") ?? item.Name;
        var script = $"tell application \"System Events\" to delete login item \"{Escape(name)}\"";

        var result = await CommandRunner.RunAsync(
            "osascript", ["-e", script], cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.Success
            ? OperationResult.Ok($"已删除登录项 {name}")
            : OperationResult.Fail("删除失败，可能需要在系统设置中允许自动化权限。");
    }

    public bool CanStart(StartupItem item) => false;

    public bool CanStop(StartupItem item) => false;

    public bool CanToggle(StartupItem item) => false;

    public bool CanDelete(StartupItem item) => true;

    private static string Escape(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
