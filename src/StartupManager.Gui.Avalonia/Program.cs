using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Models;
using StartupManager.Core.Services;
using StartupManager.Platform.Bsd;
using StartupManager.Platform.Linux;
using StartupManager.Platform.MacOS;
using StartupManager.Platform.Windows;

namespace StartupManager.Gui.Avalonia;

internal static class Program
{
    public sealed record Options(bool SelfTest, string OutputPath, bool Dark);

    [STAThread]
    public static void Main(string[] args)
    {
        var options = Parse(args);

        if (options.SelfTest)
        {
            SelfTest.Run(options);
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    private static Options Parse(string[] args)
    {
        var selfTest = false;
        var output = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qihang-gui-selftest.png");
        var dark = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--self-test":
                    selfTest = true;
                    break;
                case "--dark":
                    dark = true;
                    break;
                case "--out" when i + 1 < args.Length:
                    output = args[++i];
                    break;
                case "--out":
                    break;
            }
        }

        return new Options(selfTest, output, dark);
    }
}

internal static class PlatformFactory
{
    public static IStartupPlatform Create() => PlatformDetector.Detect() switch
    {
        StartupPlatform.Windows when OperatingSystem.IsWindows() => new WindowsStartupPlatform(),
        StartupPlatform.MacOS when OperatingSystem.IsMacOS() => new MacStartupPlatform(),
        StartupPlatform.Bsd when OperatingSystem.IsFreeBSD() => new BsdStartupPlatform(),
        _ => new LinuxStartupPlatform()
    };
}
