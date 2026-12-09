using DevCli.Core;
using DevCli.Infrastructure;
using DevCli.Tui.Commands;
using DevCli.Tui.Configuration;
using DevCli.Tui.Execution;
using DevCli.Tui.History;
using DevCli.Tui.Ui.Dialogs;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui;

internal enum ShellSection
{
    Dashboard = 0,
    Projects = 1,
    Health = 2,
    Build = 3,
    Lab = 4,
    Store = 5,
    Release = 6,
    History = 7,
    Settings = 8,
}

/// <summary>
/// The interactive shell: header, navigation, swappable content, live status and
/// shortcuts. Owns project context, preferences, history and command execution;
/// screens are rebuilt on demand so refresh is always honest.
/// </summary>
internal sealed partial class TuiShell : IDisposable
{
    private static readonly (ShellSection Section, string Title)[] Sections =
    [
        (ShellSection.Dashboard, "Dashboard"),
        (ShellSection.Projects, "Projects"),
        (ShellSection.Health, "Health"),
        (ShellSection.Build, "Build"),
        (ShellSection.Lab, "VM & Sandbox"),
        (ShellSection.Store, "Store"),
        (ShellSection.Release, "Release"),
        (ShellSection.History, "History"),
        (ShellSection.Settings, "Settings"),
    ];

    private readonly IApplication _app;
    private readonly TuiLaunchOptions _options;
    private readonly TuiCommandCatalog _catalog;
    private readonly TuiPreferencesStore _prefsStore;
    private readonly TuiHistoryStore _history;
    private readonly IStreamingProcessRunner _runner = new StreamingProcessRunner();
    private readonly string _exe;
    private readonly IReadOnlyList<string> _launchPrefix;
    private readonly Window _window;
    private readonly Label _brand;
    private readonly Label _context;
    private readonly ListView _nav;
    private readonly FrameView _content;
    private readonly Label _status;
    private readonly StatusBar _statusBar;

    private TuiPreferences _prefs;
    private TuiTheme _theme;
    private ProjectContext? _project;
    private string _projectError = string.Empty;
    private ShellSection _section = ShellSection.Dashboard;
    private bool _compact;
    private bool _layoutApplied;

    public TuiShell(IApplication app, TuiLaunchOptions options)
    {
        _app = app;
        _options = options;
        _catalog = new TuiCommandCatalog(options.Commands);
        _prefsStore = new TuiPreferencesStore();
        _prefs = _prefsStore.Load();
        _history = new TuiHistoryStore();
        _theme = TuiTheme.Create(options.NoAnsi ? "plain" : _prefs.Theme);
        (_exe, List<string> prefix) = DevCli.Commands.SelfLaunch.LaunchPrefix();
        _launchPrefix = prefix;

        _window = new Window
        {
            Title = $" {options.ToolName} ui — {options.ToolName} {options.ToolVersion} ",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            BorderStyle = LineStyle.Rounded,
        };

        _brand = new Label
        {
            Text = $" {options.ToolTitle}  ·  {options.ToolName} {options.ToolVersion}",
            X = 0,
            Y = 0,
            Width = Dim.Percent(50),
            Height = 1,
        };
        _theme.ApplyHeader(_brand);
        _window.Add(_brand);

        _context = new Label
        {
            Text = string.Empty,
            X = Pos.Percent(50),
            Y = 0,
            Width = Dim.Percent(50),
            Height = 1,
            TextAlignment = Alignment.End,
        };
        _theme.ApplyHeader(_context);
        _window.Add(_context);

        _nav = new ListView
        {
            X = 0,
            Y = 1,
            Width = 22,
            Height = Dim.Fill(2),
        };
        _nav.SetSource(new System.Collections.ObjectModel.ObservableCollection<string>(
            Sections.Select(s => "  " + s.Title)));
        WireSlashPalette(_nav);
        _nav.ValueChanged += (_, _) =>
        {
            int index = _nav.Value ?? _nav.SelectedItem ?? 0;
            if (index >= 0 && index < Sections.Length && Sections[index].Section != _section)
            {
                ShowSection(Sections[index].Section);
            }
        };
        _window.Add(_nav);

        _content = new FrameView
        {
            Title = " Dashboard ",
            X = 23,
            Y = 1,
            Width = Dim.Fill(),
            Height = Dim.Fill(2),
            BorderStyle = LineStyle.Rounded,
        };
        _window.Add(_content);

        _status = new Label
        {
            Text = " Ready. Ctrl+K opens the command palette.",
            X = 0,
            Y = Pos.AnchorEnd(2),
            Width = Dim.Fill(),
            Height = 1,
        };
        _theme.ApplyTo(_status);
        _window.Add(_status);

        _statusBar = new StatusBar(
        [
            new Shortcut(Key.K.WithCtrl, "Commands", OpenPalette),
            new Shortcut(Key.P.WithCtrl, "Project", () => ShowSection(ShellSection.Projects)),
            new Shortcut(Key.R.WithCtrl, "Refresh", () => ShowSection(_section)),
            new Shortcut(Key.H.WithCtrl, "History", () => ShowSection(ShellSection.History)),
            new Shortcut(Key.F1, "Help", OpenHelp),
            new Shortcut(Key.Q.WithCtrl, "Quit", Quit),
        ])
        {
            X = 0,
            Y = Pos.AnchorEnd(0),
            Width = Dim.Fill(),
            Height = 1,
        };
        _theme.ApplyStatusBar(_statusBar);
        _window.Add(_statusBar);

        _window.KeyDown += OnWindowKeyDown;
        _app.ScreenChanged += (_, _) => UpdateCompactLayout();
        LoadProject(TuiPreferences.ResolveInitialProject(_options.ProjectArgument, _prefs), announce: false);
        _theme.ApplyTo(_window);
        _theme.ApplyHeader(_brand);
        _theme.ApplyHeader(_context);
        _theme.ApplyStatusBar(_statusBar);
        UpdateCompactLayout();
    }

