using System.Diagnostics;
using System.Text;

namespace DevCli.Infrastructure;

/// <summary>
/// Runs a child process and streams stdout/stderr line by line. Used by the TUI,
/// which must never let a child render over the Terminal.Gui surface directly.
/// Drains both streams concurrently, kills the whole tree on cancellation, and
/// reports the real exit code.
/// </summary>
public sealed class StreamingProcessRunner : IStreamingProcessRunner
{
    public async Task<ProcessResult> RunStreamingAsync(
        string exe,
        IReadOnlyList<string> args,
        string? workingDirectory,
        Action<ProcessStreamLine> onLine,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onLine);
        ArgumentNullException.ThrowIfNull(args);

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        var sw = Stopwatch.StartNew();
        using var proc = new Process { StartInfo = psi };
        try
        {
            if (!proc.Start())
            {
                throw new DecoException($"Could not start '{exe}'.", "process-start-failed");
            }
        }
        catch (DecoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DecoException($"Could not start '{exe}': {ex.Message}", "process-start-failed");
        }

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        void Publish(bool isError, string text, StringBuilder sink)
        {
            lock (sink)
            {
                sink.AppendLine(text);
            }

            try
            {
                onLine(new ProcessStreamLine(DateTimeOffset.Now, isError, text));
            }
            catch
            {
                // A failing UI sink must never take down the child process pump.
            }
        }

        static async Task PumpAsync(StreamReader reader, bool isError, StringBuilder sink, Action<bool, string, StringBuilder> publish)
        {
            string? line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                publish(isError, line, sink);
            }
        }

        Task outTask = PumpAsync(proc.StandardOutput, false, stdout, Publish);
        Task errTask = PumpAsync(proc.StandardError, true, stderr, Publish);

        try
        {
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best effort: cancellation stays the primary outcome.
            }

            await DrainAsync(outTask, errTask).ConfigureAwait(false);
            throw;
        }

        await DrainAsync(outTask, errTask).ConfigureAwait(false);
        sw.Stop();
        return new ProcessResult(proc.ExitCode, stdout.ToString(), stderr.ToString(), sw.Elapsed);
    }

    private static async Task DrainAsync(params Task[] tasks)
    {
        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch
        {
            // A reader stuck after a killed process must not hang the caller.
        }
    }
}
