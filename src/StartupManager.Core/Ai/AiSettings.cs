using System.Text.Json;
using System.Text.Json.Serialization;

namespace StartupManager.Core.Ai;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiApiFormat
{
    /// <summary>OpenAI-compatible Chat Completions API.</summary>
    OpenAi,

    /// <summary>Anthropic Messages API.</summary>
    Anthropic,

    /// <summary>A user supplied JSON request template and response path.</summary>
    Custom
}

/// <summary>A provider preset shown in the settings UI. Every field stays editable.</summary>
public sealed record AiProviderPreset(
    string Id,
    string DisplayName,
    AiApiFormat Format,
    string BaseUrl,
    IReadOnlyList<string> Models,
    bool RequiresApiKey)
{
    public bool IsCustom => string.Equals(Id, "custom", StringComparison.Ordinal);
}

public static class AiProviderCatalog
{
    public const string CustomId = "custom";

    public static IReadOnlyList<AiProviderPreset> Presets { get; } =
    [
        new(
            "deepseek",
            "DeepSeek（深度求索）",
            AiApiFormat.OpenAi,
            "https://api.deepseek.com",
            ["deepseek-flash", "deepseek-v4-pro"],
            RequiresApiKey: true),
        new(
            "moonshot",
            "Moonshot（月之暗面）",
            AiApiFormat.OpenAi,
            "https://api.moonshot.cn/v1",
            ["kimi-k3.1-pro", "kimi-k3.1-pro-highspeed", "kimi-k3", "kimi-k2.7-code"],
            RequiresApiKey: true),
        new(
            "openai",
            "OpenAI",
            AiApiFormat.OpenAi,
            "https://api.openai.com/v1",
            ["gpt-6-sol", "gpt-6-luna", "gpt-6-astra", "gpt-5.5", "gpt-5.4-mini", "gpt-5.4-nano"],
            RequiresApiKey: true),
        new(
            "anthropic",
            "Anthropic（Claude）",
            AiApiFormat.Anthropic,
            "https://api.anthropic.com/v1",
            ["claude-opus-4-6", "claude-sonnet-4-6", "claude-haiku-4-5"],
            RequiresApiKey: true),
        new(
            CustomId,
            "自定义模型提供商",
            AiApiFormat.OpenAi,
            string.Empty,
            Array.Empty<string>(),
            RequiresApiKey: false)
    ];

    public static AiProviderPreset Custom => Find(CustomId)!;

    public static AiProviderPreset? Find(string? id)
        => Presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
           ?? Presets.FirstOrDefault(p => string.Equals(p.Id, "deepseek", StringComparison.OrdinalIgnoreCase));

    public static bool IsCustom(string? id)
        => string.Equals(id, CustomId, StringComparison.OrdinalIgnoreCase);
}

public sealed class AiSettings
{
    public const string DefaultCustomRequestTemplate = """
        {
          "model": "{{model}}",
          "messages": [
            { "role": "system", "content": "{{system}}" },
            { "role": "user", "content": "{{prompt}}" }
          ],
          "stream": false
        }
        """;

    public string ProviderId { get; set; } = "deepseek";
    public AiApiFormat Format { get; set; } = AiApiFormat.OpenAi;
    public string BaseUrl { get; set; } = "https://api.deepseek.com";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "deepseek-flash";
    public List<string> Models { get; set; } = ["deepseek-flash", "deepseek-v4-pro"];
    public int TimeoutSeconds { get; set; } = 60;

    // Only used when Format is Custom.
    public string CustomRequestTemplate { get; set; } = DefaultCustomRequestTemplate;
    public string CustomResponsePath { get; set; } = "choices[0].message.content";
    public string CustomAuthHeader { get; set; } = "Authorization";
    public string CustomAuthPrefix { get; set; } = "Bearer ";

    [JsonIgnore]
    public bool IsCustomProvider => AiProviderCatalog.IsCustom(ProviderId);

