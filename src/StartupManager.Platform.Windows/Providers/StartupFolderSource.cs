using System.Diagnostics;
using Microsoft.Win32;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Windows.Providers;

/// <summary>The per-user and all-users Startup folders.</summary>
internal sealed class StartupFolderSource : IWindowsStartupSource
{
    public string Key => "startupfolder";

    public bool IsAvailable => OperatingSystem.IsWindows();

    public Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var items = new List<StartupItem>();
        if (!OperatingSystem.IsWindows()) return Task.FromResult<IReadOnlyList<StartupItem>>(items);

        foreach (var (path, scope) in Folders())
        {
            try
            {
                if (!Directory.Exists(path)) continue;

                foreach (var file in Directory.EnumerateFiles(path).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    items.Add(new StartupItem
                    {
                        Id = $"startupfolder:{scope}:{file}",
                        Name = name,
                        Source = StartupSource.StartupFolder,
                        Scope = scope,
                        CommandLine = file,
                        ExecutablePath = file,
                        Enabled = IsApprovedEnabled(file),
                        State = StartupRunState.Unknown,
                        Details = path,
                        Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["source"] = Key,
                            ["path"] = file,
                            ["scope"] = scope == StartupScope.User ? "user" : "system"
                        }
                    });
                }
            }
            catch
            {
                // ignored
            }
        }

        return Task.FromResult<IReadOnlyList<StartupItem>>(items);
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        var path = item.Metadata.GetValueOrDefault("path");
        if (string.IsNullOrWhiteSpace(path)) return Task.FromResult(OperationResult.Fail("找不到文件。"));

        try
        {
            using var approved = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder",
                writable: true);

            if (approved is null) return Task.FromResult(OperationResult.Fail("无法打开 StartupApproved。"));

            var bytes = new byte[12];
            bytes[0] = enabled ? (byte)0x02 : (byte)0x03;
            approved.SetValue(path, bytes, RegistryValueKind.Binary);

            return Task.FromResult(OperationResult.Ok(enabled ? $"已启用 {item.Name}" : $"已禁用 {item.Name}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"写入失败：{ex.Message}"));
        }
    }

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var path = item.Metadata.GetValueOrDefault("path");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return Task.FromResult(OperationResult.Fail("文件不存在。"));
        }

        try
        {
            var info = new ProcessStartInfo(path) { UseShellExecute = true };
            using var process = Process.Start(info);
            return Task.FromResult(process is not null
                ? OperationResult.Ok($"已启动 {item.Name}")
                : OperationResult.Fail("无法启动。"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail(ex.Message));
        }
    }

    public Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult.Fail("启动文件夹条目无法可靠停止，请在任务管理器中结束。"));

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.Scope != StartupScope.User)
        {
            return Task.FromResult(OperationResult.Fail("所有用户的启动文件夹需要管理员权限，请手动删除。"));
        }

        var path = item.Metadata.GetValueOrDefault("path");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return Task.FromResult(OperationResult.Fail("文件不存在。"));
        }

        try
        {
            File.Delete(path);
            return Task.FromResult(OperationResult.Ok($"已删除 {Path.GetFileName(path)}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"删除失败：{ex.Message}"));
        }
    }

    public bool CanStart(StartupItem item) => true;

    public bool CanStop(StartupItem item) => false;

    public bool CanToggle(StartupItem item) => true;

    public bool CanDelete(StartupItem item) => item.Scope == StartupScope.User;

    private static IEnumerable<(string Path, StartupScope Scope)> Folders()
    {
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupScope.User);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupScope.System);
    }

    private static bool IsApprovedEnabled(string path)
    {
        try
        {
            using var approved = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");

            if (approved?.GetValue(path) is not byte[] data || data.Length == 0) return true;
            return (data[0] & 1) == 0;
        }
        catch
        {
            return true;
        }
    }
}
