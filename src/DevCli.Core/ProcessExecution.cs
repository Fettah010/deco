namespace DevCli.Core;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, TimeSpan Duration);

/// <summary>One line of child-process output, tagged with its source stream.</summary>
public sealed record ProcessStreamLine(DateTimeOffset Timestamp, bool IsError, string Text);

/// <summary>
/// Streaming variant of <see cref="IProcessRunner"/>: delivers stdout/stderr lines as
/// they arrive so a UI can render live output. Implementations live in
/// DevCli.Infrastructure; Core only owns the contract.
/// </summary>
public interface IStreamingProcessRunner
{
    Task<ProcessResult> RunStreamingAsync(
        string exe,
        IReadOnlyList<string> args,
        string? workingDirectory,
        Action<ProcessStreamLine> onLine,
        CancellationToken cancellationToken = default);
}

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
