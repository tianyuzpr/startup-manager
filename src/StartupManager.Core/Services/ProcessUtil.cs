using System.Diagnostics;

namespace StartupManager.Core.Services;

public static class ProcessUtil
{
    public static bool IsRunning(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return false;

        var target = Normalize(executablePath);
        if (target.Length == 0) return false;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var file = process.MainModule?.FileName;
                if (file is not null && string.Equals(Normalize(file), target, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch
            {
                // Access denied for other users' processes; skip.
            }
            finally
            {
                process.Dispose();
            }
        }

        return false;
    }

    public static IReadOnlyList<int> FindProcessIds(string? executablePath)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(executablePath)) return result;

        var target = Normalize(executablePath);
        if (target.Length == 0) return result;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var file = process.MainModule?.FileName;
                if (file is not null && string.Equals(Normalize(file), target, StringComparison.Ordinal))
                {
                    result.Add(process.Id);
                }
            }
            catch
            {
                // ignored
            }
            finally
            {
                process.Dispose();
            }
        }

        return result;
    }

    public static bool TryAnchor(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            };
            using var process = Process.Start(info);
            return process is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string Normalize(string path)
    {
        var value = path.Trim();
        if (value.Length > 1 && (value[0] == '"' || value[0] == '\'')) value = value.Trim('"', '\'');
        try
        {
            return Path.GetFullPath(value);
        }
        catch
        {
            return value;
        }
    }
}
