using System.Text;
using DevCli.Tui.Commands;
using DevCli.Tui.Configuration;
using DevCli.Tui.Ui;
using Terminal.Gui.App;

namespace DevCli.Tui.Tests;

/// <summary>
/// Headless render test: drives the real shell through the ANSI driver at a fixed
/// size, captures the actual cell buffer, then resizes to a narrow terminal and
/// captures again. It cannot judge taste, but it proves the shell draws, reacts to
/// small terminals, and tears down without throwing.
/// </summary>
[Collection("TuiPaths")]
public sealed class TuiShellSmokeTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "deco-tui-tests", Guid.NewGuid().ToString("n"));

    [Fact]
    public void Shell_renders_dashboard_resizes_to_compact_and_stops_cleanly()
    {
        string? previous = TuiPaths.HomeOverride;
        TuiPaths.HomeOverride = _home;
        try
        {
            using IApplication app = Application.Create();
            app.ForceDriver = "ansi";
            app.Init();
            app.Driver!.SetScreenSize(120, 40);

            var options = new TuiLaunchOptions(
                ProjectArgument: null,
                Verbosity: "quiet",
                ToolName: "deco",
                ToolTitle: "DevEcosystem Commander",
                ToolVersion: "0.0.0-test",
                Commands: SampleTree(),
                NoAnsi: true);

            var wide = string.Empty;
            var narrow = string.Empty;
            var history = string.Empty;
            var settings = string.Empty;

            using var shell = new TuiShell(app, options);
            app.AddTimeout(TimeSpan.FromMilliseconds(80), () =>
            {
                wide = Snapshot(app);
                app.Driver!.SetScreenSize(54, 20);
                return false;
            });
            app.AddTimeout(TimeSpan.FromMilliseconds(160), () =>
            {
                // A timer-driven loop has no terminal input to wake it, so force the
                // frame deterministically instead of waiting for a redraw tick.
                app.LayoutAndDraw(true);
                narrow = Snapshot(app);
                app.Driver!.SetScreenSize(120, 40);
                shell.ShowSection(ShellSection.History);
                return false;
            });
            app.AddTimeout(TimeSpan.FromMilliseconds(240), () =>
            {
                app.LayoutAndDraw(true);
                history = Snapshot(app);
                shell.ShowSection(ShellSection.Settings);
                return false;
            });
            app.AddTimeout(TimeSpan.FromMilliseconds(320), () =>
            {
                app.LayoutAndDraw(true);
                settings = Snapshot(app);
                shell.RequestStop();
                return false;
            });

            shell.Run();

            // The wide frame shows the header, the navigation pane and the real project panes.
            Assert.Contains("deco ui", wide, StringComparison.Ordinal);
            Assert.Contains("DevEcosystem Commander", wide, StringComparison.Ordinal);
            Assert.Contains("Projects", wide, StringComparison.Ordinal);
            Assert.Contains("Dashboard", wide, StringComparison.Ordinal);
            Assert.Contains("Quick actions", wide, StringComparison.Ordinal);

            // Below 74 columns the nav pane collapses and the dashboard stacks, so the
            // nav labels must be gone while the content is still drawn.
            Assert.DoesNotContain("Projects", narrow, StringComparison.Ordinal);
            Assert.Contains("Dashboard", narrow, StringComparison.Ordinal);
            Assert.Contains("deco ui", narrow, StringComparison.Ordinal);

            // The reworked History section draws its filter row and outcome cycler.
            Assert.Contains("Filter by command", history, StringComparison.Ordinal);
            Assert.Contains("Outcome:", history, StringComparison.Ordinal);
            Assert.Contains("Clear history", history, StringComparison.Ordinal);

            // Settings shows the default project folder controls.
            Assert.Contains("Default project folder", settings, StringComparison.Ordinal);

            Assert.True(File.Exists(TuiPaths.PreferencesFile),
                "The shell should persist preferences when the session ends.");
        }
        finally
        {
            TuiPaths.HomeOverride = previous;
        }
    }

    private static string Snapshot(IApplication app)
    {
        var sb = new StringBuilder();
        Terminal.Gui.Drawing.Cell[,] cells = app.Driver!.Contents!;
        int rows = cells.GetLength(0);
        int cols = cells.GetLength(1);
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                sb.Append(cells[y, x].Grapheme ?? " ");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static IReadOnlyList<TuiCommandInfo> SampleTree()
    {
        var commands = new List<TuiCommandInfo>();
        foreach (TuiCommandDescriptor descriptor in TuiCommandCatalog.Curated)
        {
            commands.Add(new TuiCommandInfo(descriptor.Path, descriptor.Description, ["--format", "--dry-run"]));
        }

        // Parents exist in the real tree too; scanning must not mistake them for leaves.
        commands.Add(new TuiCommandInfo("build", "Build and package the app.", []));
        commands.Add(new TuiCommandInfo("store", "Store commands.", []));
        commands.Add(new TuiCommandInfo("vm", "VM commands.", []));
        return commands;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_home))
            {
                Directory.Delete(_home, recursive: true);
            }
        }
        catch
        {
            // Test cleanup is best effort.
        }
    }
}
