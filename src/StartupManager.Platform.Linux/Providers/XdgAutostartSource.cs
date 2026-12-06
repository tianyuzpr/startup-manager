using System.Diagnostics;
using System.Text;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Platform.Linux.Providers;

/// <summary>XDG autostart entries: ~/.config/autostart and /etc/xdg/autostart.</summary>
internal sealed class XdgAutostartSource : ILinuxStartupSource
{
    public string Key => "xdg";

    public bool IsAvailable => true;

    public async Task<IReadOnlyList<StartupItem>> ScanAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask;

        var userDir = Path.Combine(PathUtil.Home, ".config/autostart");
        var systemDirs = new List<string> { "/etc/xdg/autostart" };
        var configDirs = Environment.GetEnvironmentVariable("XDG_CONFIG_DIRS");
        if (!string.IsNullOrWhiteSpace(configDirs))
        {
            systemDirs.AddRange(configDirs.Split(':', StringSplitOptions.RemoveEmptyEntries)
                .Select(d => Path.Combine(d, "autostart")));
        }

        var userFiles = PathUtil.EnumerateFiles(userDir, "*.desktop")
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = new List<StartupItem>();

        foreach (var path in PathUtil.EnumerateFiles(userDir, "*.desktop").OrderBy(p => p, StringComparer.Ordinal))
        {
            result.Add(Parse(path, StartupScope.User));
        }

        foreach (var dir in systemDirs.Distinct(StringComparer.Ordinal))
        {
            foreach (var path in PathUtil.EnumerateFiles(dir, "*.desktop").OrderBy(p => p, StringComparer.Ordinal))
            {
                // A user override hides the system copy.
                if (userFiles.Contains(Path.GetFileName(path))) continue;
                result.Add(Parse(path, StartupScope.System));
            }
        }

        return result;
    }

    private static StartupItem Parse(string path, StartupScope scope)
    {
        var fileName = Path.GetFileName(path);
        var ini = IniDocument.Load(path);
        var entry = ini.Section("Desktop Entry");

        entry.TryGetValue("Name", out var name);
        entry.TryGetValue("Exec", out var exec);
        entry.TryGetValue("Comment", out var comment);

        var hidden = string.Equals(entry.GetValueOrDefault("Hidden"), "true", StringComparison.OrdinalIgnoreCase);
        var gnomeDisabled = string.Equals(
            entry.GetValueOrDefault("X-GNOME-Autostart-enabled"), "false", StringComparison.OrdinalIgnoreCase);

        var command = exec ?? string.Empty;
        var executable = FirstToken(command);

        return new StartupItem
        {
            Id = (scope == StartupScope.User ? "xdg:user:" : "xdg:system:") + fileName,
            Name = string.IsNullOrWhiteSpace(name) ? fileName : name,
            Source = StartupSource.XdgAutostart,
            Scope = scope,
            CommandLine = command,
            ExecutablePath = executable,
            Enabled = !hidden && !gnomeDisabled,
            State = ProcessUtil.IsRunning(executable) ? StartupRunState.Running : StartupRunState.NotRunning,
            Details = comment,
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "xdg",
                ["path"] = path,
                ["scope"] = scope == StartupScope.User ? "user" : "system",
                ["file"] = fileName
            }
        };
    }

    public Task<OperationResult> SetEnabledAsync(
        StartupItem item, bool enabled, CancellationToken cancellationToken)
    {
        var scope = item.Metadata.GetValueOrDefault("scope");
        var path = item.Metadata.GetValueOrDefault("path") ?? string.Empty;
        var fileName = item.Metadata.GetValueOrDefault("file") ?? Path.GetFileName(path);
        var userPath = Path.Combine(PathUtil.Home, ".config/autostart", fileName);

        if (scope == "user")
        {
            var doc = IniDocument.Load(userPath);
            doc.Set("Desktop Entry", "Hidden", enabled ? "false" : "true");
            doc.Set("Desktop Entry", "X-GNOME-Autostart-enabled", enabled ? "true" : "false");
            return Task.FromResult(doc.Save(userPath)
                ? OperationResult.Ok(enabled ? "已启用该自启动项" : "已禁用该自启动项")
                : OperationResult.Fail("无法写入用户自启动目录。"));
        }

        // System entry: create or remove a user override.
        if (enabled)
        {
            try
            {
                if (File.Exists(userPath)) File.Delete(userPath);
                return Task.FromResult(OperationResult.Ok("已移除用户覆盖，恢复系统默认。"));
            }
            catch (Exception ex)
            {
                return Task.FromResult(OperationResult.Fail($"删除覆盖失败：{ex.Message}"));
            }
        }

        try
        {
            var text = PathUtil.ReadTextOrNull(path) ?? string.Empty;
            var doc = IniDocument.Parse(text);
            doc.Set("Desktop Entry", "Hidden", "true");
            doc.Set("Desktop Entry", "X-GNOME-Autostart-enabled", "false");
            return Task.FromResult(doc.Save(userPath)
                ? OperationResult.Ok("已通过用户覆盖禁用该自启动项")
                : OperationResult.Fail("无法创建用户覆盖。"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(OperationResult.Fail($"创建覆盖失败：{ex.Message}"));
        }
    }

    public Task<OperationResult> StartAsync(StartupItem item, CancellationToken cancellationToken)
    {
        var executable = item.ExecutablePath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            return Task.FromResult(OperationResult.Fail("无法解析 Exec。"));
        }

        return Task.FromResult(ProcessUtil.TryAnchor(executable)
            ? OperationResult.Ok($"已启动 {item.Name}")
            : OperationResult.Fail($"无法启动 {executable}"));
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
        if (item.Scope != StartupScope.User)
        {
            return Task.FromResult(OperationResult.Fail("系统级自启动项不能在此删除。"));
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

    public bool CanStart(StartupItem item) => !string.IsNullOrWhiteSpace(item.ExecutablePath);

    public bool CanStop(StartupItem item) => item.State == StartupRunState.Running;

    public bool CanToggle(StartupItem item) => true;

    public bool CanDelete(StartupItem item) => item.Scope == StartupScope.User;

    private static string? FirstToken(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;

        var tokens = Tokenize(command);
        if (tokens.Count == 0) return null;

        var executable = tokens[0];
        // Desktop Exec allows leading env assignments.
        var index = 0;
        while (index < tokens.Count && tokens[index].Contains('=') && !tokens[index].StartsWith('/'))
        {
            index++;
        }

        return index < tokens.Count ? tokens[index] : executable;
    }

    private static List<string> Tokenize(string command)
    {
        var tokens = new List<string>();
        var builder = new StringBuilder();
        var quoted = false;
        var quote = '\0';

        foreach (var c in command)
        {
            if (quoted)
            {
                if (c == quote) quoted = false;
                else if (c == '\\' && quote == '"') { /* keep escape for now */ builder.Append(c); }
                else builder.Append(c);
            }
            else if (c is '"' or '\'')
            {
                quoted = true;
                quote = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (builder.Length > 0)
                {
                    tokens.Add(builder.ToString());
                    builder.Clear();
                }
            }
            else
            {
                builder.Append(c);
            }
        }

        if (builder.Length > 0) tokens.Add(builder.ToString());
        return tokens;
    }
}
