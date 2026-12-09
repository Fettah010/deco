using System.Collections.ObjectModel;
using System.Globalization;
using DevCli.Tui.Commands;
using DevCli.Tui.Diagnostics;
using DevCli.Tui.Execution;
using DevCli.Tui.History;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevCli.Tui.Ui.Dialogs;

/// <summary>Outcome handed back to the shell after an execution window closes.</summary>
internal sealed record ExecutionOutcome(bool RetryRequested, TuiHistoryEntry Entry);

/// <summary>
/// Modal live-output window for one child `deco` run. Output is pumped on the UI
/// thread from a queue, so the shell never freezes and no view is touched from a
/// worker thread. Cancellation is reported as interrupted, never as rollback.
/// </summary>
internal sealed class ExecutionWindow
{
    private static readonly string[] SpinnerFrames = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"];

    private readonly IApplication _app;
    private readonly TuiTheme _theme;
    private readonly CommandExecution _execution;
    private readonly ObservableCollection<string> _rows = [];
    private readonly List<ExecutionLine> _mirror = [];
    private readonly Window _window;
    private readonly Label _header;
    private readonly Label _footer;
    private readonly Label _hint;
    private readonly ListView _log;
    private readonly Button _primary;
    private readonly Button _retry;
    private readonly Button _save;
    private readonly Button _copy;
    private readonly string _projectLabel;
    private int _frame;
    private bool _follow = true;
    private bool _finalized;
    private int _syncedDropped;
    private bool _retryRequested;
    private string? _logPath;
    private bool _closed;

    private ExecutionWindow(
        IApplication app,
        TuiTheme theme,
        TuiHistoryStore history,
        CommandExecution execution,
        string projectLabel)
    {
        _app = app;
        _theme = theme;
        _execution = execution;
        _projectLabel = projectLabel;
        History = history;

        _window = new Window
        {
            Title = $" deco {execution.Invocation.CommandPath} ",
            X = Pos.Percent(4),
            Y = Pos.Percent(6),
            Width = Dim.Percent(92),
            Height = Dim.Percent(82),
            BorderStyle = LineStyle.Rounded,
        };

        _header = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(2),
            Height = 1,
            Text = string.Empty,
        };
        _window.Add(_header);

        var output = new FrameView
        {
            Title = " Output ",
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(7),
            BorderStyle = LineStyle.Rounded,
        };
        _log = new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        _log.SetSource(_rows);
        _log.RowRender += (_, e) =>
        {
            if (e.Row >= 0 && e.Row < _mirror.Count)
            {
                ExecutionLine line = _mirror[e.Row];
                e.RowAttribute = theme.LogAttribute(line.Text, line.IsError);
            }
        };
        _log.ValueChanged += (_, _) =>
        {
            int last = _rows.Count - 1;
            _follow = _log.Value is null || _log.Value >= last;
        };
        output.Add(_log);
        _window.Add(output);

