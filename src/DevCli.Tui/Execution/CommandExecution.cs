using System.Collections.Concurrent;
using System.Diagnostics;
using DevCli.Core;
using DevCli.Tui.Commands;

namespace DevCli.Tui.Execution;

/// <summary>
/// Owns one child `deco` run. Output lines are queued from reader threads and
/// drained by the UI thread, so no Terminal.Gui view is touched off-thread.
/// </summary>
public sealed class CommandExecution : IDisposable
{
    public const int MaxRetainedLines = 5000;

    private readonly IStreamingProcessRunner _runner;
    private readonly ConcurrentQueue<ExecutionLine> _pending = new();
    private readonly List<ExecutionLine> _lines = [];
    private readonly CancellationTokenSource _cts = new();
    private readonly Stopwatch _clock = new();
    private readonly string _exe;
    private readonly string[] _args;
    private Task<ProcessResult>? _task;
    private bool _cancelRequested;

    public CommandExecution(
        IStreamingProcessRunner runner,
        string launchExe,
        IReadOnlyList<string> launchPrefix,
        CommandInvocation invocation,
        string? projectRoot,
        string verbosity)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(launchPrefix);
        ArgumentNullException.ThrowIfNull(invocation);

        _runner = runner;
        Invocation = invocation;
        WorkingDirectory = projectRoot;
        _exe = launchExe;
        _args = CommandArgumentBuilder.Build(launchPrefix, invocation, projectRoot, verbosity);
        DisplayCommand = CommandArgumentBuilder.Display([launchExe, .. _args]);
    }

    public CommandInvocation Invocation { get; }

    public string DisplayCommand { get; }

    public string? WorkingDirectory { get; }

    public IReadOnlyList<ExecutionLine> Lines => _lines;

    public int DroppedLines { get; private set; }

    public TimeSpan Elapsed => _clock.Elapsed;

    public int? ExitCode { get; private set; }

    public string? Failure { get; private set; }

    public ExecutionPhase Phase
    {
        get
        {
            if (_task is null)
            {
                return ExecutionPhase.Idle;
            }

            if (!_task.IsCompleted)
            {
                return ExecutionPhase.Running;
            }

            if (_cancelRequested || _task.IsCanceled)
            {
                return ExecutionPhase.Canceled;
            }

            if (_task.IsFaulted)
            {
                return ExecutionPhase.Failed;
            }

            return ExitCode == 0 ? ExecutionPhase.Succeeded : ExecutionPhase.Failed;
        }
    }

    public void Start()
    {
        if (_task is not null)
        {
            throw new InvalidOperationException("This execution has already started.");
        }

        _clock.Start();
        _task = Task.Run(() => _runner.RunStreamingAsync(
            _exe,
            _args,
            WorkingDirectory,
            line => _pending.Enqueue(new ExecutionLine(line.Timestamp, line.IsError, line.Text)),
            _cts.Token));
    }

    /// <summary>Moves queued lines into the retained log. UI thread only.</summary>
    public IReadOnlyList<ExecutionLine> Drain()
    {
        if (_pending.IsEmpty)
        {
            return [];
        }

        var drained = new List<ExecutionLine>();
        while (_pending.TryDequeue(out ExecutionLine? line))
        {
            drained.Add(line);
        }

        _lines.AddRange(drained);
        if (_lines.Count > MaxRetainedLines)
        {
            int overflow = _lines.Count - MaxRetainedLines;
            _lines.RemoveRange(0, overflow);
            DroppedLines += overflow;
        }

        return drained;
    }

    /// <summary>Called on the UI thread once the task is complete.</summary>
    public void Complete()
    {
        if (_task is null || !_task.IsCompleted)
        {
            return;
        }

        _clock.Stop();
        Drain();

        if (_cancelRequested || _task.IsCanceled)
        {
            Failure = "Interrupted. The child process was killed — this is not a rollback.";
            return;
        }

        if (_task.IsFaulted)
        {
            Failure = _task.Exception?.GetBaseException().Message ?? "The command could not be started.";
            return;
        }

        ProcessResult result = _task.Result;
        ExitCode = result.ExitCode;
        Failure = result.ExitCode == 0 ? null : $"Exited with code {result.ExitCode}.";
    }

    public void Cancel()
    {
        if (_task is null || _task.IsCompleted)
        {
            return;
        }

        _cancelRequested = true;
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already torn down.
        }
    }

    public string BuildLogText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(DisplayCommand);
        sb.AppendLine($"working directory: {WorkingDirectory ?? "(default)"}");
        sb.AppendLine();
        foreach (ExecutionLine line in _lines)
        {
            sb.Append(line.IsError ? "[stderr] " : string.Empty).AppendLine(line.Text);
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        try
        {
            _cts.Cancel();
        }
        catch
        {
            // Best effort.
        }

        _cts.Dispose();
    }
}
