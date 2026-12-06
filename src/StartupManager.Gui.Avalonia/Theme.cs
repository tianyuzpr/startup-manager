using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
namespace StartupManager.Gui.Avalonia;

public sealed record ThemePalette(
    Color Window,
    Color Sidebar,
    Color Surface,
    Color SurfaceAlt,
    Color Border,
    Color Text,
    Color Muted,
    Color Accent,
    Color AccentSoft,
    Color Success,
    Color Warning,
    Color Danger,
    Color DangerSoft,
    Color Selection);

/// <summary>
/// Light and dark palettes plus the small set of brushes the views bind to.
/// The palette mirrors Themes/Light.xaml and Themes/Dark.xaml in the WPF app
/// so both frontends look like the same product.
/// </summary>
public static class Palette
{
    public static readonly ThemePalette Light = new(
        Window: Color.Parse("#F6F7FB"),
        Sidebar: Color.Parse("#FFFFFF"),
        Surface: Color.Parse("#FFFFFF"),
        SurfaceAlt: Color.Parse("#EEF1F7"),
        Border: Color.Parse("#DDE2EC"),
        Text: Color.Parse("#12161E"),
        Muted: Color.Parse("#5A6478"),
        Accent: Color.Parse("#6366F1"),
        AccentSoft: Color.Parse("#E7E8FE"),
        Success: Color.Parse("#16A34A"),
        Warning: Color.Parse("#D97706"),
        Danger: Color.Parse("#DC2626"),
        DangerSoft: Color.Parse("#FEE2E2"),
        Selection: Color.Parse("#E7E8FE"));

    public static readonly ThemePalette Dark = new(
        Window: Color.Parse("#0F1117"),
        Sidebar: Color.Parse("#12161E"),
        Surface: Color.Parse("#171B24"),
        SurfaceAlt: Color.Parse("#1D2230"),
        Border: Color.Parse("#2A3142"),
        Text: Color.Parse("#E8ECF4"),
        Muted: Color.Parse("#B3BDCD"),
        Accent: Color.Parse("#818CF8"),
        AccentSoft: Color.Parse("#24284A"),
        Success: Color.Parse("#34D399"),
        Warning: Color.Parse("#FBBF24"),
        Danger: Color.Parse("#F87171"),
        DangerSoft: Color.Parse("#3A1D22"),
        Selection: Color.Parse("#232842"));

    public static ThemePalette Current { get; private set; } = Light;

    public static bool IsDark { get; private set; }

    public static void Apply(Application application, bool dark)
    {
        IsDark = dark;
        Current = dark ? Dark : Light;

        application.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        
        Set(application, "QhWindow", Current.Window);
        Set(application, "QhSidebar", Current.Sidebar);
        Set(application, "QhSurface", Current.Surface);
        Set(application, "QhSurfaceAlt", Current.SurfaceAlt);
        Set(application, "QhBorder", Current.Border);
        Set(application, "QhText", Current.Text);
        Set(application, "QhMuted", Current.Muted);
        Set(application, "QhAccent", Current.Accent);
        Set(application, "QhAccentSoft", Current.AccentSoft);
        Set(application, "QhSuccess", Current.Success);
        Set(application, "QhWarning", Current.Warning);
        Set(application, "QhDanger", Current.Danger);
        Set(application, "QhDangerSoft", Current.DangerSoft);
        Set(application, "QhSelection", Current.Selection);
    }

    private static void Set(Application application, string key, Color color)
        => application.Resources[key] = new SolidColorBrush(color);
}
