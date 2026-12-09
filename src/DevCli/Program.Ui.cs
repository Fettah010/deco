// Command handler: `deco ui`. The shell and screens live in DevCli.Tui; this file
// only adapts the live System.CommandLine tree and the process posture.
using System.CommandLine;
using DevCli.Core;
using DevCli.Tui;
using DevCli.Tui.Commands;

static partial class Program
{
    private static int RunUi(Command root, string? project, string verbosity, bool noAnsi)
    {
        if (!DecoTuiApplication.IsInteractiveTerminal())
        {
            Console.Error.WriteLine(
                "Error: `deco ui` needs an interactive terminal. Standard input or output is redirected, " +
                "so the full-screen UI cannot start. Use the regular commands for scripts and CI.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        // Live snapshot of the command tree: the palette can never drift from the CLI.
        var commands = DevCli.Commands.CompletionsService.BuildEntries(root)
            .Select(e => new TuiCommandInfo(
                e.Path,
                string.IsNullOrWhiteSpace(e.Description) ? "No description." : e.Description,
                e.Options))
            .ToList();

        var options = new TuiLaunchOptions(
            project,
            string.IsNullOrWhiteSpace(verbosity) ? "normal" : verbosity,
            CliConstants.ToolName,
            CliConstants.ToolTitle,
            CliConstants.Version,
            commands,
            NoAnsi: noAnsi);

        try
        {
            return DecoTuiApplication.Run(options);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: the TUI stopped unexpectedly: {ex.Message}");
            return ExitCodes.Error;
        }
    }
}
