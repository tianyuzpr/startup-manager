using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;
using StartupManager.Platform.Bsd;
using StartupManager.Platform.Linux;
using StartupManager.Platform.MacOS;
using StartupManager.Platform.Windows;

namespace StartupManager.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // No console (piped output) is fine.
        }

        var options = CliOptions.Parse(args);

        if (options.ShowHelp)
        {
            PrintHelp();
            return 0;
        }

        if (options.ShowVersion)
        {
            PrintVersion();
            return 0;
        }

        IStartupPlatform platform;
        try
        {
            platform = CreatePlatform(options.Platform);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        try
        {
            switch (options.Command)
            {
                case "platform":
                case "info-platform":
                    PrintPlatform(platform, options.Json);
                    return 0;

                case "list":
                case "ls":
                    return await ListAsync(platform, options);

                case "enable":
                case "disable":
                case "start":
                case "stop":
                case "delete":
                case "remove":
                case "info":
                    return await RunActionAsync(platform, options);

                default:
                    Console.Error.WriteLine($"未知命令：{options.Command}（用 --help 查看用法）");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"错误：{ex.Message}");
            return 2;
        }
    }

    private static IStartupPlatform CreatePlatform(string requested)
    {
        var kind = requested switch
        {
            "" or "auto" => PlatformDetector.Detect(),
            "windows" or "win" => StartupPlatform.Windows,
            "linux" => StartupPlatform.Linux,
            "macos" or "osx" or "mac" => StartupPlatform.MacOS,
            "bsd" or "freebsd" or "openbsd" => StartupPlatform.Bsd,
            _ => throw new ArgumentException($"未知平台：{requested}")
        };

        return kind switch
        {
            StartupPlatform.Windows when OperatingSystem.IsWindows() => new WindowsStartupPlatform(),
            StartupPlatform.Linux when OperatingSystem.IsLinux() => new LinuxStartupPlatform(),
            StartupPlatform.MacOS when OperatingSystem.IsMacOS() => new MacStartupPlatform(),
            StartupPlatform.Bsd when OperatingSystem.IsFreeBSD() => new BsdStartupPlatform(),
            _ => throw new PlatformNotSupportedException($"当前系统不是 {kind}，无法使用该平台。")
        };
    }

    private static async Task<int> ListAsync(IStartupPlatform platform, CliOptions options)
    {
        var items = await platform.ScanAsync();

        if (options.Json)
        {
            Console.WriteLine(JsonSerializer.Serialize(items, JsonOptions));
            return 0;
        }

        if (items.Count == 0)
        {
            Console.WriteLine("未发现启动项。");
            return 0;
        }

        PrintTable(items);
        Console.WriteLine();
        Console.WriteLine($"共 {items.Count} 项 · 平台 {platform.DisplayName} · {PlatformDetector.Describe()}");
        return 0;
    }

    private static async Task<int> RunActionAsync(IStartupPlatform platform, CliOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Argument))
        {
            Console.Error.WriteLine("缺少启动项 ID。先用 `qihang list` 查看。");
            return 2;
        }

        var items = await platform.ScanAsync();
        var id = options.Argument;

        var matches = items.Where(i => string.Equals(i.Id, id, StringComparison.Ordinal)).ToList();
        if (matches.Count == 0)
        {
            matches = items.Where(i => i.Id.Contains(id, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (matches.Count == 0)
        {
            Console.Error.WriteLine($"没有找到匹配 {id} 的启动项。");
            return 2;
        }

        if (matches.Count > 1)
        {
            Console.Error.WriteLine($"匹配到 {matches.Count} 项，请给出更完整的 ID：");
            foreach (var candidate in matches.Take(10))
            {
                Console.Error.WriteLine($"  {candidate.Id}");
            }

            return 2;
        }

        var item = matches[0];

        if (options.Command == "info")
        {
            PrintInfo(item);
            return 0;
        }

        var allowed = options.Command switch
        {
            "enable" or "disable" => platform.CanToggle(item),
            "start" => platform.CanStart(item),
            "stop" => platform.CanStop(item),
            "delete" or "remove" => platform.CanDelete(item),
            _ => false
        };

        if (!allowed)
        {
            Console.Error.WriteLine(item.IsProtected
                ? item.ProtectionReason ?? "该启动项受保护，不能执行此操作。"
                : "该启动项不支持此操作，或当前状态不允许。");
            return 2;
        }

        var result = options.Command switch
        {
            "enable" => await platform.SetEnabledAsync(item, true),
            "disable" => await platform.SetEnabledAsync(item, false),
            "start" => await platform.StartAsync(item),
            "stop" => await platform.StopAsync(item),
            "delete" or "remove" => await platform.DeleteAsync(item),
            _ => OperationResult.Fail("未知命令。")
        };

        Console.WriteLine(result.Message);
        return result.Success ? 0 : 2;
    }

    private static void PrintTable(IReadOnlyList<StartupItem> items)
    {
        const int idWidth = 46;
        const int nameWidth = 30;
        const int sourceWidth = 20;
        const int scopeWidth = 6;
        const int enabledWidth = 4;
        const int stateWidth = 8;

        Console.WriteLine(
            Pad("ID", idWidth) + " " + Pad("名称", nameWidth) + " " + Pad("来源", sourceWidth) + " " +
            Pad("范围", scopeWidth) + " " + Pad("启用", enabledWidth) + "状态");
        Console.WriteLine(new string('-', idWidth + nameWidth + sourceWidth + scopeWidth + enabledWidth + stateWidth + 5));

        foreach (var item in items)
        {
            var name = item.IsProtected ? "🔒 " + item.Name : item.Name;
            Console.WriteLine(
                Pad(Truncate(item.Id, idWidth), idWidth) + " " +
                Pad(Truncate(name, nameWidth), nameWidth) + " " +
                Pad(Truncate(item.SourceLabel, sourceWidth), sourceWidth) + " " +
                Pad(item.ScopeLabel, scopeWidth) + " " +
                Pad(item.Enabled ? "是" : "否", enabledWidth) + " " +
                item.StateLabel);
        }
    }

    private static void PrintInfo(StartupItem item)
    {
        Console.WriteLine($"ID      : {item.Id}");
        Console.WriteLine($"名称    : {item.Name}");
        Console.WriteLine($"来源    : {item.SourceLabel}");
        Console.WriteLine($"范围    : {item.ScopeLabel}");
        Console.WriteLine($"启用    : {(item.Enabled ? "是" : "否")}");
        Console.WriteLine($"状态    : {item.StateLabel}");
        Console.WriteLine($"命令    : {item.CommandLine}");
        Console.WriteLine($"详情    : {item.Details}");

        if (item.IsProtected)
        {
            Console.WriteLine($"保护    : {item.ProtectionReason}");
        }

        foreach (var pair in item.Metadata)
        {
            Console.WriteLine($"meta.{pair.Key}: {pair.Value}");
        }
    }

    private static void PrintPlatform(IStartupPlatform platform, bool json)
    {
        var payload = new
        {
            platform = platform.DisplayName,
            kind = platform.Platform.ToString(),
            os = PlatformDetector.Describe(),
            architecture = RuntimeInformation.OSArchitecture.ToString()
        };

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOptions));
            return;
        }

        Console.WriteLine($"平台  : {platform.DisplayName} ({platform.Platform})");
        Console.WriteLine($"系统  : {PlatformDetector.Describe()}");
        Console.WriteLine($"架构  : {RuntimeInformation.OSArchitecture}");
    }

    private static void PrintVersion()
    {
        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Console.WriteLine(string.IsNullOrWhiteSpace(version) ? "2.0.0" : version);
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            启航 · StartupManager CLI

            用法:
              qihang list [--json] [--platform <auto|windows|linux|macos|bsd>]
              qihang info <id>
              qihang enable <id>
              qihang disable <id>
              qihang start <id>
              qihang stop <id>
              qihang delete <id>
              qihang platform [--json]
              qihang --version

            说明:
              list      扫描当前平台的启动项（默认命令）
              info      查看某一项的完整信息
              enable    启用（或恢复自动启动）
              disable   禁用（不删除）
              start     立即启动
              stop      停止正在运行的进程/服务
              delete    删除启动项（危险，受保护项会被拒绝）

            选项:
              -p, --platform <name>  强制指定平台，默认自动检测
              -j, --json             以 JSON 输出
              -h, --help             显示帮助
              -v, --version          显示版本

            权限:
              Linux/macOS 通常需要 sudo 才能修改系统级项目；Windows 需要管理员权限。
            """);
    }

    private static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var c in text)
        {
            width += c >= 0x2E80 ? 2 : 1;
        }

        return width;
    }

    private static string Pad(string text, int width)
        => text + new string(' ', Math.Max(0, width - DisplayWidth(text)));

    private static string Truncate(string text, int width)
    {
        if (DisplayWidth(text) <= width) return text;

        var builder = new StringBuilder();
        var used = 0;
        foreach (var c in text)
        {
            var cost = c >= 0x2E80 ? 2 : 1;
            if (used + cost > width - 1) break;
            builder.Append(c);
            used += cost;
        }

        return builder + "…";
    }
}