        _footer = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(4),
            Width = Dim.Fill(2),
            Height = 1,
            Text = string.Empty,
        };
        _window.Add(_footer);

        _hint = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(3),
            Width = Dim.Fill(2),
            Height = 1,
            Text = "Esc cancel · pgup/pgdn scroll · running…",
        };
        _hint.SetScheme(new Scheme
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
        _window.Add(_hint);

        _primary = new Button
        {
            Text = "Cancel",
            X = Pos.Center() - 26,
            Y = Pos.AnchorEnd(1),
        };
        _primary.Accepted += (_, _) => PrimaryAction();
        _window.Add(_primary);

        _retry = new Button
        {
            Text = "Retry",
            X = Pos.Center() - 4,
            Y = Pos.AnchorEnd(1),
            Enabled = false,
        };
        _retry.Accepted += (_, _) => Retry();
        _window.Add(_retry);

        _save = new Button
        {
            Text = "Save log",
            X = Pos.Center() + 8,
            Y = Pos.AnchorEnd(1),
            Enabled = false,
        };
        _save.Accepted += (_, _) => SaveLog();
        _window.Add(_save);

        _copy = new Button
        {
            Text = "Copy log",
            X = Pos.Center() + 22,
            Y = Pos.AnchorEnd(1),
            Enabled = false,
        };
        _copy.Accepted += (_, _) => CopyLog();
        _window.Add(_copy);

        _window.KeyDown += (_, key) =>
        {
            if (key == Key.Esc)
            {
                key.Handled = true;
                PrimaryAction();
            }
            else if (key == Key.R && _execution.Phase != ExecutionPhase.Running && !key.IsCtrl)
            {
                key.Handled = true;
                Retry();
            }
            else if (key == Key.L && !key.IsCtrl)
            {
                key.Handled = true;
                SaveLog();
            }
            else if (key == Key.C && !key.IsCtrl && _execution.Phase != ExecutionPhase.Running)
            {
                key.Handled = true;
                CopyLog();
            }
            else if (key == Key.Q && !key.IsCtrl)
            {
                key.Handled = true;
            }
        };

        theme.ApplyDialog(_window);
        _theme.ApplyTo(_log);
    }

    public TuiHistoryStore History { get; }

    public static ExecutionOutcome Show(
        IApplication app,
        TuiTheme theme,
        TuiHistoryStore history,
        CommandExecution execution,
        string projectLabel)
    {
        var window = new ExecutionWindow(app, theme, history, execution, projectLabel);
        window.Start();
        app.Run(window._window);
        return window.Finish();
    }

    private void Start()
    {
        _mirror.Add(new ExecutionLine(DateTimeOffset.Now, false,
            $"→ {_execution.DisplayCommand}"));
        _mirror.Add(new ExecutionLine(DateTimeOffset.Now, false,
            $"· working directory: {_execution.WorkingDirectory ?? "(default)"}"));
        _mirror.Add(new ExecutionLine(DateTimeOffset.Now, false,
            $"· project: {_projectLabel}"));
        _mirror.Add(new ExecutionLine(DateTimeOffset.Now, false, string.Empty));
        SyncRows();

        _execution.Start();
        _app.AddTimeout(TimeSpan.FromMilliseconds(80), Pump);
        UpdateHeader();
        _log.SetFocus();
    }

    /// <summary>Runs on the UI thread: drains queued output, animates, finalizes once.</summary>
    private bool Pump()
    {
        if (_closed)
        {
            return false;
        }

        IReadOnlyList<ExecutionLine> drained = _execution.Drain();
        if (drained.Count > 0)
        {
            foreach (ExecutionLine line in drained)
            {
                _mirror.Add(new ExecutionLine(line.Timestamp, line.IsError,
                    line.IsError ? "! " + line.Text : line.Text));
            }

            SyncRows();
            if (_follow)
            {
                _log.Value = _rows.Count - 1;
                _log.SelectedItem = _rows.Count - 1;
                _log.EnsureSelectedItemVisible();
            }
        }

        UpdateHeader();

        if (_execution.Phase != ExecutionPhase.Running && !_finalized)
        {
            FinalizeRun();
        }

        return !_finalized;
    }

    private void SyncRows()
    {
        // _rows mirrors _mirror. When the retained-line cap drops the oldest lines,
        // remove the same lines from the view first, then append what is new, so a
        // long run keeps scrolling instead of freezing at the cap.
        int dropped = _execution.DroppedLines;
        if (dropped > _syncedDropped)
        {
            int remove = Math.Min(dropped - _syncedDropped, _rows.Count);
            for (int i = 0; i < remove; i++)
            {
                _rows.RemoveAt(0);
            }

            _syncedDropped = dropped;
            _follow = true;
        }

        for (int i = _rows.Count; i < _mirror.Count; i++)
        {
            _rows.Add(_mirror[i].Text);
        }
    }

    private void UpdateHeader()
    {
        if (_execution.Phase == ExecutionPhase.Running)
        {
            _frame++;
            string spinner = SpinnerFrames[_frame % SpinnerFrames.Length];
            _header.Text = $"{spinner} running · {_execution.Invocation.Risk.Badge()} · {_execution.Elapsed.TotalSeconds:0.0}s · {_projectLabel}";
            _header.SetNeedsDraw();
        }
    }

    private void FinalizeRun()
    {
        _execution.Complete();
        _finalized = true;
        _retry.Enabled = true;
        _save.Enabled = true;
        _copy.Enabled = true;
        _primary.Text = "Close";
        _hint.Text = "Esc close · R retry · L save log · C copy log";

        string outcome;
        switch (_execution.Phase)
        {
            case ExecutionPhase.Succeeded:
                outcome = "ok · exit 0";
                _footer.SetScheme(new Scheme
                {
                    Normal = _theme.Success,
                    Focus = _theme.Success,
                    HotNormal = _theme.Success,
                    HotFocus = _theme.Success,
                    Active = _theme.Success,
                    HotActive = _theme.Success,
                });
                break;
            case ExecutionPhase.Canceled:
                outcome = "interrupted · not rolled back";
                _footer.SetScheme(ErrorScheme());
                break;
            default:
                outcome = _execution.ExitCode is { } code ? $"failed · exit {code}" : "failed";
                _footer.SetScheme(ErrorScheme());
                break;
        }

        _header.Text = $"{outcome} · {_execution.Elapsed.TotalSeconds:0.0}s · {_execution.DisplayCommand}";
        _footer.Text = BuildFooter();
        SaveLog(silent: true);
        _header.SetNeedsDraw();
        _footer.SetNeedsDraw();
        _hint.SetNeedsDraw();
    }

    private Scheme ErrorScheme() => new()
    {
        Normal = _theme.Error,
        Focus = _theme.Error,
        HotNormal = _theme.Error,
        HotFocus = _theme.Error,
        Active = _theme.Error,
        HotActive = _theme.Error,
    };

    private string BuildFooter()
    {
        ExecutionPhase phase = _execution.Phase;
        string detail = _execution.Failure ?? OutcomeText(phase);
        long dropped = _execution.DroppedLines;
        string droppedText = dropped > 0 ? $" · {dropped} older lines dropped" : string.Empty;
        string log = _logPath is null ? string.Empty : $" · log: {_logPath}";
        return $"{OutcomeText(phase)} — {detail}{droppedText}{log}";
    }

    private static string OutcomeText(ExecutionPhase phase) => phase switch
    {
        ExecutionPhase.Succeeded => "succeeded",
        ExecutionPhase.Failed => "failed",
        ExecutionPhase.Canceled => "interrupted",
        ExecutionPhase.Running => "running",
        _ => "not started",
    };

    private void PrimaryAction()
    {
        if (_execution.Phase == ExecutionPhase.Running)
        {
            bool dangerous = _execution.Invocation.Risk != CommandRisk.ReadOnly &&
                             _execution.Invocation.Risk != CommandRisk.RemoteRead;
            bool confirmed = TuiConfirm.Ask(
                _app,
                _theme,
                "Stop the running command?",
                [
                    "Killing the child process is not a rollback.",
                    "Local files may be partially written.",
                    dangerous
                        ? "Remote state (Partner Center / GitHub) may be left ambiguous."
                        : "This command does not write remote state.",
                    string.Empty,
                    "Inspect the state before retrying. Continue?",
                ],
                "Stop",
                dangerous);

            if (confirmed)
            {
                _execution.Cancel();
                _hint.Text = "stopping…";
                _hint.SetNeedsDraw();
            }

            return;
        }

        _closed = true;
        _app.RequestStop(_window);
    }

    private void Retry()
    {
        if (_execution.Phase == ExecutionPhase.Running)
        {
            return;
        }

        _retryRequested = true;
        _closed = true;
        _app.RequestStop(_window);
    }

    private void SaveLog(bool silent = false)
    {
        if (_logPath is not null)
        {
            if (!silent)
            {
                _hint.Text = $"log: {_logPath}";
                _hint.SetNeedsDraw();
            }

            return;
        }

        _logPath = History.SaveLog(_execution.Invocation.CommandPath, _execution.BuildLogText());
        if (!silent)
        {
            _hint.Text = _logPath is null ? "could not write the log file" : $"log: {_logPath}";
            _hint.SetNeedsDraw();
        }

        _footer.Text = BuildFooter();
        _footer.SetNeedsDraw();
    }

    /// <summary>Copies the redacted log to the clipboard; falls back to the saved log path.</summary>
    private void CopyLog()
    {
        if (_execution.Phase == ExecutionPhase.Running)
        {
            return;
        }

        SaveLog(silent: true);
        if (TuiClipboard.TryCopy(_app, _execution.BuildLogText()))
        {
            _hint.Text = "log copied to clipboard (redacted)";
        }
        else
        {
            _hint.Text = _logPath is null
                ? "clipboard unavailable and log not saved"
                : $"clipboard unavailable — log saved: {_logPath}";
        }

        _hint.SetNeedsDraw();
    }

    private ExecutionOutcome Finish()
    {
        _closed = true;
        if (!_finalized)
        {
            // The window closed while the child was still running: stop it.
            _execution.Cancel();
            _execution.Complete();
        }

        ExecutionPhase phase = _execution.Phase;
        string outcome = phase switch
        {
            ExecutionPhase.Succeeded => "succeeded",
            ExecutionPhase.Canceled => "canceled",
            _ => "failed",
        };

        var entry = new TuiHistoryEntry
        {
            CommandPath = _execution.Invocation.CommandPath,
            CommandLine = TuiRedaction.Redact(_execution.DisplayCommand),
            ProjectRoot = _execution.WorkingDirectory ?? string.Empty,
            StartedAt = DateTimeOffset.Now - _execution.Elapsed,
            EndedAt = DateTimeOffset.Now,
            DurationSeconds = Math.Round(_execution.Elapsed.TotalSeconds, 1),
            ExitCode = _execution.ExitCode,
            Outcome = outcome,
            Summary = TuiRedaction.Redact(_execution.Failure ?? "Completed."),
            LogPath = _logPath,
            Risk = _execution.Invocation.Risk.Badge(),
        };

        _execution.Dispose();
        return new ExecutionOutcome(_retryRequested, entry);
    }
}
