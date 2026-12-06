namespace StartupManager.Core.Models;

public enum StartupPlatform
{
    Windows,
    Linux,
    MacOS,
    Bsd
}

public enum StartupScope
{
    System,
    User
}

public enum StartupRunState
{
    Running,
    NotRunning,
    Unknown
}

public enum StartupSource
{
    WindowsService,
    RegistryRun,
    StartupFolder,
    ScheduledTask,
    Systemd,
    SystemdUser,
    SysVInit,
    OpenRC,
    Runit,
    XdgAutostart,
    CronReboot,
    RcLocal,
    Launchd,
    LaunchdUser,
    LoginItem,
    BrewService,
    FreeBsdRc,
    OpenBsdRcctl
}

public static class StartupSourceExtensions
{
    public static string Label(this StartupSource source) => source switch
    {
        StartupSource.WindowsService => "Windows 服务",
        StartupSource.RegistryRun => "注册表 Run",
        StartupSource.StartupFolder => "启动文件夹",
        StartupSource.ScheduledTask => "计划任务",
        StartupSource.Systemd => "systemd 系统服务",
        StartupSource.SystemdUser => "systemd 用户服务",
        StartupSource.SysVInit => "SysV init",
        StartupSource.OpenRC => "OpenRC",
        StartupSource.Runit => "runit",
        StartupSource.XdgAutostart => "XDG 自启动",
        StartupSource.CronReboot => "cron @reboot",
        StartupSource.RcLocal => "rc.local",
        StartupSource.Launchd => "launchd 服务",
        StartupSource.LaunchdUser => "launchd 用户代理",
        StartupSource.LoginItem => "登录项",
        StartupSource.BrewService => "Homebrew 服务",
        StartupSource.FreeBsdRc => "FreeBSD rc.d",
        StartupSource.OpenBsdRcctl => "OpenBSD rcctl",
        _ => source.ToString()
    };
}
