using System.Diagnostics;
using System.Text;

namespace StartupManager.Core.Services;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;
}

/// <summary>
/// Runs a native tool with a real argument list (no shell quoting) and returns
/// its output. Never throws: a missing tool or a timeout becomes an error
/// result so one broken provider cannot take the whole scan down.
/// </summary>
public static class CommandRunner
{
    public static async Task<CommandResult> RunAsync(
        string fileName,
        IEnumerable<string>? arguments = null,
        string? standardInput = null,
        int timeoutMs = 10_000,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                psi.ArgumentList.Add(argument);
            }
        }

        Process? process = null;
        try
        {
            process = Process.Start(psi);
            if (process is null)
            {
                return new CommandResult(-1, string.Empty, $"无法启动 {fileName}");
            }

            if (standardInput is not null)
            {
                await process.StandardInput.WriteAsync(standardInput).ConfigureAwait(false);
                await process.StandardInput.FlushAsync().ConfigureAwait(false);
                process.StandardInput.Close();
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);

            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                return new CommandResult(-1, string.Empty, $"{fileName} 执行超时");
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new CommandResult(process.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            if (process is not null) TryKill(process);
            return new CommandResult(-1, string.Empty, ex.Message);
        }
        finally
        {
            process?.Dispose();
        }
    }

    /// <summary>Locate an executable on PATH; returns null when absent.</summary>
    public static string? Which(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;
        if (Path.IsPathRooted(executable)) return File.Exists(executable) ? executable : null;

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim(), executable);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public static bool Exists(string executable) => Which(executable) is not null;

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignored
        }
    }
}