    public void Run()
    {
        ShowSection(ShellSection.Dashboard);
        _theme.ApplyTo(_window);
        _nav.SetFocus();
        _app.Run(_window);

        SavePreferences(_prefs);
    }

    public void Dispose() => _window.Dispose();

    private void OnWindowKeyDown(object? sender, Key key)
    {
        if (key == Key.K.WithCtrl)
        {
            key.Handled = true;
            OpenPalette();
            return;
        }

        if (key == Key.P.WithCtrl)
        {
            key.Handled = true;
            ShowSection(ShellSection.Projects);
            return;
        }

        if (key == Key.R.WithCtrl || key == Key.F5)
        {
            key.Handled = true;
            ShowSection(_section);
            Message($"Refreshed {TitleOf(_section)}.");
            return;
        }

        if (key == Key.H.WithCtrl)
        {
            key.Handled = true;
            ShowSection(ShellSection.History);
            return;
        }

        if (key == Key.F1)
        {
            key.Handled = true;
            OpenHelp();
            return;
        }

        if (key == Key.Q.WithCtrl)
        {
            key.Handled = true;
            Quit();
            return;
        }

        // "/" opens the palette too, but never steals a keystroke from a text field.
        // (Lists disable type-ahead via WireSlashPalette so "/" can bubble here.)
        if (TryOpenPaletteFromSlash(key))
        {
            return;
        }

        if (key == Key.Q && !key.IsCtrl && _window.MostFocused is not TextField)
        {
            key.Handled = true;
            Quit();
            return;
        }

        // Compact terminals hide the nav pane; digits switch sections instead.
        if (_compact && key is { IsCtrl: false, IsAlt: false })
        {
            string text = key.AsGrapheme ?? string.Empty;
            if (text.Length == 1 && text[0] >= '1' && text[0] <= '9')
            {
                key.Handled = true;
                ShowSection(Sections[text[0] - '1'].Section);
            }
        }
    }

    /// <summary>"/" opens the palette from anywhere except a text field. Returns true when handled.</summary>
    private bool TryOpenPaletteFromSlash(Key key)
    {
        if (key.IsCtrl || key.IsAlt || _window.MostFocused is TextField ||
            !string.Equals(key.AsGrapheme, "/", StringComparison.Ordinal))
        {
            return false;
        }

        key.Handled = true;
        OpenPalette();
        return true;
    }

    /// <summary>
    /// Disable a list's type-ahead navigator: it swallows printable keys
    /// (including "/") before they can bubble to the shell window, where
    /// TryOpenPaletteFromSlash handles them. The palette's own search covers it.
    /// </summary>
    private void WireSlashPalette(ListView list) => list.KeystrokeNavigator = null;

