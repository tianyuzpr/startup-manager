using System.Text.Json;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Windows.Providers;

/// <summary>Scheduled tasks, read through PowerShell for locale-independent names.</summary>
internal sealed class ScheduledTaskSource : IWindowsStartupSource
{
    private const string QueryScript = """
        Get-ScheduledTask | ForEach-Object {
          $t = $_;
          $a = ($t.Actions | ForEach-Object { ($_.Execute + ' ' + $_.Arguments).Trim() } | Where-Object { $_ -ne '' }) -join ' | ';
          [pscustomobject]@{
            Path = $t.TaskPath;
            Name = $t.TaskName;
            State = [string]$t.State;
            Enabled = [bool]$t.Settings.Enabled;
            Triggers = ($t.Triggers | ForEach-Object { $_.CimClass.CimClassName }) -join ',';
            Command = $a
          }
        } | ConvertTo-Json -Compress
        """;

    public string Key => "task";

    public bool IsAvailable => OperatingSystem.IsWindows() && CommandRunner.Exists("powershell.exe");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var result = await CommandRunner.RunAsync(
            "powershell.exe",
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", QueryScript],
            timeoutMs: 60_000,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Success || string.IsNullOrWhiteSpace(result.StdOut))
        {
            return [];
        }

        var items = new List<StartupItem>();
        try
        {
            using var document = JsonDocument.Parse(result.StdOut);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in document.RootElement.EnumerateArray())
                {
                    Add(items, element);
                }
            }
            else if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                Add(items, document.RootElement);
            }
        }
        catch
        {
            // PowerShell emitted something unexpected; ignore this source.
        }

        return items;
    }

    private static void Add(List<StartupItem> items, JsonElement element)
    {
        var path = element.TryGetProperty("Path", out var p) ? p.GetString() ?? "\\" : "\\";
        var name = element.TryGetProperty("Name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
        var state = element.TryGetProperty("State", out var s) ? s.GetString() ?? string.Empty : string.Empty;
        var enabled = element.TryGetProperty("Enabled", out var e) && e.ValueKind == JsonValueKind.True;
        var command = element.TryGetProperty("Command", out var c) ? c.GetString() ?? string.Empty : string.Empty;
        var triggers = element.TryGetProperty("Triggers", out var tr) ? tr.GetString() ?? string.Empty : string.Empty;

        if (string.IsNullOrWhiteSpace(name)) return;

        // Only autostart-style tasks belong here; daily/hourly tasks are noise.
        if (triggers.Length > 0
            && !triggers.Contains("Boot", StringComparison.OrdinalIgnoreCase)
            && !triggers.Contains("Logon", StringComparison.OrdinalIgnoreCase)
            && !triggers.Contains("Registration", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var full = path.TrimEnd('\\') + "\\" + name;
        var isSystem = path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

        items.Add(new StartupItem
        {
            Id = "task:" + full,
            Name = name,
            Source = StartupSource.ScheduledTask,
            Scope = StartupScope.System,
            CommandLine = command,
            ExecutablePath = PathUtil.ExecutableOf(command),
            Enabled = enabled && !state.Equals("Disabled", StringComparison.OrdinalIgnoreCase),
            State = state.Equals("Running", StringComparison.OrdinalIgnoreCase)
                ? StartupRunState.Running
                : StartupRunState.NotRunning,
            Details = path,
            IsProtected = isSystem,
            ProtectionReason = isSystem ? "Windows 系统计划任务，禁止在此修改。" : null,
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "task",
                ["path"] = full
            }
        });
    }

    public async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的任务。");
        var path = PathOf(item);

        var result = await CommandRunner.RunAsync(
            "schtasks.exe",
            ["/Change", "/TN", path, enabled ? "/ENABLE" : "/DISABLE"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.Success
            ? OperationResult.Ok(enabled ? $"已启用 {item.Name}" : $"已禁用 {item.Name}")
            : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的任务。");
        var result = await CommandRunner.RunAsync(
            "schtasks.exe", ["/Run", "/TN", PathOf(item)], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已运行 {item.Name}") : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的任务。");
        var result = await CommandRunner.RunAsync(
            "schtasks.exe", ["/End", "/TN", PathOf(item)], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已结束 {item.Name}") : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的任务。");
        var result = await CommandRunner.RunAsync(
            "schtasks.exe", ["/Delete", "/F", "/TN", PathOf(item)], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已删除 {item.Name}") : OperationResult.Fail(Detail(result));
    }

    public bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => !item.IsProtected;

    public bool CanDelete(StartupItem item) => !item.IsProtected;

    private static string PathOf(StartupItem item)
        => item.Metadata.GetValueOrDefault("path") ?? item.Name;

    private static string Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(text) ? $"失败（退出码 {result.ExitCode}）" : text.Trim();
    }
}
