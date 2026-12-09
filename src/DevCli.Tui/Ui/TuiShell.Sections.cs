using System.Collections.ObjectModel;
using DevCli.Tui.Commands;
using DevCli.Tui.Configuration;
using DevCli.Tui.History;
using DevCli.Tui.Ui.Dialogs;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui;

/// <summary>Content builders for each navigation section. Rebuilt on demand (no stale data).</summary>
internal sealed partial class TuiShell
{
    private View BuildDashboard()
    {
        var view = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        TuiHistoryEntry? last = _history.Load().LastOrDefault();
        bool compact = _compact;

        var projectFrame = new FrameView
        {
            Title = " Project ",
            X = 0,
            Y = 0,
            Width = compact ? Dim.Fill() : Dim.Percent(58),
            Height = compact ? 8 : 10,
            BorderStyle = LineStyle.Rounded,
        };

        int y = 0;
        if (_project is null)
        {
            projectFrame.Add(Text($"No project resolved.", 1, y++));
            projectFrame.Add(Text(compact ? "Ctrl+P picks one." : "Run `deco init` or pick a project (Ctrl+P).", 1, y++));
            if (!string.IsNullOrWhiteSpace(_projectError))
            {
                projectFrame.Add(Text(Shorten(_projectError, compact ? 48 : 90), 1, y++));
            }
        }
        else if (compact)
        {
            projectFrame.Add(Text($"app id   {_project.AppId}", 1, y++));
            projectFrame.Add(Text($"root     {Shorten(_project.RepoRoot, 44)}", 1, y++));
            projectFrame.Add(Text($"version  {_project.Version ?? "(unknown)"}   manifest {(_project.IsManifestFound ? "ok" : "missing")}", 1, y++));
            projectFrame.Add(Text($"locales  {Shorten(string.Join(", ", _project.Locales), 44)}", 1, y++));
            projectFrame.Add(Text(last is null
                ? "last run —   (Ctrl+K runs something)"
                : $"last     {Shorten($"{last.CommandPath} · {last.Outcome}", 40)}", 1, y++));
            projectFrame.Add(Text("Ctrl+P project · Ctrl+K commands · F1 help", 1, y));
        }
        else
        {
            projectFrame.Add(Text($"app id     {_project.AppId}", 1, y++));
            projectFrame.Add(Text($"root       {_project.RepoRoot}", 1, y++));
            projectFrame.Add(Text($"manifest   {(_project.IsManifestFound ? ".devcli.json found" : "missing (.devcli.json)")}", 1, y++));
            projectFrame.Add(Text($"csproj     {_project.CsprojPath ?? "(not found)"}", 1, y++));
            projectFrame.Add(Text($"version    {_project.Version ?? "(unknown)"}   informational {_project.InformationalVersion ?? "—"}", 1, y++));
            projectFrame.Add(Text($"store id   {_project.StoreAppId ?? "—"}", 1, y++));
            projectFrame.Add(Text($"locales    {string.Join(", ", _project.Locales)}", 1, y++));
            projectFrame.Add(Text($"capture vm {_project.VmName ?? "—"}   user {_project.VmUser ?? "—"}", 1, y++));
        }

        view.Add(projectFrame);

        if (!compact)
        {
            var statusFrame = new FrameView
            {
                Title = " Status ",
                X = Pos.Percent(58),
                Y = 0,
                Width = Dim.Fill(),
                Height = 10,
                BorderStyle = LineStyle.Rounded,
            };

            int sy = 0;
            statusFrame.Add(Text($"environment  {(_project?.IsManifestFound == true ? "local checks not run" : "unknown")}", 1, sy++));
            statusFrame.Add(Text($"health       run Health → doctor (read-only)", 1, sy++));
            if (last is null)
            {
                statusFrame.Add(Text("last run     —", 1, sy++));
            }
            else
            {
                statusFrame.Add(Text($"last run     {last.CommandPath} · {last.Outcome} · {last.DurationText}", 1, sy++));
                statusFrame.Add(Text($"             {last.StartedLocalText}", 1, sy++));
            }

            statusFrame.Add(Text($"prefs        {_prefsStore.FilePath}", 1, sy++));
            statusFrame.Add(Text("tip          Ctrl+K for the command palette", 1, sy));

            view.Add(statusFrame);
        }

        var actionsFrame = new FrameView
        {
            Title = " Quick actions · Enter runs, Ctrl+K composes ",
            X = 0,
            Y = compact ? 8 : 10,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            BorderStyle = LineStyle.Rounded,
        };

        string[] actions = _catalog.QuickActions.ToArray();
        var list = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        list.SetSource(new ObservableCollection<string>(actions.Select(FormatAction)));
        WireSlashPalette(list);
        list.Accepted += (_, _) => RunPrefilled(actions[Math.Max(0, list.Value ?? 0)]);
        list.KeyDown += (_, key) =>
        {
            if (key == Key.Enter)
            {
                key.Handled = true;
                RunPrefilled(actions[Math.Max(0, list.Value ?? 0)]);
            }
        };
        actionsFrame.Add(list);
        view.Add(actionsFrame);

        return view;
    }

