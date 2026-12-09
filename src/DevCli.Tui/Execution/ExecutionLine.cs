namespace DevCli.Tui.Execution;

/// <summary>One line of live child output, tagged for the log viewer.</summary>
public sealed record ExecutionLine(DateTimeOffset Timestamp, bool IsError, string Text);

public enum ExecutionPhase
{
    Idle,
    Running,
    Succeeded,
    Failed,
    Canceled,
}
