using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui.Dialogs;

/// <summary>Small yes/no prompt. Never used for reversible-only actions without stating the risk.</summary>
internal static class TuiConfirm
{
    public static bool Ask(
        IApplication app,
        TuiTheme theme,
        string title,
        IReadOnlyList<string> lines,
        string confirmLabel,
        bool dangerous)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(lines);

        bool answer = false;
        var window = new Window
        {
            Title = title,
            X = Pos.Percent(15),
            Y = Pos.Center(),
            Width = Dim.Percent(70),
            Height = Math.Min(Math.Max(9, lines.Count + 7), Math.Max(9, app.Screen.Height - 2)),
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

        var confirm = new Button
        {
            Text = confirmLabel,
            X = Pos.Center() - 16,
            Y = Pos.AnchorEnd(2),
            IsDefault = true,
        };
        confirm.Accepted += (_, _) =>
        {
            answer = true;
            app.RequestStop(window);
        };

        var cancel = new Button
        {
            Text = "_Cancel",
            X = Pos.Center() + 4,
            Y = Pos.AnchorEnd(2),
        };
        cancel.Accepted += (_, _) => app.RequestStop(window);

        window.Add(confirm);
        window.Add(cancel);

        window.KeyDown += (_, key) =>
        {
            if (key == Key.Esc || key == Key.N)
            {
                answer = false;
                key.Handled = true;
                app.RequestStop(window);
            }
            else if (key == Key.Y)
            {
                answer = true;
                key.Handled = true;
                app.RequestStop(window);
            }
        };

        theme.ApplyDialog(window);
        if (dangerous)
        {
            confirm.SetScheme(new Scheme
            {
                Normal = theme.Error,
                Focus = theme.Error,
                HotNormal = theme.Error,
                HotFocus = theme.Error,
                Active = theme.Error,
                HotActive = theme.Error,
            });
        }

        window.SetFocus();
        confirm.SetFocus();
        app.Run(window);
        return answer;
    }
}