    private string FormatAction(string path)
    {
        TuiCommandDescriptor d = _catalog.Describe(path);
        return $"  {path}   · {d.Risk.Badge()} — {d.Description}";
    }

    private View BuildProjects()
    {
        var view = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };

        var active = new FrameView
        {
            Title = " Active project ",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 5,
            BorderStyle = LineStyle.Rounded,
        };
        active.Add(Text(_project is null
            ? "none — type a folder or .csproj below, then press Use"
            : $"{_project.AppId}  ·  {_project.RepoRoot}", 1, 0));
        active.Add(Text(_project is null
            ? "commands that need a project will fail until one is selected"
            : $"manifest {(_project.IsManifestFound ? "present" : "missing")} · version {_project.Version ?? "?"} · locales {_project.Locales.Length}", 1, 1));
        view.Add(active);

        view.Add(Text("Switch project (folder or .csproj):", 1, 6));
        var pathField = new TextField
        {
            X = 1,
            Y = 7,
            Width = Dim.Fill(12),
            Height = 1,
            Text = _project?.RepoRoot ?? string.Empty,
        };
        view.Add(pathField);

        var use = new Button
        {
            Text = "_Use",
            X = Pos.AnchorEnd(10),
            Y = 7,
        };
        use.Accepted += (_, _) =>
        {
            string path = (pathField.Text ?? string.Empty).Trim();
            if (path.Length == 0)
            {
                Message("Type a folder or .csproj path first.");
                return;
            }

            LoadProject(path);
            ShowSection(ShellSection.Projects);
        };
        view.Add(use);

        var browse = new Button
        {
            Text = "_Browse…",
            X = Pos.AnchorEnd(19),
            Y = 7,
        };
        browse.Accepted += (_, _) => OpenProjectBrowser(pathField.Text ?? string.Empty);
        view.Add(browse);

        pathField.KeyDown += (_, key) =>
        {
            if (key == Key.Enter && !key.IsShift)
            {
                key.Handled = true;
                string path = (pathField.Text ?? string.Empty).Trim();
                LoadProject(path);
                ShowSection(ShellSection.Projects);
            }
        };

        var recentsFrame = new FrameView
        {
            Title = " Recent projects · Enter switches ",
            X = 0,
            Y = 9,
            Width = Dim.Fill(),
            Height = Dim.Fill(6),
            BorderStyle = LineStyle.Rounded,
        };
        string[] recents = _prefs.RecentProjects;
        var recentsList = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        recentsList.SetSource(new ObservableCollection<string>(
            recents.Length == 0 ? ["  (no recent projects yet)"] : recents.Select(r => "  " + r)));
        if (recents.Length > 0)
        {
            recentsList.Accepted += (_, _) =>
            {
                int index = recentsList.Value ?? 0;
                if (index >= 0 && index < recents.Length)
                {
                    LoadProject(recents[index]);
                    ShowSection(ShellSection.Projects);
                }
            };
            recentsList.KeyDown += (_, key) =>
            {
                if (key == Key.Enter)
                {
                    key.Handled = true;
                    int index = recentsList.Value ?? 0;
                    if (index >= 0 && index < recents.Length)
                    {
                        LoadProject(recents[index]);
                        ShowSection(ShellSection.Projects);
                    }
                }
            };
        }

