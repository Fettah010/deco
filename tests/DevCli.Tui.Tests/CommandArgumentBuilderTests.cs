using DevCli.Tui.Commands;
using DevCli.Tui.Execution;

namespace DevCli.Tui.Tests;

public sealed class CommandArgumentBuilderTests
{
    private static CommandInvocation Invocation(params string[] args) =>
        new("store pricing", args, CommandRisk.RemoteMutating, DryRunSupported: true, HasDryRun: false, InteractiveOnly: false);

    [Fact]
    public void Appends_tui_owned_globals_in_a_fixed_order()
    {
        string[] args = CommandArgumentBuilder.Build(
            ["dotnet", "deco.dll"],
            Invocation("--set", "FR=Standard"),
            "D:\\repo",
            "normal");

        Assert.Equal(
            ["dotnet", "deco.dll", "store", "pricing", "--set", "FR=Standard",
             "--project", "D:\\repo", "--verbosity", "normal", "--format", "table", "--no-ansi"],
            args);
    }

    [Fact]
    public void Strips_globals_the_tui_owns_so_output_stays_readable()
    {
        string[] args = CommandArgumentBuilder.Build(
            ["deco"],
            Invocation("--format", "json", "--no-ansi", "--project", "C:\\other", "--verbosity=quiet", "--set", "FR=Standard"),
            null,
            "minimal");

        Assert.DoesNotContain("json", args);
        Assert.DoesNotContain("C:\\other", args);
        Assert.DoesNotContain("quiet", args);
        Assert.Contains("--set", args);
        Assert.Equal("table", args[^2]);
        Assert.Equal("--no-ansi", args[^1]);
        Assert.DoesNotContain("--project", args);
        Assert.Single(args, a => a == "--format");
    }

    [Fact]
    public void Omits_project_when_the_ui_has_no_project_context()
    {
        string[] args = CommandArgumentBuilder.Build(["deco"], Invocation(), projectRoot: null, verbosity: string.Empty);

        Assert.DoesNotContain("--project", args);
        Assert.DoesNotContain("--verbosity", args);
        Assert.Equal(["--format", "table", "--no-ansi"], args[^3..]);
    }

    [Fact]
    public void Display_quotes_only_what_needs_quoting()
    {
        string display = CommandArgumentBuilder.Display(["deco", "build", "msix", "--output", "C:\\My Folder\\out"]);

        Assert.Equal("deco build msix --output \"C:\\My Folder\\out\"", display);
    }

    [Fact]
    public void Strip_keeps_unknown_options_and_their_values()
    {
        var stripped = CommandArgumentBuilder.StripTuiOwnedGlobals(["--workflow", "basic", "--full"]);

        Assert.Equal(["--workflow", "basic", "--full"], stripped);
    }

    [Fact]
    public void Flag_style_globals_never_swallow_the_next_option()
    {
        var stripped = CommandArgumentBuilder.StripTuiOwnedGlobals(["--no-ansi", "--set", "FR=Standard"]);

        Assert.Equal(["--set", "FR=Standard"], stripped);
    }
}
