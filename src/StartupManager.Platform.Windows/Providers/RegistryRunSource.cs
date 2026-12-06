using System.Diagnostics;
using Microsoft.Win32;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Windows.Providers;

/// <summary>HKCU/HKLM Run and RunOnce values, with the StartupApproved switch.</summary>
internal sealed class RegistryRunSource : IWindowsStartupSource
{
    private static readonly string[] RunKeys =
    [
        @"Software\Microsoft\Windows\CurrentVersion\Run",
        @"Software\Microsoft\Windows\CurrentVersion\RunOnce"
    ];

    public string Key => "registry";

    public bool IsAvailable => OperatingSystem.IsWindows();

    public Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var items = new List<StartupItem>();
        if (!OperatingSystem.IsWindows()) return Task.FromResult<IReadOnlyList<StartupItem>>(items);

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (var keyPath in RunKeys)
            {
                try
                {
                    using var root = RootOf(hive);
                    using var key = root.OpenSubKey(keyPath);
                    if (key is null) continue;

                    foreach (var name in key.GetValueNames())
                    {
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        var command = key.GetValue(name)?.ToString() ?? string.Empty;
                        var executable = PathUtil.ExecutableOf(command);
                        var scope = hive == RegistryHive.LocalMachine ? StartupScope.System : StartupScope.User;

                        items.Add(new StartupItem
                        {
                            Id = $"registry:{hive}:{keyPath}:{name}",
                            Name = name,
                            Source = StartupSource.RegistryRun,
                            Scope = scope,
                            CommandLine = command,
                            ExecutablePath = executable,
                            Enabled = IsApprovedEnabled(hive, keyPath, name),
                            State = ProcessUtil.IsRunning(executable)
                                ? StartupRunState.Running
                                : StartupRunState.NotRunning,
                            Details = keyPath,
                            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["source"] = Key,
                                ["hive"] = hive.ToString(),
                                ["key"] = keyPath,
                                ["name"] = name
                            }
                        });
                    }
                }
                catch
                {
                    // A protected key is skipped.
                }
            }
        }

        return Task.FromResult<IReadOnlyList<StartupItem>>(items);
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        var (hive, keyPath, name) = Read(item);

        if (!keyPath.EndsWith(@"\Run", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(OperationResult.Fail("RunOnce 条目不支持单独禁用。"));
        }

        try
        {
            using var root = RootOf(hive);
            using var approved = root.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", writable: true);

            if (approved is null) return Task.FromResult(OperationResult.Fail("无法打开 StartupApproved。"));

            var bytes = new byte[12];
            bytes[0] = enabled ? (byte)0x02 : (byte)0x03;
            approved.SetValue(name, bytes, RegistryValueKind.Binary);

            return Task.FromResult(OperationResult.Ok(enabled ? $"已启用 {name}" : $"已禁用 {name}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"写入失败（可能需要管理员权限）：{ex.Message}"));
        }
    }

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var command = item.CommandLine;
        if (string.IsNullOrWhiteSpace(command)) return Task.FromResult(OperationResult.Fail("命令为空。"));

        return Task.FromResult(CmdStart(command));
    }

    public Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var ids = ProcessUtil.FindProcessIds(item.ExecutablePath);
        if (ids.Count == 0) return Task.FromResult(OperationResult.Ok("没有正在运行的关联进程。"));

        var killed = 0;
        foreach (var id in ids)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                process.Kill(entireProcessTree: true);
                killed++;
            }
            catch
            {
                // ignored
            }
        }

        return Task.FromResult(killed > 0
            ? OperationResult.Ok($"已结束 {killed} 个进程")
            : OperationResult.Fail("结束进程失败。"));
    }

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var (hive, keyPath, name) = Read(item);
        try
        {
            using var root = RootOf(hive);
            using var key = root.OpenSubKey(keyPath, writable: true);
            if (key is null) return Task.FromResult(OperationResult.Fail("找不到注册表键。"));

            key.DeleteValue(name, throwOnMissingValue: false);
            return Task.FromResult(OperationResult.Ok($"已删除 {name}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"删除失败（可能需要管理员权限）：{ex.Message}"));
        }
    }

    public bool CanStart(StartupItem item) => !string.IsNullOrWhiteSpace(item.CommandLine);

    public bool CanStop(StartupItem item) => item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item)
        => item.Metadata.TryGetValue("key", out var key)
           && key.EndsWith(@"\Run", StringComparison.OrdinalIgnoreCase);

    public bool CanDelete(StartupItem item) => true;

    private static (RegistryHive Hive, string KeyPath, string Name) Read(StartupItem item)
    {
        Enum.TryParse<RegistryHive>(item.Metadata.GetValueOrDefault("hive"), out var hive);
        return (hive, item.Metadata.GetValueOrDefault("key") ?? string.Empty, item.Metadata.GetValueOrDefault("name") ?? item.Name);
    }

    private static RegistryKey RootOf(RegistryHive hive)
        => hive == RegistryHive.CurrentUser ? Registry.CurrentUser : Registry.LocalMachine;

    private static bool IsApprovedEnabled(RegistryHive hive, string keyPath, string name)
    {
        if (!keyPath.EndsWith(@"\Run", StringComparison.OrdinalIgnoreCase)) return true;

        try
        {
            using var root = RootOf(hive);
            using var approved = root.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");

            if (approved?.GetValue(name) is not byte[] data || data.Length == 0) return true;

            // 0x02 = enabled, 0x03 = disabled; the low bit is the switch.
            return (data[0] & 1) == 0;
        }
        catch
        {
            return true;
        }
    }

    private static OperationResult CmdStart(string command)
    {
        try
        {
            var info = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("/c");
            info.ArgumentList.Add("start");
            info.ArgumentList.Add(string.Empty);
            info.ArgumentList.Add(command);

            using var process = Process.Start(info);
            return process is not null
                ? OperationResult.Ok("已启动")
                : OperationResult.Fail("无法启动命令。");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(ex.Message);
        }
    }
}
