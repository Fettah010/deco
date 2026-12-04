using System.Diagnostics;
using DevCli.Core;

namespace DevCli.Infrastructure;

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(
        string exe,
        IReadOnlyList<string> args,
        string? workingDirectory = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? env = null)
    {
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

        if (env is not null)
        {
            foreach ((string k, string v) in env)
            {
                psi.Environment[k] = v;
            }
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
                throw new Core.DecoException($"Could not start '{exe}'.", "process-start-failed");
            }
        }
        catch (Core.DecoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new Core.DecoException($"Could not start '{exe}': {ex.Message}", "process-start-failed");
        }

        Task<string> outTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> errTask = proc.StandardError.ReadToEndAsync(cancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout.HasValue)
        {
            cts.CancelAfter(timeout.Value);
        }

        try
        {
            await proc.WaitForExitAsync(cts.Token);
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
                // Best effort; preserve the cancellation or timeout as the primary error.
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new Core.DecoException(
                $"'{exe}' timed out after {timeout?.TotalSeconds}s.",
                "process-timeout");
        }

        string stdout = await outTask;
        string stderr = await errTask;
        sw.Stop();
        return new ProcessResult(proc.ExitCode, stdout, stderr, sw.Elapsed);
    }
}
