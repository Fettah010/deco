using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui.Dialogs;

/// <summary>Read-only message window. Used for explanations, never for confirmations.</summary>
internal static class TuiInfo
{
    public static void Show(IApplication app, TuiTheme theme, string title, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(lines);

        var window = new Window
        {
            Title = title,
            X = Pos.Percent(12),
            Y = Pos.Center(),
            Width = Dim.Percent(76),
            Height = Math.Min(Math.Max(8, lines.Count + 6), Math.Max(8, app.Screen.Height - 2)),
            BorderStyle = LineStyle.Rounded,
        };

        int y = 1;
        foreach (string line in lines)
        {
            window.Add(new Label
            {
                Text = line,
                X = 1,
                Y = y++,
                Width = Dim.Fill(2),
                Height = 1,
            });
        }

        var close = new Button
        {
            Text = "_Close",
            X = Pos.Center(),
            Y = Pos.AnchorEnd(2),
            IsDefault = true,
        };
        close.Accepted += (_, _) => app.RequestStop(window);
        window.Add(close);

        window.KeyDown += (_, key) =>
        {
            if (key == Key.Esc || key == Key.Enter)
            {
                key.Handled = true;
                app.RequestStop(window);
            }
        };

        theme.ApplyDialog(window);
        app.Run(window);
    }
}
