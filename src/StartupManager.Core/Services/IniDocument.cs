using System.Text;

namespace StartupManager.Core.Services;

/// <summary>
/// Minimal INI reader/writer that preserves line order and comments. Good
/// enough for .desktop files, rc.conf and similar shell-ini formats.
/// </summary>
public sealed class IniDocument
{
    private readonly List<string> _lines;

    private IniDocument(List<string> lines) => _lines = lines;

    public static IniDocument Parse(string text)
        => new(text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList());

    public static IniDocument Load(string path)
        => Parse(PathUtil.ReadTextOrNull(path) ?? string.Empty);

    public string? Get(string section, string key)
    {
        var current = string.Empty;
        foreach (var line in _lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] is '#' or ';') continue;

            if (trimmed[0] == '[' && trimmed[^1] == ']')
            {
                current = trimmed[1..^1].Trim();
                continue;
            }

            if (!string.Equals(current, section, StringComparison.OrdinalIgnoreCase)) continue;

            var split = trimmed.IndexOf('=');
            if (split <= 0) continue;
            if (string.Equals(trimmed[..split].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[(split + 1)..].Trim();
            }
        }

        return null;
    }

    public IReadOnlyDictionary<string, string> Section(string section)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var current = string.Empty;

        foreach (var line in _lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] is '#' or ';') continue;

            if (trimmed[0] == '[' && trimmed[^1] == ']')
            {
                current = trimmed[1..^1].Trim();
                continue;
            }

            if (!string.Equals(current, section, StringComparison.OrdinalIgnoreCase)) continue;

            var split = trimmed.IndexOf('=');
            if (split <= 0) continue;
            result[trimmed[..split].Trim()] = trimmed[(split + 1)..].Trim();
        }

        return result;
    }

    public void Set(string section, string key, string value)
    {
        var sectionIndex = -1;
        var insertAt = -1;
        var current = string.Empty;

        for (var i = 0; i < _lines.Count; i++)
        {
            var trimmed = _lines[i].Trim();
            if (trimmed.Length == 0 || trimmed[0] is '#' or ';') continue;

            if (trimmed[0] == '[' && trimmed[^1] == ']')
            {
                current = trimmed[1..^1].Trim();
                if (string.Equals(current, section, StringComparison.OrdinalIgnoreCase))
                {
                    sectionIndex = i;
                    insertAt = i + 1;
                }
                continue;
            }

            if (sectionIndex < 0 || !string.Equals(current, section, StringComparison.OrdinalIgnoreCase)) continue;

            var split = trimmed.IndexOf('=');
            if (split <= 0) continue;
            if (string.Equals(trimmed[..split].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                _lines[i] = $"{key}={value}";
                return;
            }

            insertAt = i + 1;
        }

        if (sectionIndex < 0)
        {
            if (_lines.Count > 0 && _lines[^1].Length > 0) _lines.Add(string.Empty);
            _lines.Add($"[{section}]");
            _lines.Add($"{key}={value}");
            return;
        }

        _lines.Insert(insertAt < 0 ? sectionIndex + 1 : insertAt, $"{key}={value}");
    }

    public string ToText()
    {
        var builder = new StringBuilder();
        foreach (var line in _lines) builder.AppendLine(line);
        return builder.ToString();
    }

    public bool Save(string path) => PathUtil.WriteText(path, ToText());
}