    private void Quit() => _app.RequestStop(_window);

    private void LoadProject(string? path, bool announce = true)
    {
        _projectError = string.Empty;
        try
        {
            _project = ProjectDiscovery.Discover(path);
            _prefs = _prefs.WithRecentProject(_project.RepoRoot);
            SavePreferences(_prefs);
            if (announce)
            {
                Message($"Project: {_project.AppId} — {_project.RepoRoot}");
            }
        }
        catch (DecoException ex)
        {
            _project = null;
            _projectError = ex.Message;
            if (announce)
            {
                Message("Project not resolved: " + ex.Message);
            }
        }

        ApplyHeaderText();
        _window.Title = _project is null
            ? $" {_options.ToolName} ui — {_options.ToolName} {_options.ToolVersion} "
            : $" {_options.ToolName} ui — {_project.AppId} ";
    }

    /// <summary>Compact terminals get a short header so the two labels can never overlap.</summary>
    private void ApplyHeaderText()
    {
        int width = Math.Max(20, _app.Screen.Width);
        int contextX = _compact ? 45 : 50;

        _brand.Text = _compact
            ? $" {_options.ToolName} ui "
            : $" {_options.ToolTitle}  ·  {_options.ToolName} {_options.ToolVersion} ";
        _brand.Width = Dim.Percent(contextX);
        _context.X = Pos.Percent(contextX);
        _context.Width = Dim.Fill();

        string context = _project is null
            ? "no project"
            : _compact ? _project.AppId : $"{_project.AppId}  ·  {_project.RepoRoot}";
        int available = width - (width * contextX / 100) - 2;
        _context.Text = " " + Shorten(context, Math.Max(4, available));

        _brand.SetNeedsDraw();
        _context.SetNeedsDraw();
    }

    private static string Shorten(string text, int max) =>
        text.Length <= max ? text : "…" + text[^Math.Max(1, max - 1)..];

    /// <summary>Test hook: ends the session without needing a terminal keyboard.</summary>
    internal void RequestStop() => _app.RequestStop(_window);

    internal void ShowSection(ShellSection section, bool focusNav = false)
    {
        _section = section;
        int index = Array.FindIndex(Sections, s => s.Section == section);
        if (index >= 0)
        {
            _nav.Value = index;
            _nav.SelectedItem = index;
        }

        _content.Title = $" {TitleOf(section)} ";
        foreach (View child in _content.SubViews.ToArray())
        {
            _content.Remove(child);
        }

        View view = BuildSection(section);
        _content.Add(view);
        _theme.ApplyTo(_content);

        if (focusNav)
        {
            _nav.SetFocus();
        }

        _content.SetNeedsDraw();
    }

    private static string TitleOf(ShellSection section) =>
        Sections.First(s => s.Section == section).Title;

    private View BuildSection(ShellSection section) => section switch
    {
        ShellSection.Dashboard => BuildDashboard(),
        ShellSection.Projects => BuildProjects(),
        ShellSection.Health => BuildHealth(),
        ShellSection.Build => BuildCategory(TuiCommandCatalog.CategoryBuild),
        ShellSection.Lab => BuildCategory(TuiCommandCatalog.CategoryLab),
        ShellSection.Store => BuildCategory(TuiCommandCatalog.CategoryStore),
        ShellSection.Release => BuildCategory(TuiCommandCatalog.CategoryRelease),
        ShellSection.History => BuildHistory(),
        ShellSection.Settings => BuildSettings(),
        _ => BuildDashboard(),
    };

    private void OpenPalette()
    {
        string? commandLine = CommandComposerDialog.Show(_app, _theme, _catalog);
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            SetFocusBack();
            return;
        }

