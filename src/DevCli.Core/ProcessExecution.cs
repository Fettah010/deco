namespace DevCli.Core;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, TimeSpan Duration);

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(
        string exe,
        IReadOnlyList<string> args,
        string? workingDirectory = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? env = null);
}
