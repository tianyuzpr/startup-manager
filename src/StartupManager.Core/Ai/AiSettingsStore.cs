using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StartupManager.Core.Ai;

/// <summary>
/// Reads and writes ai.json. The file is created only when the user presses
/// Save in settings; a missing or unreadable file simply means "AI not set up".
/// </summary>
public sealed class AiSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true
    };

    public AiSettingsStore(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath)
            ? StartupManager.Core.Services.AppDataPaths.AiSettingsFile
            : filePath;
    }

    public string FilePath { get; }

    public AiSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AiSettings();

            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AiSettings>(json, JsonOptions) ?? new AiSettings();
            settings.Normalize();
            return settings;
        }
        catch
        {
            // A broken settings file must never stop the application; AI simply
            // stays unavailable until the user saves settings again.
            return new AiSettings();
        }
    }

    public bool Save(AiSettings settings)
    {
        try
        {
            settings.Normalize();

            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(FilePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(
                        FilePath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch
                {
                    // Best effort: the user's home directory may already be private.
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
