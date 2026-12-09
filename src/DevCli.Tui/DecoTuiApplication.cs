using DevCli.Core;
using DevCli.Tui.Ui;
using Terminal.Gui.App;

namespace DevCli.Tui;

/// <summary>
/// Entry point for `deco ui`. Owns the Terminal.Gui application lifetime so the
/// terminal is always restored, even when a screen or child command throws.
/// </summary>
public static class DecoTuiApplication
{
    /// <summary>True when a full-screen UI can own stdin/stdout without hijacking a pipe or CI job.</summary>
    public static bool IsInteractiveTerminal() =>
        !Console.IsInputRedirected && !Console.IsOutputRedirected;

    public static int Run(TuiLaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        using IApplication app = Application.Create();
        app.Init();

        using var shell = new TuiShell(app, options);
        shell.Run();
        return ExitCodes.Success;
    }
}
