using System.Runtime.InteropServices;
using StartupManager.Core.Models;

namespace StartupManager.Core.Services;

public static class PlatformDetector
{
    public static StartupPlatform Detect()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return StartupPlatform.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return StartupPlatform.MacOS;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.FreeBSD)) return StartupPlatform.Bsd;
        return StartupPlatform.Linux;
    }

    public static string Describe() => RuntimeInformation.OSDescription;

    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    public static bool IsMacOS => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
}