        RunCommand(commandLine);
    }

    private void OpenHelp()
    {
        TuiHelp.Show(_app, _theme, _options.ToolName, _options.ToolVersion);
        SetFocusBack();
    }

    private void SetFocusBack()
    {
        if (_window.MostFocused is null)
        {
            _nav.SetFocus();
        }

        _window.SetNeedsDraw();
    }

    private void Message(string text)
    {
        _status.Text = " " + text;
        _status.SetNeedsDraw();
    }

    private void SavePreferences(TuiPreferences prefs)
    {
        _prefs = prefs;
        _prefsStore.Save(prefs);
    }

    private void UpdateCompactLayout()
    {
        bool compact = _app.Screen.Width < 74;
        bool changed = !_layoutApplied || compact != _compact;
        _compact = compact;
        _layoutApplied = true;

        _nav.Visible = !compact;
        _content.X = compact ? 0 : 23;
        _content.Width = Dim.Fill();
        _window.SetNeedsLayout();
        ApplyHeaderText();

        if (changed)
        {
            // Screens choose their own layout for narrow terminals, so rebuild honestly.
            ShowSection(_section);
        }

        _window.SetNeedsDraw();
    }

    private void RunCommand(string commandLine)
    {
        if (!_catalog.TryResolve(commandLine, out CommandInvocation? invocation, out string error) || invocation is null)
        {
            Message("✗ " + error);
            TuiInfo.Show(_app, _theme, "Cannot run that", [error, string.Empty, "Open the palette with Ctrl+K to pick a real command."]);
            SetFocusBack();
            return;
        }

        if (invocation.InteractiveOnly && string.Equals(invocation.CommandPath, "ui", StringComparison.OrdinalIgnoreCase))
        {
            TuiInfo.Show(_app, _theme, "Already running", [
                "You are looking at the TUI right now.",
                string.Empty,
                "A nested `deco ui` cannot take over this terminal; close the TUI (Ctrl+Q)",
                "and run `deco ui` from PowerShell when you want a fresh session.",
            ]);
            SetFocusBack();
            return;
        }

        if (invocation.InteractiveOnly)
        {
            TuiInfo.Show(_app, _theme, "Needs a real terminal", [
                $"deco {invocation.CommandLine}",
                string.Empty,
                "This command reads secrets or blocks the terminal, so the TUI does not run it.",
                "Run it in your own PowerShell window; its output stays yours, and no secret is captured here.",
            ]);
            SetFocusBack();
            return;
        }

        if (invocation.Risk.RequiresConfirmation() && !invocation.HasDryRun)
        {
            var lines = new List<string>
            {
                $"deco {invocation.CommandLine}",
                $"project: {_project?.RepoRoot ?? "(none — discovery will run in the TUI's folder)"}",
                string.Empty,
                $"risk: {invocation.Risk.Badge()} — {invocation.Risk.Explain()}",
            };
            if (invocation.DryRunSupported)
            {
                lines.Add("tip: add --dry-run to preview without side effects.");
            }

            if (invocation.Risk == CommandRisk.RemoteMutating)
            {
                lines.Add("A submitted Store change is not published until Microsoft certifies it.");
            }

            lines.Add(string.Empty);
            lines.Add("Run it now?");
            if (!TuiConfirm.Ask(_app, _theme, "Confirm command", lines, "Run", dangerous: true))
            {
                Message("Cancelled before running anything.");
                SetFocusBack();
                return;
            }
        }

        RunWithRetry(invocation);
    }

    private void RunWithRetry(CommandInvocation invocation)
    {
        bool retry = true;
        while (retry)
        {
            retry = false;
            using var execution = new CommandExecution(
                _runner, _exe, _launchPrefix, invocation, _project?.RepoRoot, _options.Verbosity);

            ExecutionOutcome outcome = ExecutionWindow.Show(
                _app, _theme, _history, execution, _project?.RepoRoot ?? "no project");

            _history.Append(outcome.Entry);

            string summary = outcome.Entry.Outcome switch
            {
                "succeeded" => $"✓ {outcome.Entry.CommandPath} finished in {outcome.Entry.DurationText}.",
                "canceled" => $"⚠ {outcome.Entry.CommandPath} was interrupted — state may be partial.",
                _ => $"✗ {outcome.Entry.CommandPath} failed ({outcome.Entry.Summary}).",
            };
            Message(summary);
            retry = outcome.RetryRequested;
        }

        ShowSection(_section);
        _nav.SetFocus();
    }

    private void RunPrefilled(string commandLine)
    {
        string? edited = CommandComposerDialog.Show(_app, _theme, _catalog, commandLine);
        if (string.IsNullOrWhiteSpace(edited))
        {
            SetFocusBack();
            return;
        }

        RunCommand(edited);
    }
}
