namespace StartupManager.Core.Services;

/// <summary>
/// Where Qihang keeps its per-user settings. Windows matches the legacy WPF
/// app's %LOCALAPPDATA%\StartupManager folder so both frontends share files.
/// Linux and macOS follow their usual user configuration conventions.
/// </summary>
public static class AppDataPaths
{
    public static string Root { get; } = ResolveRoot();

    public static string AiSettingsFile => Path.Combine(Root, "ai.json");

    public static string AiSuggestionsFile => Path.Combine(Root, "ai-suggestions.json");

    private static string ResolveRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "StartupManager");
        }

        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(
                PathUtil.Home,
                "Library",
                "Application Support",
                "Qihang");
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var baseDirectory = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(PathUtil.Home, ".config");

        return Path.Combine(baseDirectory, "qihang");
    }
}
