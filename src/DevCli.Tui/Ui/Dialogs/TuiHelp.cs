using System.Collections.ObjectModel;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui.Dialogs;

/// <summary>Keyboard reference. Opened with F1 from anywhere in the shell.</summary>
internal static class TuiHelp
{
    private static readonly string[] Rows =
    [
        "Ctrl+K   Command palette (search + run)",
        "/        Command palette (when not typing)",
        "Ctrl+P   Project picker",
        "Ctrl+R   Refresh current screen",
        "Ctrl+H   Execution history",
        "F1       This help",
        "Tab      Move focus, Shift+Tab backwards",
        "Enter    Select the focused action",
        "Esc      Close a dialog / cancel",
        "Q        Quit (when not typing)",
        "Ctrl+Q   Quit from anywhere",
        string.Empty,
        "In the composer:",
        "  Enter  run when the line is a valid command",
        "  Down   jump to suggestions",
        "  Enter  on a suggestion, insert it",
        "  Typing --  shows that command's options",
        string.Empty,
        "Safety: mutating commands ask for confirmation, and",
        "cancelling a run is reported as interrupted, never as rolled back.",
    ];

    public static void Show(IApplication app, TuiTheme theme, string toolName, string toolVersion)
    {
        ArgumentNullException.ThrowIfNull(app);

        var window = new Window
        {
            Title = $"Help — {toolName} {toolVersion}",
            X = Pos.Percent(15),
            Y = Pos.Center(),
            Width = Dim.Percent(70),
            Height = Math.Min(Rows.Length + 5, Math.Max(10, app.Screen.Height - 4)),
            BorderStyle = LineStyle.Rounded,
        };

        var list = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(2),
            CanFocus = true,
        };
        list.SetSource(new ObservableCollection<string>(Rows));
        window.Add(list);

        var close = new Button
        {
            Text = "_Close",
            X = Pos.Center(),
            Y = Pos.AnchorEnd(1),
            IsDefault = true,
        };
        close.Accepted += (_, _) => app.RequestStop(window);
        window.Add(close);

        window.KeyDown += (_, key) =>
        {
            if (key == Key.Esc)
            {
                key.Handled = true;
                app.RequestStop(window);
            }
        };

        theme.ApplyDialog(window);
        app.Run(window);
    }
}
