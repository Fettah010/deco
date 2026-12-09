using DevCli.Core;
using DevCli.Tui.Commands;
using DevCli.Tui.Execution;

namespace DevCli.Tui.Tests;

public sealed class CommandExecutionTests
{
    private static CommandInvocation Invocation() =>
        new("build msix", ["--validate"], CommandRisk.LocalMutating, DryRunSupported: true, HasDryRun: true, InteractiveOnly: false);

    private static async Task WaitForCompletionAsync(CommandExecution execution)
    {
        for (int i = 0; i < 200 && execution.Phase == ExecutionPhase.Running; i++)
        {
            await Task.Delay(10);
            execution.Drain();
        }

        execution.Complete();
    }

    [Fact]
    public async Task Drains_output_into_a_retained_log_and_reports_success()
    {
        var runner = new FakeRunner(lines: 25, exitCode: 0);
        using var execution = new CommandExecution(runner, "deco.exe", [], Invocation(), "D:\\repo", "normal");

        execution.Start();
        await WaitForCompletionAsync(execution);

        Assert.Equal(ExecutionPhase.Succeeded, execution.Phase);
        Assert.Empty(execution.Drain());
        Assert.Contains(execution.Lines, l => l.Text == "line 24");
        Assert.Null(execution.Failure);
        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("--format", execution.DisplayCommand, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retained_log_is_capped_and_counts_dropped_lines()
    {
        int extra = CommandExecution.MaxRetainedLines + 120;
        var runner = new FakeRunner(lines: extra, exitCode: 0);
        using var execution = new CommandExecution(runner, "deco.exe", [], Invocation(), null, "quiet");

        execution.Start();
        await WaitForCompletionAsync(execution);

        Assert.Equal(CommandExecution.MaxRetainedLines, execution.Lines.Count);
        Assert.Equal(120, execution.DroppedLines);
        Assert.Equal($"line {extra - 1}", execution.Lines[^1].Text);
        Assert.DoesNotContain(execution.Lines, l => l.Text == "line 0");
    }

    [Fact]
    public async Task Non_zero_exit_is_reported_as_failure_not_an_exception()
    {
        var runner = new FakeRunner(lines: 3, exitCode: 2);
        using var execution = new CommandExecution(runner, "deco.exe", [], Invocation(), null, "normal");

        execution.Start();
        await WaitForCompletionAsync(execution);

        Assert.Equal(ExecutionPhase.Failed, execution.Phase);
        Assert.Equal(2, execution.ExitCode);
        Assert.Contains("code 2", execution.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stderr_lines_are_marked_for_the_viewer()
    {
        var runner = new FakeRunner(lines: 4, exitCode: 0, errorEveryNth: 2);
        using var execution = new CommandExecution(runner, "deco.exe", [], Invocation(), null, "normal");

        execution.Start();
        await WaitForCompletionAsync(execution);

        Assert.Contains(execution.Lines, l => l.IsError);
        Assert.Contains(execution.Lines, l => !l.IsError);
    }

    [Fact]
    public async Task Cancellation_is_reported_as_interrupted_never_as_rollback()
    {
        var runner = new HangingRunner();
        using var execution = new CommandExecution(runner, "deco.exe", [], Invocation(), null, "normal");

        execution.Start();
        await Task.Delay(50);
        execution.Cancel();
        await WaitForCompletionAsync(execution);

        Assert.Equal(ExecutionPhase.Canceled, execution.Phase);
        Assert.NotNull(execution.Failure);
        Assert.Contains("not a rollback", execution.Failure, StringComparison.Ordinal);
    }

    private sealed class FakeRunner(int lines, int exitCode, int errorEveryNth = 0) : IStreamingProcessRunner
    {
        public Task<ProcessResult> RunStreamingAsync(
            string exe,
            IReadOnlyList<string> args,
            string? workingDirectory,
            Action<ProcessStreamLine> onLine,
            CancellationToken cancellationToken = default)
        {
            for (int i = 0; i < lines; i++)
            {
                bool isError = errorEveryNth > 0 && i % errorEveryNth == 0;
                onLine(new ProcessStreamLine(DateTimeOffset.Now, isError, $"line {i}"));
            }

            return Task.FromResult(new ProcessResult(exitCode, string.Empty, string.Empty, TimeSpan.Zero));
        }
    }

    private sealed class HangingRunner : IStreamingProcessRunner
    {
        public async Task<ProcessResult> RunStreamingAsync(
            string exe,
            IReadOnlyList<string> args,
            string? workingDirectory,
            Action<ProcessStreamLine> onLine,
            CancellationToken cancellationToken = default)
        {
            onLine(new ProcessStreamLine(DateTimeOffset.Now, false, "working…"));
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero);
        }
    }
}
