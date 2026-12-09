using DevCli.Tui.Commands;

namespace DevCli.Tui.Tests;

public sealed class TuiCommandCatalogTests
{
    private static TuiCommandCatalog Catalog(params string[] extraPaths)
    {
        var commands = new List<TuiCommandInfo>();
        foreach (TuiCommandDescriptor descriptor in TuiCommandCatalog.Curated)
        {
            commands.Add(new TuiCommandInfo(descriptor.Path, descriptor.Description, OptionsFor(descriptor.Path)));
        }

        commands.Add(new TuiCommandInfo("build", "Build and package the app.", []));
        foreach (string path in extraPaths)
        {
            commands.Add(new TuiCommandInfo(path, "Brand new command.", []));
        }

        return new TuiCommandCatalog(commands);
    }

    private static IReadOnlyList<string> OptionsFor(string path) =>
        path switch
        {
            "store pricing" => ["--app-id", "--set", "--format", "--dry-run"],
            "doctor" => ["--workflow", "--full", "--format"],
            _ => ["--format", "--dry-run"],
        };

    [Fact]
    public void Resolves_the_longest_matching_command_path()
    {
        var catalog = Catalog();

        Assert.True(catalog.TryResolve("store pricing --set FR=Standard", out CommandInvocation? invocation, out _));
        Assert.NotNull(invocation);
        Assert.Equal("store pricing", invocation.CommandPath);
        Assert.Equal(["--set", "FR=Standard"], invocation.Arguments);
        Assert.Equal(CommandRisk.RemoteMutating, invocation.Risk);
    }

    [Fact]
    public void Unknown_commands_never_resolve()
    {
        var catalog = Catalog();

        Assert.False(catalog.TryResolve("publish everything", out CommandInvocation? invocation, out string error));
        Assert.Null(invocation);
        Assert.Contains("Unknown command", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_input_reports_the_quote_problem()
    {
        var catalog = Catalog();

        Assert.False(catalog.TryResolve("store pricing --set \"FR", out _, out string error));
        Assert.Contains("Unterminated quote", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Dry_run_flag_is_detected_so_the_ui_can_skip_confirmation()
    {
        var catalog = Catalog();

        Assert.True(catalog.TryResolve("build msix --validate", out CommandInvocation? withoutDryRun, out _));
        Assert.NotNull(withoutDryRun);
        Assert.True(withoutDryRun.DryRunSupported);
        Assert.False(withoutDryRun.HasDryRun);
        Assert.True(withoutDryRun.Risk.RequiresConfirmation());

        Assert.True(catalog.TryResolve("build msix --validate --dry-run", out CommandInvocation? withDryRun, out _));
        Assert.NotNull(withDryRun);
        Assert.True(withDryRun.HasDryRun);
    }

    [Fact]
    public void Uncurated_commands_default_to_a_conservative_mutating_risk()
    {
        var catalog = Catalog("widgets frobnicate");

        Assert.True(catalog.TryResolve("widgets frobnicate", out CommandInvocation? invocation, out _));
        Assert.NotNull(invocation);
        Assert.Equal(CommandRisk.LocalMutating, invocation.Risk);
        Assert.True(invocation.Risk.RequiresConfirmation());
    }

    [Fact]
    public void Uncurated_commands_borrow_the_live_description()
    {
        var catalog = Catalog();

        TuiCommandDescriptor descriptor = catalog.Describe("build");

        Assert.Equal("Build and package the app.", descriptor.Description);
        Assert.Equal("build", descriptor.Name);
    }

    [Fact]
    public void Categories_only_advertise_commands_that_exist_in_the_live_tree()
    {
        var commands = new List<TuiCommandInfo>
        {
            new("info", "Info.", []),
            new("doctor", "Doctor.", ["--workflow"]),
        };
        var catalog = new TuiCommandCatalog(commands);

        Assert.Empty(catalog.ForCategory(TuiCommandCatalog.CategoryStore));

        IReadOnlyList<TuiCommandDescriptor> health = catalog.ForCategory(TuiCommandCatalog.CategoryHealth);
        Assert.Equal(["info", "doctor"], health.Select(d => d.Path));

        // ForCategory filters against the tree, so the missing one is dropped.
        Assert.DoesNotContain(health, d => d.Path == "onboard");
    }

    [Fact]
    public void Quick_actions_all_resolve_against_the_live_tree()
    {
        var catalog = Catalog();

        foreach (string action in catalog.QuickActions)
        {
            Assert.True(catalog.TryResolve(action, out CommandInvocation? invocation, out string error), action + ": " + error);
            Assert.NotNull(invocation);
        }
    }

    [Fact]
    public void Empty_query_lists_curated_commands_starting_with_the_first_category()
    {
        var catalog = Catalog();

        IReadOnlyList<TuiSuggestion> suggestions = catalog.Suggest(string.Empty);

        Assert.NotEmpty(suggestions);
        Assert.All(suggestions, s => Assert.False(s.IsOption));
        Assert.Contains(suggestions, s => s.InsertText == "info");
    }

    [Fact]
    public void Typing_dashes_suggests_that_commands_options()
    {
        var catalog = Catalog();

        IReadOnlyList<TuiSuggestion> suggestions = catalog.Suggest("doctor --");

        Assert.NotEmpty(suggestions);
        Assert.All(suggestions, s => Assert.True(s.IsOption));
        Assert.Contains(suggestions, s => s.InsertText == "--workflow");
    }

    [Fact]
    public void Text_search_matches_words_in_the_path_or_description()
    {
        var catalog = Catalog();

        Assert.Contains(catalog.Suggest("screenshots"), s => s.InsertText == "sandbox capture");
    }

    [Fact]
    public void Interactive_only_commands_are_flagged_so_the_ui_can_refuse_them()
    {
        var catalog = Catalog();

        Assert.True(catalog.TryResolve("store price", out CommandInvocation? invocation, out _));
        Assert.NotNull(invocation);
        Assert.True(invocation.InteractiveOnly);

        Assert.True(catalog.TryResolve("store listings", out CommandInvocation? safe, out _));
        Assert.NotNull(safe);
        Assert.False(safe.InteractiveOnly);
    }

    [Fact]
    public void The_ui_command_itself_is_interactive_only_so_the_tui_never_nests()
    {
        var commands = new List<TuiCommandInfo>
        {
            new("ui", "Open the interactive full-screen TUI.", ["--project"]),
            new("info", "Info.", []),
        };
        var catalog = new TuiCommandCatalog(commands);

        Assert.True(catalog.TryResolve("ui", out CommandInvocation? invocation, out _));
        Assert.NotNull(invocation);
        Assert.Equal("ui", invocation.CommandPath);
        Assert.True(invocation.InteractiveOnly);
        Assert.False(invocation.Risk.RequiresConfirmation());
    }
}
