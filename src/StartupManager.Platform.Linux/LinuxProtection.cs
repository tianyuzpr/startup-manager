namespace StartupManager.Platform.Linux;

/// <summary>
/// Units that keep the machine reachable or that are part of the base system.
/// They are still listed, but toggling or deleting them is refused.
/// </summary>
internal static class LinuxProtection
{
    private static readonly HashSet<string> ProtectedUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "systemd-journald.service",
        "systemd-logind.service",
        "systemd-udevd.service",
        "systemd-resolved.service",
        "systemd-timesyncd.service",
        "dbus.service",
        "dbus-broker.service",
        "polkit.service",
        "sshd.service",
        "ssh.service",
        "NetworkManager.service",
        "networking.service",
        "cron.service",
        "crond.service",
        "rsyslog.service",
        "syslog.service",
        "auditd.service",
        "apparmor.service",
        "firewalld.service"
    };

    public static bool IsProtectedUnit(string unit) => ProtectedUnits.Contains(unit);

    public static string? ReasonFor(string unit)
        => IsProtectedUnit(unit) ? "系统关键服务，禁止在此修改。" : null;
}
