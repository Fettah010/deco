using System.Collections.ObjectModel;
using DevCli.Tui.Commands;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui.Dialogs;

/// <summary>
/// The interactive command surface: a free-text command line with live
/// suggestions (commands, then that command's options), an inline risk badge,
/// and a hard validation gate against the real command tree.
/// </summary>
internal sealed class CommandComposerDialog
{
    private readonly IApplication _app;
    private readonly TuiTheme _theme;
    private readonly TuiCommandCatalog _catalog;
    private readonly List<TuiSuggestion> _suggestions = [];
    private readonly ObservableCollection<string> _rows = [];
    private readonly TextField _input;
    private readonly ListView _list;
    private readonly Label _preview;
    private readonly Label _risk;
    private readonly Label _status;
    private string? _result;

    private CommandComposerDialog(IApplication app, TuiTheme theme, TuiCommandCatalog catalog, string initialText)
    {
        _app = app;
        _theme = theme;
        _catalog = catalog;

        Window = new Window
        {
            Title = "Run a command",
            X = Pos.Percent(6),
            Y = Pos.Percent(8),
            Width = Dim.Percent(88),
            Height = Dim.Percent(78),
            BorderStyle = LineStyle.Rounded,
        };

        Window.Add(new Label
        {
            Text = "Type a command · ↑↓ suggestions · Tab completes · Enter runs · Esc closes",
            X = 1,
            Y = 0,
            Width = Dim.Fill(2),
            Height = 1,
        });

        _input = new TextField
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(2),
            Height = 1,
            Text = initialText,
        };
        Window.Add(_input);

        var suggestionsFrame = new FrameView
        {
            Title = " Suggestions ",
            X = 0,
            Y = 3,
            Width = Dim.Fill(),
            Height = Dim.Fill(9),
            BorderStyle = LineStyle.Rounded,
        };
        _list = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        _list.SetSource(_rows);
        _list.RowRender += (_, e) => e.RowAttribute = _theme.Accent;
        suggestionsFrame.Add(_list);
        Window.Add(suggestionsFrame);

