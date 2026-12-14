using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StartupManager.Core.Ai;

/// <summary>One startup item plus the advice returned for it, as shown in the AI window.</summary>
public sealed class AiSuggestionItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string CommandLine { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool IsProtected { get; set; }
    public string? Details { get; set; }
    public AiAdviceCategory Category { get; set; } = AiAdviceCategory.Unknown;
    public AiAdviceAction Action { get; set; } = AiAdviceAction.Review;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>The last "analyze all" result, persisted so it survives restarts.</summary>
public sealed class AiSuggestionSnapshot
{
    public DateTime GeneratedAtUtc { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public AiTokenUsage? Usage { get; set; }
    public double TokensPerSecond { get; set; }
    public double FirstTokenSeconds { get; set; }
    public double ElapsedSeconds { get; set; }
    public List<AiSuggestionItem> Items { get; set; } = [];

    public bool HasItems => Items.Count > 0;
}

public static class AiSuggestionComposer
{
    public static AiSuggestionSnapshot Compose(
        AiSettings settings,
        string platform,
        IReadOnlyList<AiStartupItem> items,
        IReadOnlyList<AiAdvice> advice,
        string? protectedReason = null,
        string? missingReason = null,
        DateTime? generatedAtUtc = null)
    {
        var byId = advice
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var result = new AiSuggestionSnapshot
        {
            GeneratedAtUtc = generatedAtUtc ?? DateTime.UtcNow,
            ProviderId = settings.ProviderId,
            Model = settings.Model,
            Platform = platform
        };

        foreach (var item in items)
        {
            byId.TryGetValue(item.Id, out var found);
            var category = found?.Category ?? AiAdviceCategory.Other;
            var action = found?.Action ?? AiAdviceAction.Review;
            var reason = found?.Reason ?? missingReason ?? string.Empty;

            if (item.IsProtected)
            {
                // A protected item cannot be removed; never display it as removable
                // even if a model ignores that rule.
                category = AiAdviceCategory.System;
                action = AiAdviceAction.Keep;
                reason = protectedReason ?? reason;
            }

            result.Items.Add(new AiSuggestionItem
            {
                Id = item.Id,
                Name = item.Name,
                Source = item.Source,
                Scope = item.Scope,
                CommandLine = item.CommandLine,
                Enabled = item.Enabled,
                IsProtected = item.IsProtected,
                Details = item.Details,
                Category = category,
                Action = action,
                Reason = reason
            });
        }

        return result;
    }
}

/// <summary>Stores the latest analyze-all result in ai-suggestions.json.</summary>
public sealed class AiSuggestionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true
    };

    public AiSuggestionStore(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath)
            ? StartupManager.Core.Services.AppDataPaths.AiSuggestionsFile
            : filePath;
    }

    public string FilePath { get; }

    public AiSuggestionSnapshot? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<AiSuggestionSnapshot>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public bool Save(AiSuggestionSnapshot snapshot)
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            File.WriteAllText(FilePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch
                {
                    // Best effort.
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool Delete()
    {
        try
        {
            if (!File.Exists(FilePath)) return true;
            File.Delete(FilePath);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
