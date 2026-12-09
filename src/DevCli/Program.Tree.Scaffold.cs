// Command-tree builders extracted from Main (Program.cs).
// Each Add* method registers one domain's commands on the root;
// handlers themselves live in the Program.<Domain>.cs files.
using System.CommandLine;
using DevCli.Core;

static partial class Program
{
    private static void AddScaffoldAndVersionCommands(RootCommand root, GlobalOptions globals)
    {
        var versionCmd = new Command("version", "Version utilities (csproj quad-sync, CHANGELOG stubs).");
        root.Subcommands.Add(versionCmd);
        var bump = new Command("bump", "Bump the app version across csproj + CITATION.cff + CHANGELOG.md. E.g. deco version bump 0.6.2-beta --dry-run");
        var newVersionArg = new Argument<string>("newVersion") { Description = "New version: 2-4 numeric parts, optional -suffix (e.g. 0.6.2 or 0.6.2-beta)." };
        var dateOption = new Option<string>("--date") { Description = "Release date yyyy-MM-dd for CITATION.cff/CHANGELOG (default: today)." };
        var bumpDryRun = new Option<bool>("--dry-run") { Description = "Print planned edits, write nothing." };
        bump.Arguments.Add(newVersionArg);
        bump.Options.Add(dateOption);
        bump.Options.Add(bumpDryRun);
        versionCmd.Subcommands.Add(bump);
        bump.SetAction((ParseResult pr) => RunVersionBump(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(newVersionArg) ?? string.Empty,
            pr.GetValue(dateOption) ?? string.Empty,
            pr.GetValue(bumpDryRun)));

        var weight = new Command("weight", "Publish win-x64 Release to temp and report size vs baseline. E.g. deco version weight --fail-on-jump");
        var failOnJump = new Option<bool>("--fail-on-jump") { Description = "Exit 1 on an unexplained >10% jump (CI guardrail); otherwise warn only." };
        var timeoutOption = new Option<int>("--timeout-sec") { Description = "dotnet publish timeout in seconds (default: 600)." };
        weight.Options.Add(failOnJump);
        weight.Options.Add(timeoutOption);
        versionCmd.Subcommands.Add(weight);
        weight.SetAction((ParseResult pr) => RunVersionWeight(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(failOnJump),
            pr.GetValue(timeoutOption)));

        var update = new Command("update", "Check for a stable release and offer to install it.");
        var updateCheck = new Option<bool>("--check") { Description = "Only check for an update; do not download or install it." };
        var updateInstall = new Option<bool>("--install") { Description = "Compatibility option; installation is now offered by default for supported installs." };
        var updateYes = new Option<bool>("--yes") { Description = "Skip the confirmation prompt and start the cancelable setup wizard." };
        var updateDryRun = new Option<bool>("--dry-run") { Description = "Check the plan without downloading or launching the installer." };
        var updateRequireAttestation = new Option<bool>("--require-attestation") { Description = "Require GitHub Artifact Attestation verification via `gh attestation verify` before launching the installer." };
        update.Options.Add(updateCheck);
        update.Options.Add(updateInstall);
        update.Options.Add(updateYes);
        update.Options.Add(updateDryRun);
        update.Options.Add(updateRequireAttestation);
        root.Subcommands.Add(update);
        update.SetAction((ParseResult pr, CancellationToken cancellationToken) => RunUpdateAsync(
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(updateCheck),
            pr.GetValue(updateInstall),
            pr.GetValue(updateYes),
            pr.GetValue(updateDryRun),
            pr.GetValue(updateRequireAttestation),
            cancellationToken));

        var scaffold = new Command("scaffold", "Generate repo files (Store listings, protocol registration).");
        root.Subcommands.Add(scaffold);

        var listing = new Command("listing", "Draft Partner Center listing files from README.md. E.g. deco scaffold listing --dry-run");
        var outputOption = new Option<string>("--output") { Description = "Output folder (default: <repo>/Store/Listing)." };
        var listingDryRun = new Option<bool>("--dry-run") { Description = "Print planned files, write nothing." };
        listing.Options.Add(outputOption);
        listing.Options.Add(listingDryRun);
        scaffold.Subcommands.Add(listing);
        listing.SetAction((ParseResult pr) => RunScaffoldListing(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(outputOption) ?? string.Empty,
            pr.GetValue(listingDryRun)));

        var protocol = new Command("protocol", "Register the app deep-link URI scheme (HKCU, per-user). E.g. deco scaffold protocol --dry-run");
        var schemeOption = new Option<string>("--scheme") { Description = "URI scheme with :// (default: protocol from .devcli.json)." };
        var exeOption = new Option<string>("--exe") { Description = "App exe path (default: auto-find bin/**/<App>.exe)." };
        var unregisterOption = new Option<bool>("--unregister") { Description = "Remove the scheme instead of registering." };
        var protocolDryRun = new Option<bool>("--dry-run") { Description = "Print planned registry actions, write nothing." };
        protocol.Options.Add(schemeOption);
        protocol.Options.Add(exeOption);
        protocol.Options.Add(unregisterOption);
        protocol.Options.Add(protocolDryRun);
        scaffold.Subcommands.Add(protocol);
        protocol.SetAction((ParseResult pr) => RunScaffoldProtocol(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(schemeOption) ?? string.Empty,
            pr.GetValue(exeOption) ?? string.Empty,
            pr.GetValue(unregisterOption),
            pr.GetValue(protocolDryRun)));

        var icon = new Command("icon", "Regenerate app.ico + Logo PNGs from one square PNG. E.g. deco scaffold icon --source C:\\art\\logo.png --dry-run");
        var sourceOption = new Option<string>("--source") { Description = "Square source PNG, >= 512px per side (required)." };
        var assetsOption = new Option<string>("--assets-dir") { Description = "Target Assets folder (default: <repo>/Assets)." };
        var paddingOption = new Option<int>("--padding") { Description = "Transparent-margin trim 0-25% (default: 0)." };
        var iconDryRun = new Option<bool>("--dry-run") { Description = "Preview source analysis, write nothing." };
        icon.Options.Add(sourceOption);
        icon.Options.Add(assetsOption);
        icon.Options.Add(paddingOption);
        icon.Options.Add(iconDryRun);
        scaffold.Subcommands.Add(icon);
        icon.SetAction((ParseResult pr) => RunScaffoldIcon(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(sourceOption) ?? string.Empty,
            pr.GetValue(assetsOption) ?? string.Empty,
            pr.GetValue(paddingOption),
            pr.GetValue(iconDryRun)));

        var shortcut = new Command("shortcut", "Create desktop shortcuts (launch + dev loop). E.g. deco scaffold shortcut --dry-run");
        var nameOption = new Option<string>("--name") { Description = "Shortcut base name (default: app id)." };
        var shortcutExe = new Option<string>("--exe") { Description = "Built exe path (default: auto-find bin/**/<App>.exe)." };
        var devScriptOption = new Option<string>("--dev-script") { Description = "Dev launcher script (default: Scripts/run-app.ps1 else launch-dev.ps1)." };
        var outputDirOption = new Option<string>("--output-dir") { Description = "Where to write .lnk files (default: Desktop)." };
        var shortcutDryRun = new Option<bool>("--dry-run") { Description = "Print planned shortcuts, write nothing." };
        shortcut.Options.Add(nameOption);
        shortcut.Options.Add(shortcutExe);
        shortcut.Options.Add(devScriptOption);
        shortcut.Options.Add(outputDirOption);
        shortcut.Options.Add(shortcutDryRun);
        scaffold.Subcommands.Add(shortcut);
        shortcut.SetAction((ParseResult pr) => RunScaffoldShortcut(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(nameOption) ?? string.Empty,
            pr.GetValue(shortcutExe) ?? string.Empty,
            pr.GetValue(devScriptOption) ?? string.Empty,
            pr.GetValue(outputDirOption) ?? string.Empty,
            pr.GetValue(shortcutDryRun)));

        var splash = new Command("splash", "Render the Velopack Setup.exe splash (640x400). E.g. deco scaffold splash --version 1.0.0-beta --dry-run");
        var splashVersion = new Option<string>("--version") { Description = "Release version for the pill (required unless --static)." };
        var channelOption = new Option<string>("--channel") { Description = "Release channel: beta|stable (default: beta)." };
        var sizeOption = new Option<double>("--size-mb") { Description = "Payload size MB for the meta line (default: 0, omitted)." };
        var splashOutput = new Option<string>("--output") { Description = "Output PNG (default: <repo>/Releases/setup-splash.png)." };
        var splashLogo = new Option<string>("--logo") { Description = "Logo PNG path (default: <repo>/Assets/Logo.png)." };
        var staticOption = new Option<bool>("--static") { Description = "Timeless fallback: no version pill, no meta line." };
        var themeOption = new Option<string>("--theme") { Description = "Dark|Light (default: Dark)." };
        var splashDryRun = new Option<bool>("--dry-run") { Description = "Validate inputs, render nothing." };
        splash.Options.Add(splashVersion);
        splash.Options.Add(channelOption);
        splash.Options.Add(sizeOption);
        splash.Options.Add(splashOutput);
        splash.Options.Add(splashLogo);
        splash.Options.Add(staticOption);
        splash.Options.Add(themeOption);
        splash.Options.Add(splashDryRun);
        scaffold.Subcommands.Add(splash);
        splash.SetAction((ParseResult pr) => RunScaffoldSplash(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(splashVersion) ?? string.Empty,
            pr.GetValue(channelOption) ?? "beta",
            pr.GetValue(sizeOption),
            pr.GetValue(splashOutput) ?? string.Empty,
            pr.GetValue(splashLogo) ?? string.Empty,
            pr.GetValue(staticOption),
            pr.GetValue(themeOption) ?? "Dark",
            pr.GetValue(splashDryRun)));
    }
}