        _preview = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(7),
            Width = Dim.Fill(2),
            Height = 1,
            Text = string.Empty,
        };
        Window.Add(_preview);

        _risk = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(6),
            Width = Dim.Fill(2),
            Height = 1,
            Text = string.Empty,
        };
        Window.Add(_risk);

        _status = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(5),
            Width = Dim.Fill(2),
            Height = 1,
            Text = "Ctrl+K from the shell opens this composer anywhere.",
        };
        _status.SetScheme(new Scheme
        {
            Normal = theme.Muted,
            Focus = theme.Muted,
            HotNormal = theme.Muted,
            HotFocus = theme.Muted,
            Active = theme.Muted,
            HotActive = theme.Muted,
            Editable = theme.Muted,
            ReadOnly = theme.Muted,
            Disabled = theme.Muted,
        });
        Window.Add(_status);

        var run = new Button
        {
            Text = "_Run",
            X = Pos.Center() - 14,
            Y = Pos.AnchorEnd(2),
            IsDefault = true,
        };
        run.Accepted += (_, _) => Run();
        Window.Add(run);

        var close = new Button
        {
            Text = "_Close",
            X = Pos.Center() + 4,
            Y = Pos.AnchorEnd(2),
        };
        close.Accepted += (_, _) => _app.RequestStop(Window);
        Window.Add(close);

        _input.ValueChanged += (_, _) => RefreshSuggestions();
        _input.KeyDown += (_, key) =>
        {
            if (key == Key.CursorDown && _suggestions.Count > 0)
            {
                key.Handled = true;
                _list.SetFocus();
            }
            else if (key == Key.Tab && !key.IsShift && _suggestions.Count > 0)
            {
                key.Handled = true;
                Accept(_suggestions[0]);
            }
            else if (key == Key.Enter && !key.IsShift)
            {
                key.Handled = true;
                Run();
            }
        };

        _list.ValueChanged += (_, _) => UpdatePreview();
        _list.KeyDown += (_, key) =>
        {
            if (key == Key.Enter || key == Key.Space)
            {
                key.Handled = true;
                int index = _list.Value ?? _list.SelectedItem ?? 0;
                if (index >= 0 && index < _suggestions.Count)
                {
                    Accept(_suggestions[index]);
                }
            }
            else if (key == Key.Esc)
            {
                key.Handled = true;
                _input.SetFocus();
            }
        };

        Window.KeyDown += (_, key) =>
        {
            if (key == Key.Esc)
            {
                key.Handled = true;
                _app.RequestStop(Window);
            }
        };

        _theme.ApplyDialog(Window);
        ThemeInput(_input);
        RefreshSuggestions();
    }

    public Window Window { get; }

    /// <summary>Opens the composer and returns the validated command line, or null when cancelled.</summary>
    public static string? Show(IApplication app, TuiTheme theme, TuiCommandCatalog catalog, string? initialText = null)
    {
        var dialog = new CommandComposerDialog(app, theme, catalog, initialText ?? string.Empty);
        dialog._input.SetFocus();
        app.Run(dialog.Window);
        return dialog._result;
    }

    private void ThemeInput(View view)
    {
        view.SetScheme(new Scheme
        {
            Normal = _theme.Base.Normal,
            Focus = _theme.Accent,
            HotNormal = _theme.Base.Normal,
            HotFocus = _theme.Accent,
            Active = _theme.Accent,
            HotActive = _theme.Accent,
            Editable = _theme.Base.Normal,
            ReadOnly = _theme.Base.Normal,
            Highlight = _theme.Accent,
            Disabled = _theme.Muted,
        });
    }

    private void RefreshSuggestions()
    {
        string text = _input.Text ?? string.Empty;
        IReadOnlyList<TuiSuggestion> matches = _catalog.Suggest(text);
        _suggestions.Clear();
        _suggestions.AddRange(matches);

        _rows.Clear();
        foreach (TuiSuggestion suggestion in _suggestions)
        {
            _rows.Add(Format(suggestion));
        }

        if (_rows.Count > 0)
        {
            _list.Value = 0;
            _list.SelectedItem = 0;
        }

        UpdatePreview();
    }

    private static string Format(TuiSuggestion suggestion)
    {
        string detail = suggestion.Detail.Length > 90 ? suggestion.Detail[..87] + "..." : suggestion.Detail;
        return suggestion.IsOption
            ? $"  {suggestion.Title}   · option"
            : $"  {suggestion.Title}   · {suggestion.Badge} — {detail}";
    }

    private void UpdatePreview()
    {
        string text = (_input.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            _preview.Text = "→ (nothing typed yet)";
            _risk.Text = "Pick a suggestion or type a command path, e.g. doctor --workflow basic";
            return;
        }

        if (!_catalog.TryResolve(text, out CommandInvocation? invocation, out string error) || invocation is null)
        {
            _preview.Text = "→ " + text;
            _risk.Text = "✗ " + error;
            _risk.SetScheme(new Scheme
            {
                Normal = _theme.Error,
                Focus = _theme.Error,
                HotNormal = _theme.Error,
                HotFocus = _theme.Error,
                Active = _theme.Error,
                HotActive = _theme.Error,
            });
            return;
        }

        _preview.Text = "→ deco " + invocation.CommandLine;
        string dryRun = invocation.DryRunSupported
            ? invocation.HasDryRun ? " · dry-run on" : " · supports --dry-run"
            : string.Empty;
        string blocked = invocation.InteractiveOnly ? " · needs a real terminal" : string.Empty;
        _risk.Text = $"risk: {invocation.Risk.Badge()} — {invocation.Risk.Explain()}{dryRun}{blocked}";
        _risk.SetScheme(new Scheme
        {
            Normal = invocation.Risk.RequiresConfirmation() ? _theme.Warning : _theme.Success,
            Focus = invocation.Risk.RequiresConfirmation() ? _theme.Warning : _theme.Success,
            HotNormal = invocation.Risk.RequiresConfirmation() ? _theme.Warning : _theme.Success,
            HotFocus = invocation.Risk.RequiresConfirmation() ? _theme.Warning : _theme.Success,
            Active = invocation.Risk.RequiresConfirmation() ? _theme.Warning : _theme.Success,
            HotActive = invocation.Risk.RequiresConfirmation() ? _theme.Warning : _theme.Success,
        });
    }

    private void Accept(TuiSuggestion suggestion)
    {
        if (string.IsNullOrWhiteSpace(suggestion.InsertText))
        {
            return;
        }

        string text = _input.Text ?? string.Empty;
        if (suggestion.IsOption)
        {
            CommandLineTokenizer.TryTokenize(text, out IReadOnlyList<string> tokens, out _);
            if (tokens.Count > 0)
            {
                string rebuilt = string.Join(' ', tokens.Take(tokens.Count - 1).Append(suggestion.InsertText)
                    .Select(CommandLineTokenizer.FormatToken));
                _input.Text = rebuilt + " ";
            }
            else
            {
                _input.Text = suggestion.InsertText + " ";
            }
        }
        else
        {
            _input.Text = suggestion.InsertText + " ";
        }

        _input.MoveEnd();
        _input.SetFocus();
        RefreshSuggestions();
    }

    private void Run()
    {
        string text = (_input.Text ?? string.Empty).Trim();
        if (!_catalog.TryResolve(text, out _, out string error))
        {
            if (_suggestions.Count > 0 && !_suggestions[0].IsOption)
            {
                Accept(_suggestions[0]);
                _status.Text = "Completed from suggestions — press Enter again to run.";
                return;
            }

            _status.Text = "✗ " + error;
            return;
        }

        _result = text;
        _app.RequestStop(Window);
    }
}
