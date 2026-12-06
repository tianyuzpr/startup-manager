using System.Diagnostics;
using System.ServiceProcess;
using System.Text.Json;
using Microsoft.Win32;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Windows.Providers;

/// <summary>Win32 services through the Service Control Manager.</summary>
internal sealed class ServiceSource : IWindowsStartupSource
{
    private const int DisabledStartType = 4;

    public string Key => "service";

    public bool IsAvailable => OperatingSystem.IsWindows();

    public Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var items = new List<StartupItem>();
        if (!OperatingSystem.IsWindows()) return Task.FromResult<IReadOnlyList<StartupItem>>(items);

        foreach (var service in ServiceController.GetServices())
        {
            try
            {
                var name = service.ServiceName;
                var (startType, imagePath) = ReadConfig(name);
                var isProtected = WindowsProtection.IsProtectedService(name);

                items.Add(new StartupItem
                {
                    Id = "service:" + name,
                    Name = service.DisplayName,
                    Source = StartupSource.WindowsService,
                    Scope = StartupScope.System,
                    CommandLine = imagePath,
                    ExecutablePath = PathUtil.ExecutableOf(imagePath),
                    Enabled = startType != DisabledStartType,
                    State = service.Status == ServiceControllerStatus.Running
                        ? StartupRunState.Running
                        : StartupRunState.NotRunning,
                    Details = $"{name} · 启动类型 {DescribeStartType(startType)}",
                    IsProtected = isProtected,
                    ProtectionReason = WindowsProtection.ReasonFor(name),
                    Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["source"] = Key,
                        ["name"] = name
                    }
                });
            }
            catch
            {
                // Some drivers are not accessible without elevation.
            }
            finally
            {
                service.Dispose();
            }
        }

        return Task.FromResult<IReadOnlyList<StartupItem>>(items);
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return Task.FromResult(OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。"));
        var name = NameOf(item);

        try
        {
            var (current, _) = ReadConfig(name);
            var store = LoadStore();

            if (!enabled)
            {
                if (current != DisabledStartType) store[name] = current;
                SaveStore(store);
                WriteStartType(name, DisabledStartType);
                return Task.FromResult(OperationResult.Ok($"已禁用服务 {name} 的自动启动"));
            }

            var restore = store.TryGetValue(name, out var saved) && saved != DisabledStartType ? saved : 3;
            WriteStartType(name, restore);
            store.Remove(name);
            SaveStore(store);
            return Task.FromResult(OperationResult.Ok($"已启用服务 {name}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"修改服务失败（可能需要管理员权限）：{ex.Message}"));
        }
    }

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return Task.FromResult(OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。"));
        var name = NameOf(item);

        try
        {
            using var service = new ServiceController(name);
            if (service.Status == ServiceControllerStatus.Running)
            {
                return Task.FromResult(OperationResult.Ok($"服务 {name} 已在运行"));
            }

            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            return Task.FromResult(OperationResult.Ok($"已启动服务 {name}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"启动失败：{ex.Message}"));
        }
    }

    public Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return Task.FromResult(OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。"));
        var name = NameOf(item);

        try
        {
            using var service = new ServiceController(name);
            if (service.Status != ServiceControllerStatus.Running)
            {
                return Task.FromResult(OperationResult.Ok($"服务 {name} 未在运行"));
            }

            service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            return Task.FromResult(OperationResult.Ok($"已停止服务 {name}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"停止失败：{ex.Message}"));
        }
    }

    public async Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var name = NameOf(item);

        var result = await CommandRunner.RunAsync("sc.exe", ["delete", name], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success
            ? OperationResult.Ok($"已删除服务 {name}")
            : OperationResult.Fail(string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut.Trim() : result.StdErr.Trim());
    }

    public bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => !item.IsProtected;

    public bool CanDelete(StartupItem item) => !item.IsProtected;

    private static string NameOf(StartupItem item)
        => item.Metadata.GetValueOrDefault("name") ?? item.Name;

    private static (int StartType, string ImagePath) ReadConfig(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
        var start = key?.GetValue("Start") is int value ? value : 3;
        var imagePath = key?.GetValue("ImagePath")?.ToString() ?? string.Empty;
        return (start, imagePath);
    }

    private static void WriteStartType(string name, int value)
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Services\{name}", writable: true);

        if (key is null) throw new InvalidOperationException("找不到服务注册表键。");
        key.SetValue("Start", value, RegistryValueKind.DWord);
    }

    private static string DescribeStartType(int value) => value switch
    {
        0 => "引导",
        1 => "系统",
        2 => "自动",
        3 => "手动",
        4 => "禁用",
        _ => value.ToString()
    };

    private static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "StartupManager",
        "cli-service-start.json");

    private static Dictionary<string, int> LoadStore()
    {
        try
        {
            var text = File.Exists(StorePath) ? File.ReadAllText(StorePath) : null;
            return text is null
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : JsonSerializer.Deserialize<Dictionary<string, int>>(text)
                  ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void SaveStore(Dictionary<string, int> store)
    {
        try
        {
            var directory = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(store));
        }
        catch
        {
            // ignored
        }
    }
}
