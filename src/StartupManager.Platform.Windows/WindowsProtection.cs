namespace StartupManager.Platform.Windows;

internal static class WindowsProtection
{
    private static readonly HashSet<string> ProtectedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "DcomLaunch", "LSM", "Winmgmt", "EventLog", "Schedule",
        "WinDefend", "wscsvc", "SamSs", "BrokerInfrastructure", "Power",
        "PlugPlay", "SystemEventsBroker", "gpsvc", "ProfSvc", "Themes",
        "Audiosrv", "AudioEndpointBuilder", "Dhcp", "Dnscache", "LanmanWorkstation"
    };

    public static bool IsProtectedService(string name) => ProtectedServices.Contains(name);

    public static string? ReasonFor(string name)
        => IsProtectedService(name) ? "Windows 关键服务，禁止在此修改。" : null;
}
