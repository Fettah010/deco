using DevCli.Tui.Commands;

namespace DevCli.Tui;

/// <summary>
/// Everything the TUI needs from the executable. The command list is a live
/// snapshot of the System.CommandLine tree (built by the `ui` command handler),
/// so the browser can never drift from the real CLI.
/// </summary>
public sealed record TuiLaunchOptions(
    string? ProjectArgument,
    string Verbosity,
    string ToolName,
    string ToolTitle,
    string ToolVersion,
    IReadOnlyList<TuiCommandInfo> Commands,
    bool NoAnsi = false);
