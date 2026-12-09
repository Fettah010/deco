namespace DevCli.Tui.Commands;

/// <summary>One leaf command from the live System.CommandLine tree.</summary>
public sealed record TuiCommandInfo(
    string Path,
    string Description,
    IReadOnlyList<string> Options);