    [JsonIgnore]
    public bool IsReady
    {
        get
        {
            if (string.IsNullOrWhiteSpace(BaseUrl) || string.IsNullOrWhiteSpace(Model)) return false;
            if (!IsCustomProvider && string.IsNullOrWhiteSpace(ApiKey)) return false;
            if (Format == AiApiFormat.Custom && !AiProtocol.IsValidCustomTemplate(CustomRequestTemplate, out _))
            {
                return false;
            }

            return true;
        }
    }

    public AiProviderPreset Preset => AiProviderCatalog.Find(ProviderId) ?? AiProviderCatalog.Custom;

    /// <summary>Fill a preset's defaults, keeping the API key and any custom template.</summary>
    public void ApplyPreset(AiProviderPreset preset)
    {
        ProviderId = preset.Id;
        Format = preset.Format;
        BaseUrl = preset.BaseUrl;
        Models = preset.Models.ToList();
        if (!Models.Contains(Model, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(Model) || !preset.IsCustom)
            {
                Model = preset.Models.FirstOrDefault() ?? string.Empty;
            }
        }
    }

    public void Normalize()
    {
        TimeoutSeconds = TimeoutSeconds <= 0 ? 60 : Math.Clamp(TimeoutSeconds, 5, 300);
        if (string.IsNullOrWhiteSpace(CustomRequestTemplate))
        {
            CustomRequestTemplate = DefaultCustomRequestTemplate;
        }

        if (string.IsNullOrWhiteSpace(CustomResponsePath))
        {
            CustomResponsePath = "choices[0].message.content";
        }

        if (string.IsNullOrWhiteSpace(CustomAuthHeader))
        {
            CustomAuthHeader = "Authorization";
        }

        Models = Models
            .Select(m => m.Trim())
            .Where(m => m.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(Model))
        {
            Model = Model.Trim();
            if (!Models.Contains(Model, StringComparer.OrdinalIgnoreCase))
            {
                Models.Insert(0, Model);
            }
        }
        else if (Models.Count > 0)
        {
            Model = Models[0];
        }
    }
}

public enum AiAdviceCategory
{
    System,
    ThirdParty,
    Bloat,
    Other,
    Unknown
}

public enum AiAdviceAction
{
    Keep,
    Optional,
    Disable,
    Review
}

public sealed record AiAdvice(
    string Id,
    AiAdviceCategory Category,
    AiAdviceAction Action,
    string Reason);

public sealed record AiAnalysisResult(
    bool Success,
    IReadOnlyList<AiAdvice> Advice,
    string? Error,
    AiTokenUsage? Usage = null)
{
    public static AiAnalysisResult Ok(IReadOnlyList<AiAdvice> advice, AiTokenUsage? usage = null)
        => new(true, advice, null, usage);

    public static AiAnalysisResult Fail(string error)
        => new(false, Array.Empty<AiAdvice>(), error);
}

public sealed record AiTokenUsage(
    int InputTokens,
    int OutputTokens,
    int CachedInputTokens = 0)
{
    public int TotalTokens => InputTokens + OutputTokens;

    public AiTokenUsage Add(AiTokenUsage? other)
        => other is null
            ? this
            : new AiTokenUsage(
                InputTokens + other.InputTokens,
                OutputTokens + other.OutputTokens,
                CachedInputTokens + other.CachedInputTokens);
}

public sealed class AiStreamUpdate
{
    public int BatchIndex { get; init; }
    public int BatchCount { get; init; }
    public string Delta { get; init; } = string.Empty;
    public bool IsFirstToken { get; init; }
    public bool BatchCompleted { get; init; }
    public AiTokenUsage? Usage { get; init; }
}

/// <summary>Neutral payload sent to the model, shaped for both frontends.</summary>
public sealed record AiStartupItem(
    string Id,
    string Name,
    string Source,
    string Scope,
    string CommandLine,
    bool Enabled,
    bool IsProtected,
    string? Details);
