using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.MacOS.Providers;

/// <summary>launchd agents and daemons (LaunchAgents / LaunchDaemons plists).</summary>
internal sealed class LaunchdSource : IMacStartupSource
{
    public string Key => "launchd";

    public bool IsAvailable => CommandRunner.Exists("launchctl");

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        var running = await RunningLabelsAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<StartupItem>();

        foreach (var location in Locations())
        {
            foreach (var path in PathUtil.EnumerateFiles(location.Directory, "*.plist")
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var info = await ReadPlistAsync(path, cancellationToken).ConfigureAwait(false);
                var label = info.Label ?? Path.GetFileNameWithoutExtension(path);
                var command = info.CommandLine;

                result.Add(new StartupItem
                {
                    Id = "launchd:" + label,
                    Name = label,
                    Source = location.Scope == StartupScope.User
                        ? StartupSource.LaunchdUser
                        : StartupSource.Launchd,
                    Scope = location.Scope,
                    CommandLine = command,
                    ExecutablePath = PathUtil.ExecutableOf(command),
                    Enabled = !info.Disabled,
                    State = running.Contains(label) ? StartupRunState.Running : StartupRunState.NotRunning,
                    Details = path,
                    IsProtected = location.ReadOnly,
                    ProtectionReason = location.ReadOnly ? "Apple 系统自带服务，禁止修改。" : null,
                    Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["source"] = Key,
                        ["path"] = path,
                        ["label"] = label,
                        ["domain"] = location.Domain
                    }
                });
            }
        }

        return result;
    }

    public async Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");

        var (path, label, domain) = Read(item);
        var target = $"{domain}/{label}";

        var result = await CommandRunner.RunAsync(
            "launchctl", [enabled ? "enable" : "disable", target],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (result.Success)
        {
            return OperationResult.Ok(enabled ? $"已启用 {label}" : $"已禁用 {label}");
        }

        // Older macOS: fall back to load/unload -w.
        var fallback = await CommandRunner.RunAsync(
            "launchctl", [enabled ? "load" : "unload", "-w", path],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return fallback.Success
            ? OperationResult.Ok(enabled ? $"已启用 {label}" : $"已禁用 {label}")
            : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var (_, label, domain) = Read(item);

        var result = await CommandRunner.RunAsync(
            "launchctl", ["kickstart", "-k", $"{domain}/{label}"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已启动 {label}") : OperationResult.Fail(Detail(result));
    }

    public async Task<OperationResult> StopAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。");
        var (_, label, domain) = Read(item);

        var result = await CommandRunner.RunAsync(
            "launchctl", ["kill", "SIGTERM", $"{domain}/{label}"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.Success ? OperationResult.Ok($"已停止 {label}") : OperationResult.Fail(Detail(result));
    }

    public Task<OperationResult> DeleteAsync(StartupItem item, CancellationToken cancellationToken)
    {
        if (item.IsProtected) return Task.FromResult(OperationResult.Fail(item.ProtectionReason ?? "受保护的服务。"));

        var path = item.Metadata.GetValueOrDefault("path");
        var allowed = path is not null
                      && (path.StartsWith(Path.Combine(PathUtil.Home, "Library/LaunchAgents"), StringComparison.Ordinal)
                          || path.StartsWith("/Library/LaunchAgents/", StringComparison.Ordinal)
                          || path.StartsWith("/Library/LaunchDaemons/", StringComparison.Ordinal));

        if (!allowed || path is null)
        {
            return Task.FromResult(OperationResult.Fail("该 plist 位于只读目录，不能删除。"));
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

    public bool CanStart(StartupItem item) => !item.IsProtected && item.State != StartupRunState.Running;

    public bool CanStop(StartupItem item) => !item.IsProtected && item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => !item.IsProtected;

    public bool CanDelete(StartupItem item)
    {
        if (item.IsProtected) return false;
        var path = item.Metadata.GetValueOrDefault("path");
        return path is not null
               && (path.StartsWith(Path.Combine(PathUtil.Home, "Library/LaunchAgents"), StringComparison.Ordinal)
                   || path.StartsWith("/Library/LaunchAgents/", StringComparison.Ordinal)
                   || path.StartsWith("/Library/LaunchDaemons/", StringComparison.Ordinal));
    }

    private static (string Path, string Label, string Domain) Read(StartupItem item)
    {
        item.Metadata.TryGetValue("path", out var path);
        item.Metadata.TryGetValue("label", out var label);
        item.Metadata.TryGetValue("domain", out var domain);
        return (path ?? string.Empty, label ?? item.Name, domain ?? "system");
    }

    private static string Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(text) ? $"操作失败（退出码 {result.ExitCode}）" : text.Trim();
    }

    private static IEnumerable<(string Directory, StartupScope Scope, bool ReadOnly, string Domain)> Locations()
    {
        var home = Path.Combine(PathUtil.Home, "Library/LaunchAgents");
        yield return (home, StartupScope.User, false, $"gui/{GetUid()}");
        yield return ("/Library/LaunchAgents", StartupScope.System, false, $"gui/{GetUid()}");
        yield return ("/Library/LaunchDaemons", StartupScope.System, false, "system");
        yield return ("/System/Library/LaunchAgents", StartupScope.System, true, $"gui/{GetUid()}");
        yield return ("/System/Library/LaunchDaemons", StartupScope.System, true, "system");
    }

    private static async Task<HashSet<string>> RunningLabelsAsync(CancellationToken cancellationToken)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var result = await CommandRunner.RunAsync("launchctl", ["list"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success) return set;

        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            if (parts[0] == "PID") continue;
            if (parts[0] != "-") set.Add(parts[^1]);
        }

        return set;
    }

    private static async Task<PlistInfo> ReadPlistAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            string? xml = null;

            await using (var stream = File.OpenRead(path))
            {
                var header = new byte[8];
                var read = await stream.ReadAsync(header, cancellationToken).ConfigureAwait(false);
                if (read >= 8 && Encoding.ASCII.GetString(header, 0, 6) == "bplist")
                {
                    var converted = await CommandRunner.RunAsync(
                        "plutil", ["-convert", "xml1", "-o", "-", path],
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (converted.Success) xml = converted.StdOut;
                }
            }

            xml ??= await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return Parse(xml);
        }
        catch
        {
            return new PlistInfo(null, string.Empty, false);
        }
    }

    private static PlistInfo Parse(string xml)
    {
        try
        {
            var document = XDocument.Parse(xml);
            var dict = document.Descendants("dict").FirstOrDefault();
            if (dict is null) return new PlistInfo(null, string.Empty, false);

            var children = dict.Elements().ToList();
            string? label = null;
            string? program = null;
            var arguments = new List<string>();
            var disabled = false;

            for (var i = 0; i < children.Count - 1; i++)
            {
                if (children[i].Name != "key") continue;

                var key = children[i].Value.Trim();
                var value = children[i + 1];

                switch (key)
                {
                    case "Label":
                        label = value.Value.Trim();
                        break;
                    case "Program":
                        program = value.Value.Trim();
                        break;
                    case "ProgramArguments":
                        arguments.AddRange(value.Elements("string").Select(e => e.Value.Trim()));
                        break;
                    case "Disabled":
                        disabled = value.Name == "true";
                        break;
                }

                i++;
            }

            var command = program ?? (arguments.Count > 0 ? arguments[0] : string.Empty);
            var full = arguments.Count > 0
                ? string.Join(' ', new[] { program }.Where(p => !string.IsNullOrEmpty(p)).Concat(arguments))
                : command;

            return new PlistInfo(label, full, disabled);
        }
        catch
        {
            return new PlistInfo(null, string.Empty, false);
        }
    }

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint getuid();

    private static uint GetUid()
    {
        try
        {
            return getuid();
        }
        catch
        {
            return 501;
        }
    }

    private sealed record PlistInfo(string? Label, string CommandLine, bool Disabled);
}
