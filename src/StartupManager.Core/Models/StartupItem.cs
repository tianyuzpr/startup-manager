namespace StartupManager.Core.Models;

/// <summary>
/// One autostart entry on any supported platform. The shape is deliberately
/// close to the Windows-only <c>ManagedEntry</c> so a future UI can render
/// every platform with the same template.
/// </summary>
public sealed class StartupItem
{
    /// <summary>Stable identity within a platform, e.g. <c>systemd:ssh.service</c>.</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required StartupSource Source { get; init; }

    public StartupScope Scope { get; init; } = StartupScope.System;

    public string CommandLine { get; init; } = string.Empty;

    public string? ExecutablePath { get; init; }

    public bool Enabled { get; init; } = true;

    public StartupRunState State { get; init; } = StartupRunState.Unknown;

    public bool IsProtected { get; init; }

    public string? ProtectionReason { get; init; }

    /// <summary>Free-form line shown under the name, e.g. the unit description.</summary>
    public string? Details { get; init; }

    /// <summary>Provider-private data used to perform actions later.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public string SourceLabel => Source.Label();

    public string ScopeLabel => Scope == StartupScope.System ? "系统级" : "当前用户";

    public string StateLabel => State switch
    {
        StartupRunState.Running => "运行中",
        StartupRunState.NotRunning => "未运行",
        _ => "状态未知"
    };
}