        WireSlashPalette(recentsList);
        recentsFrame.Add(recentsList);
        view.Add(recentsFrame);

        var projectActions = new Button
        {
            Text = "Project actions…",
            X = 1,
            Y = Pos.AnchorEnd(5),
        };
        projectActions.Accepted += (_, _) => OpenCategoryPalette(TuiCommandCatalog.CategoryProject);
        view.Add(projectActions);

        view.Add(Text("TUI data: " + TuiPaths.Root, 1, Pos.AnchorEnd(3)));
        return view;
    }

    /// <summary>Folder picker for switching projects without typing a path (spec §6.3).</summary>
    private void OpenProjectBrowser(string currentText)
    {
        string initial = Directory.Exists(currentText.Trim())
            ? currentText.Trim()
            : _project?.RepoRoot ?? Directory.GetCurrentDirectory();

        var dialog = new FileDialog
        {
            Title = "Choose a project folder",
            OpenMode = OpenMode.Directory,
            Path = initial,
        };
        string? picked = null;
        dialog.Accepted += (_, _) => picked = dialog.Path;

        _theme.ApplyDialog(dialog);
        _app.Run(dialog);

        if (!string.IsNullOrWhiteSpace(picked))
        {
            LoadProject(picked);
            ShowSection(ShellSection.Projects);
        }
        else
        {
            SetFocusBack();
        }
    }

    private void OpenCategoryPalette(string category)
    {
        string? pick = CommandComposerDialog.Show(_app, _theme, _catalog, FirstCategoryExample(category));
        if (string.IsNullOrWhiteSpace(pick))
        {
            SetFocusBack();
            return;
        }

        RunCommand(pick);
    }

    private string FirstCategoryExample(string category)
    {
        IReadOnlyList<TuiCommandDescriptor> items = _catalog.ForCategory(category);
        return items.Count == 0 ? string.Empty : items[0].Example ?? items[0].Path;
    }

    private View BuildHealth()
    {
        string[] actions =
        [
            "doctor --workflow basic",
            "doctor --workflow build",
            "doctor --workflow store-api",
            "doctor --workflow store-portal --full",
            "doctor --workflow hyperv",
            "doctor --workflow sandbox",
            "doctor --workflow all",
            "info",
            "onboard",
        ];

        string[] notes =
        [
            "Fast local checks (manifest, csproj, .NET SDK, git).",
            "Build toolchain readiness for MSIX/Velopack.",
            "Partner Center API credentials and app id (no browser).",
            "Includes the live portal sign-in probe (starts a headless browser).",
            "Hyper-V availability and capture VM state.",
            "Windows Sandbox feature and guest dependencies.",
            "Every workflow — the longest read-only sweep.",
            "Resolved project context, versions and paths.",
            "Read-only app-to-Store onboarding path and owner steps.",
        ];

        return BuildActionList("Doctor workflows · Enter reviews the command first", actions, notes,
            "Everything here is read-only. --full starts a headless browser; nothing is written.");
    }

    private View BuildCategory(string category)
    {
        IReadOnlyList<TuiCommandDescriptor> items = _catalog.ForCategory(category);
        string[] actions = items.Select(d => d.Example ?? d.Path).ToArray();
        string[] notes = items.Select(d =>
            $"{d.Risk.Badge()} · {(d.SupportsDryRun ? "supports --dry-run" : "no dry-run")}{(d.LongRunning ? " · long-running" : string.Empty)} · {d.Description}")
            .ToArray();

        // Release Center: lead with the real stage list (stages 0-7) instead of
        // inventing a status view; the streamed output is the source of truth.
        if (string.Equals(category, TuiCommandCatalog.CategoryRelease, StringComparison.Ordinal) &&
            _catalog.Exists("release store"))
        {
            actions = ["release store --list-stages", .. actions];
            notes = ["read-only · prints the pipeline stages (0 Preflight → 7 Review index)", .. notes];
        }

        string footer = category switch
        {
            TuiCommandCatalog.CategoryStore =>
                "Read live pricing before changing it. Portal edits stay invisible to the API until Submit. A submission is not publication.",
            TuiCommandCatalog.CategoryRelease =>
                "A staged or submitted release is not published until the authoritative status says so.",
            TuiCommandCatalog.CategoryLab =>
                "VM and Sandbox actions change system state. Detached runs are not complete until their status command says so.",
            _ => "Every action maps to a real deco command. Enter opens the composer so you can review or add flags.",
        };

        return BuildActionList($"deco {category} · Enter reviews the command first", actions, notes, footer);
    }

    private View BuildActionList(string title, string[] actions, string[] notes, string footer)
    {
        var view = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };

        if (actions.Length == 0)
        {
            view.Add(Text("No commands in this category for the current CLI build.", 1, 0));
            return view;
        }

        var listFrame = new FrameView
        {
            Title = " " + title + " ",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(9),
            BorderStyle = LineStyle.Rounded,
        };

        var list = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        list.SetSource(new ObservableCollection<string>(actions.Select(a => "  " + a)));
        WireSlashPalette(list);

        var detail = new FrameView
        {
            Title = " Detail ",
            X = 0,
            Y = Pos.AnchorEnd(8),
            Width = Dim.Fill(),
            Height = 7,
            BorderStyle = LineStyle.Rounded,
        };
        var detailLabel = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(2),
            Height = Dim.Fill(),
        };
        detail.Add(detailLabel);

        void UpdateDetail()
        {
            int index = Math.Clamp(list.Value ?? 0, 0, actions.Length - 1);
            detailLabel.Text = actions[index] + Environment.NewLine + notes[index];
            detailLabel.SetNeedsDraw();
        }

        list.ValueChanged += (_, _) => UpdateDetail();
        list.KeyDown += (_, key) =>
        {
            if (key == Key.Enter)
            {
                key.Handled = true;
                RunPrefilled(actions[Math.Clamp(list.Value ?? 0, 0, actions.Length - 1)]);
            }
        };

        listFrame.Add(list);
        view.Add(listFrame);
        view.Add(detail);
        view.Add(Text(footer, 1, Pos.AnchorEnd(1)));
        UpdateDetail();
        return view;
    }

    private View BuildHistory()
    {
        var view = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };

        string outcomeFilter = TuiHistoryOutcomes.All[0];
        List<TuiHistoryEntry> shown = [];

        view.Add(Text("Filter by command, project, date (2026-12) or outcome:", 1, 0));
        var filterField = new TextField
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(20),
            Height = 1,
        };
        view.Add(filterField);

        var outcomeButton = new Button
        {
            Text = $"Outcome: {outcomeFilter}",
            X = Pos.AnchorEnd(18),
            Y = 1,
        };
        view.Add(outcomeButton);

        var listFrame = new FrameView
        {
            Title = " Runs · newest first · Enter reviews and re-runs ",
            X = 0,
            Y = 3,
            Width = Dim.Fill(),
            Height = Dim.Fill(12),
            BorderStyle = LineStyle.Rounded,
        };

        var rows = new ObservableCollection<string>();
        var list = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        list.SetSource(rows);
        WireSlashPalette(list);

        var detail = new FrameView
        {
            Title = " Detail ",
            X = 0,
            Y = Pos.AnchorEnd(8),
            Width = Dim.Fill(),
            Height = 7,
            BorderStyle = LineStyle.Rounded,
        };
        var detailLabel = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(2),
            Height = Dim.Fill(),
        };
        detail.Add(detailLabel);

        void UpdateDetail()
        {
            int index = list.Value ?? 0;
            if (shown.Count == 0 || index < 0 || index >= shown.Count)
            {
                detailLabel.Text = "Nothing selected.";
            }
            else
            {
                TuiHistoryEntry entry = shown[index];
                detailLabel.Text = string.Join(Environment.NewLine,
                    $"{entry.StartedLocalText}  {entry.Outcome}  exit {entry.ExitCode?.ToString() ?? "—"}  {entry.DurationText}",
                    $"project   {entry.ProjectRoot}",
                    $"risk      {entry.Risk}",
                    $"log       {entry.LogPath ?? "(not saved)"}");
            }

            detailLabel.SetNeedsDraw();
        }

        list.ValueChanged += (_, _) => UpdateDetail();

        list.KeyDown += (_, key) =>
        {
            if (key == Key.Enter && shown.Count > 0)
            {
                key.Handled = true;
                int index = Math.Clamp(list.Value ?? 0, 0, shown.Count - 1);
                RunPrefilled(shown[index].CommandLine);
            }
        };

        void RefreshRows()
        {
            shown = TuiHistoryFilter.Filter(
                _history.Load(), filterField.Text, outcomeFilter).ToList();
            rows.Clear();
            if (shown.Count == 0)
            {
                rows.Add(_history.Load().Count == 0
                    ? "  (no runs recorded yet — press Ctrl+K to run something)"
                    : "  (no runs match the filter)");
            }
            else
            {
                foreach (TuiHistoryEntry entry in shown)
                {
                    rows.Add(FormatHistoryRow(entry));
                }
            }

            list.Value = 0;
            list.SelectedItem = 0;
            UpdateDetail();
            list.SetNeedsDraw();
        }

        filterField.ValueChanged += (_, _) => RefreshRows();
        filterField.KeyDown += (_, key) =>
        {
            if (key == Key.Enter && !key.IsShift)
            {
                key.Handled = true;
                list.SetFocus();
            }
        };

        outcomeButton.Accepted += (_, _) =>
        {
            int next = (Array.IndexOf(TuiHistoryOutcomes.All, outcomeFilter) + 1) % TuiHistoryOutcomes.All.Length;
            outcomeFilter = TuiHistoryOutcomes.All[next];
            outcomeButton.Text = $"Outcome: {outcomeFilter}";
            RefreshRows();
        };

        listFrame.Add(list);
        view.Add(listFrame);
        view.Add(detail);

        var clear = new Button
        {
            Text = "Clear history",
            X = 1,
            Y = Pos.AnchorEnd(1),
        };
        clear.Accepted += (_, _) =>
        {
            if (TuiConfirm.Ask(_app, _theme, "Clear execution history?",
                [$"{_history.Load().Count} recorded run(s) will be deleted.", "Log files on disk are kept.", string.Empty, "Clear history?"],
                "Clear", dangerous: false))
            {
                _history.Clear();
                ShowSection(ShellSection.History);
                Message("History cleared.");
            }
            else
            {
                SetFocusBack();
            }
        };
        view.Add(clear);

        view.Add(Text($"File: {_history.FilePath} (bounded, redacted)", 30, Pos.AnchorEnd(1)));
        RefreshRows();
        return view;
    }

    private static string FormatHistoryRow(TuiHistoryEntry entry)
    {
        string mark = entry.Outcome switch
        {
            "succeeded" => "ok",
            "canceled" => "--",
            _ => "!!",
        };
        return $"  {entry.StartedLocalText}  [{mark}]  {entry.DurationText,8}  {entry.CommandLine}";
    }

    private View BuildSettings()
    {
        var view = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };

        var themeFrame = new FrameView
        {
            Title = " Theme · Enter applies ",
            X = 0,
            Y = 0,
            Width = Dim.Percent(45),
            Height = 8,
            BorderStyle = LineStyle.Rounded,
        };
        string[] themes = ["dark", "light", "plain"];
        var list = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        list.SetSource(new ObservableCollection<string>(themes.Select(t => "  " + t + (t == _theme.Name ? "  (current)" : string.Empty))));
        WireSlashPalette(list);
        list.SelectedItem = Math.Max(0, Array.IndexOf(themes, _theme.Name));
        list.KeyDown += (_, key) =>
        {
            if (key == Key.Enter)
            {
                key.Handled = true;
                string name = themes[Math.Clamp(list.Value ?? 0, 0, themes.Length - 1)];
                SavePreferences(_prefs.WithTheme(name));
                _theme = TuiTheme.Create(name);
                _theme.ApplyTo(_window);
                _theme.ApplyHeader(_brand);
                _theme.ApplyHeader(_context);
                _theme.ApplyStatusBar(_statusBar);
                ShowSection(ShellSection.Settings);
                Message($"Theme set to {name}.");
            }
        };
        themeFrame.Add(list);
        view.Add(themeFrame);

        var dataFrame = new FrameView
        {
            Title = " Local data (no secrets) ",
            X = Pos.Percent(45),
            Y = 0,
            Width = Dim.Fill(),
            Height = 8,
            BorderStyle = LineStyle.Rounded,
        };
        dataFrame.Add(Text($"preferences  {_prefsStore.FilePath}", 1, 0));
        dataFrame.Add(Text($"history      {_history.FilePath}", 1, 1));
        dataFrame.Add(Text($"logs         {TuiPaths.LogsDirectory}", 1, 2));
        dataFrame.Add(Text($"recent       {_prefs.RecentProjects.Length} project(s)", 1, 3));
        dataFrame.Add(Text("Secrets are never stored; history and logs are redacted.", 1, 4));
        dataFrame.Add(Text($"default folder {_prefs.DefaultProjectFolder ?? "(cwd discovery)"}", 1, 5));
        view.Add(dataFrame);

        view.Add(Text("Default project folder (empty = discover from current folder):", 1, 9));
        var defaultField = new TextField
        {
            X = 1,
            Y = 10,
            Width = Dim.Fill(22),
            Height = 1,
            Text = _prefs.DefaultProjectFolder ?? string.Empty,
        };
        view.Add(defaultField);

        var setDefault = new Button
        {
            Text = "_Set default",
            X = Pos.AnchorEnd(15),
            Y = 10,
        };
        void ApplyDefault()
        {
            string value = (defaultField.Text ?? string.Empty).Trim();
            SavePreferences(_prefs.WithDefaultProjectFolder(value.Length == 0 ? null : value));
            ShowSection(ShellSection.Settings);
            Message(value.Length == 0
                ? "Default folder cleared; walk-up discovery is back."
                : $"Default project folder: {_prefs.DefaultProjectFolder}");
        }

        setDefault.Accepted += (_, _) => ApplyDefault();
        view.Add(setDefault);
        defaultField.KeyDown += (_, key) =>
        {
            if (key == Key.Enter && !key.IsShift)
            {
                key.Handled = true;
                ApplyDefault();
            }
        };

        var clearRecents = new Button
        {
            Text = "Forget recent projects",
            X = 1,
            Y = 12,
        };
        clearRecents.Accepted += (_, _) =>
        {
            SavePreferences(_prefs.WithoutRecentProjects() with { LastProject = null });
            ShowSection(ShellSection.Settings);
            Message("Recent projects cleared.");
        };
        view.Add(clearRecents);

        var help = new Button
        {
            Text = "Keyboard help (F1)",
            X = 1,
            Y = 14,
        };
        help.Accepted += (_, _) => OpenHelp();
        view.Add(help);

        view.Add(Text("Ctrl+K or / palette · Ctrl+P project · Ctrl+R refresh · Ctrl+H history · F1 help · Ctrl+Q quit", 1, 16));
        view.Add(Text($"deco {_options.ToolVersion} · Terminal.Gui 2.5.0 · TUI is a presentation layer over the same CLI", 1, 17));
        return view;
    }

    private static Label Text(string text, int x, int y) => new()
    {
        Text = text,
        X = x,
        Y = y,
        Width = Dim.Fill(),
        Height = 1,
    };

    private static Label Text(string text, int x, Pos y) => new()
    {
        Text = text,
        X = x,
        Y = y,
        Width = Dim.Fill(),
        Height = 1,
    };
}
