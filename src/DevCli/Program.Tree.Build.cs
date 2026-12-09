// Command-tree builders extracted from Main (Program.cs).
// Each Add* method registers one domain's commands on the root;
// handlers themselves live in the Program.<Domain>.cs files.
using System.CommandLine;
using DevCli.Core;

static partial class Program
{
    private static void AddBuildAndReleaseCommands(RootCommand root, GlobalOptions globals)
    {
        var build = new Command("build", "Build and package the app (MSIX, Velopack).");
        root.Subcommands.Add(build);

        var msix = new Command("msix", "Pack an MSIX (+ .appinstaller / .msixupload). E.g. deco build msix --validate --publisher \"CN=Acme\"");
        var msixVersion = new Option<string>("--version") { Description = "Package version (default: csproj <Version>)." };
        var platformOption = new Option<string>("--platform") { Description = "x64|arm64 (default: x64)." };
        var publisherOption = new Option<string>("--publisher") { Description = "Publisher ID (must match signing cert; placeholder rejected by --validate)." };
        var certOption = new Option<string>("--cert") { Description = "Signing .pfx path (unsigned without it)." };
        var certPassOption = new Option<string>("--cert-password") { Description = "Signing .pfx password (never logged)." };
        var timestampOption = new Option<string>("--timestamp-url") { Description = "RFC3161 timestamp URL." };
        var msixOutput = new Option<string>("--output") { Description = "Output folder (default: <repo>/Releases/Msix)." };
        var manifestOption = new Option<string>("--manifest") { Description = "Package.appxmanifest path (default: Packaging/Msix/Package.appxmanifest)." };
        var logoOption = new Option<string>("--logo") { Description = "Tile source Logo.png (default: Assets/Logo.png)." };
        var appInstallerOption = new Option<bool>("--app-installer") { Description = "Emit the .appinstaller update feed next to the package." };
        var installUrlOption = new Option<string>("--install-url") { Description = "Public base URL hosting the .msix (required with --app-installer)." };
        var hoursOption = new Option<int>("--hours") { Description = "HoursBetweenUpdateChecks (default: 12)." };
        var storeUploadOption = new Option<bool>("--store-upload") { Description = "Bundle + wrap as .msixupload (Store signs it)." };
        var requireOption = new Option<string[]>("--require") { Description = "Extra required staged file, repeatable (e.g. tessdata\\eng.traineddata)." };
        var validateOption = new Option<bool>("--validate") { Description = "Pre-flight only: publisher, version, manifest, tag increase. No SDK, no publish." };
        var msixDryRun = new Option<bool>("--dry-run") { Description = "Stage + validate everything short of makeappx (staging kept)." };
        msix.Options.Add(msixVersion);
        msix.Options.Add(platformOption);
        msix.Options.Add(publisherOption);
        msix.Options.Add(certOption);
        msix.Options.Add(certPassOption);
        msix.Options.Add(timestampOption);
        msix.Options.Add(msixOutput);
        msix.Options.Add(manifestOption);
        msix.Options.Add(logoOption);
        msix.Options.Add(appInstallerOption);
        msix.Options.Add(installUrlOption);
        msix.Options.Add(hoursOption);
        msix.Options.Add(storeUploadOption);
        msix.Options.Add(requireOption);
        msix.Options.Add(validateOption);
        msix.Options.Add(msixDryRun);
        build.Subcommands.Add(msix);
        msix.SetAction((ParseResult pr) => RunBuildMsix(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(msixVersion) ?? string.Empty,
            pr.GetValue(platformOption) ?? "x64",
            pr.GetValue(publisherOption) ?? "CN=YourPublisher",
            pr.GetValue(certOption) ?? string.Empty,
            pr.GetValue(certPassOption) ?? string.Empty,
            pr.GetValue(timestampOption) ?? "http://timestamp.digicert.com",
            pr.GetValue(msixOutput) ?? string.Empty,
            pr.GetValue(manifestOption) ?? string.Empty,
            pr.GetValue(logoOption) ?? string.Empty,
            pr.GetValue(appInstallerOption),
            pr.GetValue(installUrlOption) ?? string.Empty,
            pr.GetValue(hoursOption),
            pr.GetValue(storeUploadOption),
            pr.GetValue(requireOption) ?? [],
            pr.GetValue(validateOption),
            pr.GetValue(msixDryRun)));

        var velopack = new Command("velopack", "Publish + vpk pack (+ upload) a Velopack release. E.g. deco build velopack -v 1.0.1 -c stable --dry-run");
        var vVersion = new Option<string>("--version") { Description = "Release version (required)." };
        var vChannel = new Option<string>("--channel") { Description = "Release channel (default: stable)." };
        var vRuntime = new Option<string>("--runtime") { Description = "RID (default: win-x64)." };
        var vNotes = new Option<string>("--release-notes") { Description = "Markdown notes file path." };
        var vSkipBuild = new Option<bool>("--skip-build") { Description = "Skip dotnet publish." };
        var vDownload = new Option<bool>("--download") { Description = "Fetch previous release for deltas (needs GITHUB_TOKEN)." };
        var vPublish = new Option<bool>("--publish") { Description = "Create the GitHub release published (not draft)." };
        var vPre = new Option<bool>("--pre-release") { Description = "Mark the GitHub release as pre-release." };
        var vTag = new Option<string>("--tag") { Description = "Git tag (default: v<version>)." };
        var vRepo = new Option<string>("--repo") { Description = "Release repo URL (default: $VPK_REPO_URL)." };
        var vDryRun = new Option<bool>("--dry-run") { Description = "Print planned steps, run nothing." };
        velopack.Options.Add(vVersion);
        velopack.Options.Add(vChannel);
        velopack.Options.Add(vRuntime);
        velopack.Options.Add(vNotes);
        velopack.Options.Add(vSkipBuild);
        velopack.Options.Add(vDownload);
        velopack.Options.Add(vPublish);
        velopack.Options.Add(vPre);
        velopack.Options.Add(vTag);
        velopack.Options.Add(vRepo);
        velopack.Options.Add(vDryRun);
        build.Subcommands.Add(velopack);
        velopack.SetAction((ParseResult pr) => RunBuildVelopack(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(vVersion) ?? string.Empty,
            pr.GetValue(vChannel) ?? "stable",
            pr.GetValue(vRuntime) ?? "win-x64",
            pr.GetValue(vNotes) ?? string.Empty,
            pr.GetValue(vSkipBuild),
            pr.GetValue(vDownload),
            pr.GetValue(vPublish),
            pr.GetValue(vPre),
            pr.GetValue(vTag) ?? string.Empty,
            pr.GetValue(vRepo) ?? string.Empty,
            pr.GetValue(vDryRun)));

        var github = new Command("github", "Ship an already-packed Releases/ folder to GitHub Releases.");
        root.Subcommands.Add(github);
        var upload = new Command("upload", "Parallel gh upload (+ publish). E.g. deco github upload --tag v1.0.0 --repo owner/name --dry-run");
        var uChannel = new Option<string>("--channel") { Description = "Release channel (default: stable)." };
        var uTag = new Option<string>("--tag") { Description = "Release tag (required)." };
        var uTitle = new Option<string>("--title") { Description = "Release title (default: \"<App> <tag>\")." };
        var uRepo = new Option<string>("--repo") { Description = "owner/name (default: $VPK_REPO_URL path)." };
        var uDir = new Option<string>("--dir") { Description = "Packed folder (default: <repo>/Releases)." };
        var uFiles = new Option<string[]>("--files") { Description = "Explicit asset paths, repeatable (default: every file in --dir)." };
        var uNotesFile = new Option<string>("--notes-file") { Description = "Release notes file for new drafts." };
        var uPublish = new Option<bool>("--publish") { Description = "Un-draft (publish) after upload." };
        var uPre = new Option<bool>("--pre-release") { Description = "Mark pre-release." };
        var uDryRun = new Option<bool>("--dry-run") { Description = "Print planned gh calls, run nothing." };
        upload.Options.Add(uChannel);
        upload.Options.Add(uTag);
        upload.Options.Add(uTitle);
        upload.Options.Add(uRepo);
        upload.Options.Add(uDir);
        upload.Options.Add(uFiles);
        upload.Options.Add(uNotesFile);
        upload.Options.Add(uPublish);
        upload.Options.Add(uPre);
        upload.Options.Add(uDryRun);
        github.Subcommands.Add(upload);
        upload.SetAction((ParseResult pr) => RunGithubUpload(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(uChannel) ?? "stable",
            pr.GetValue(uTag) ?? string.Empty,
            pr.GetValue(uTitle) ?? string.Empty,
            pr.GetValue(uRepo) ?? string.Empty,
            pr.GetValue(uDir) ?? string.Empty,
            pr.GetValue(uFiles) ?? [],
            pr.GetValue(uNotesFile) ?? string.Empty,
            pr.GetValue(uPublish),
            pr.GetValue(uPre),
            pr.GetValue(uDryRun)));

        var smoke = new Command("smoke", "Local Velopack smoke test without GitHub (1.0.0 + update). E.g. deco smoke --dry-run");
        var sRuntime = new Option<string>("--runtime") { Description = "RID (default: win-x64)." };
        var sBase = new Option<string>("--base-version") { Description = "First version (default: 1.0.0; update is +0.0.1)." };
        var sDryRun = new Option<bool>("--dry-run") { Description = "Print planned steps, run nothing." };
        smoke.Options.Add(sRuntime);
        smoke.Options.Add(sBase);
        smoke.Options.Add(sDryRun);
        root.Subcommands.Add(smoke);
        smoke.SetAction((ParseResult pr) => RunSmoke(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(sRuntime) ?? "win-x64",
            pr.GetValue(sBase) ?? "1.0.0",
            pr.GetValue(sDryRun)));

        var test = new Command("test", "Repo quality gates.");
        root.Subcommands.Add(test);
        var parity = new Command("parity", "App-vs-template mirror check. E.g. deco test parity --exclude \"UI/**\" --rename App.sln=__SafeName__.sln");
        var pAppRoot = new Option<string>("--app-root") { Description = "App tree (default: repo root)." };
        var pTplRoot = new Option<string>("--template-root") { Description = "Template tree (default: <repo>/Templates/Project)." };
        var pExclude = new Option<string[]>("--exclude") { Description = "Glob with no counterpart, repeatable (e.g. UI/**)." };
        var pRename = new Option<string[]>("--rename") { Description = "A=B content-matched rename, repeatable." };
        parity.Options.Add(pAppRoot);
        parity.Options.Add(pTplRoot);
        parity.Options.Add(pExclude);
        parity.Options.Add(pRename);
        test.Subcommands.Add(parity);
        parity.SetAction((ParseResult pr) => RunTestParity(
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(pAppRoot) ?? string.Empty,
            pr.GetValue(pTplRoot) ?? string.Empty,
            pr.GetValue(pExclude) ?? [],
            pr.GetValue(pRename) ?? [],
            pr.GetValue(globals.Project)));

        var pipeline = new Command("pipeline", "Official repo gate: build (0 warnings) + tests. Sandbox-safe: never publishes or packs. E.g. deco test pipeline --skip-tests");
        var skipTestsOption = new Option<bool>("--skip-tests") { Description = "Build only, skip dotnet test." };
        pipeline.Options.Add(skipTestsOption);
        test.Subcommands.Add(pipeline);
        pipeline.SetAction((ParseResult pr) => RunTestPipeline(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(skipTestsOption)));

        var release = new Command("release", "Full release pipelines.");
        root.Subcommands.Add(release);
        var relStore = new Command("store", "Green tree to committed Partner Center submission (7 stages). E.g. deco release store --dry-run");
        var rPublisher = new Option<string>("--publisher") { Description = "Signing publisher ID (required; placeholder rejected)." };
        var rAppId = new Option<string>("--app-id") { Description = "Store Product ID (default: manifest storeAppId)." };
        var rTenant = new Option<string>("--tenant-id") { Description = "Entra tenant ID (Api submitter)." };
        var rClient = new Option<string>("--client-id") { Description = "Entra app client ID (Api submitter)." };
        var rSecret = new Option<string>("--client-secret") { Description = "Entra app secret, never logged (Api submitter)." };
        var rPublishMode = new Option<string>("--publish-mode") { Description = "Immediate|Manual (default: Manual)." };
        var rSubmitter = new Option<string>("--submitter") { Description = "Api|Portal (default: Api)." };
        var rDescription = new Option<string>("--description-file") { Description = "Store description text (default: Store/Listing/description.txt)." };
        var rShotsDir = new Option<string>("--shots-dir") { Description = "Upload screenshots dir (default: Releases/Shots/<version>)." };
        var rReleaseNotes = new Option<string>("--release-notes") { Description = "What's-new text." };
        var rCertNotes = new Option<string>("--cert-notes") { Description = "Notes for certification." };
        var rPackageDir = new Option<string>("--package-dir") { Description = "Copy the submission set here." };
        var rSkipTests = new Option<bool>("--skip-tests") { Description = "Skip unit tests." };
        var rSkipBuild = new Option<bool>("--skip-build") { Description = "Reuse existing packages (freshness-checked)." };
        var rRequireShots = new Option<bool>("--require-shots") { Description = "Fail when no screenshots found." };
        var rSkipShots = new Option<bool>("--skip-shots") { Description = "Upload no listing images." };
        var rSkipWack = new Option<bool>("--skip-wack") { Description = "Skip WACK (owner-side gate)." };
        var rCertified = new Option<bool>("--certified-confirmed") { Description = "Confirm 'certified' wording cross-check done." };
        var rRehearse = new Option<bool>("--rehearse") { Description = "Full live flow, then DELETE instead of commit." };
        var rListingOnly = new Option<bool>("--listing-only") { Description = "Text-only draft update, then delete." };
        var rSkipSubmit = new Option<bool>("--skip-submit") { Description = "Stop after upload-ready packages." };
        var rDryRun = new Option<bool>("--dry-run") { Description = "Print every action, touch nothing." };
        var rResume = new Option<bool>("--resume") { Description = "Skip stages recorded in release-state-<version>.json (submit re-runs)." };
        var rAllowDirty = new Option<bool>("--allow-dirty") { Description = "Ship from a modified tree." };
        var rCleanupOnFail = new Option<bool>("--cleanup-on-fail") { Description = "Delete uncommitted submission after errors." };
        var rBuildTimeout = new Option<int>("--build-timeout-sec") { Description = "Per-arch build timeout (default: 1800)." };
        var rPollTimeout = new Option<int>("--poll-timeout-sec") { Description = "Certification poll timeout (default: 1800)." };
        var rWackTimeout = new Option<int>("--wack-timeout-sec") { Description = "WACK timeout (default: 1200)." };
        var rStage = new Option<string[]>("--stage") { Description = "Run only these stages (0-7 or names), repeatable." };
        var rListStages = new Option<bool>("--list-stages") { Description = "Print the stage graph and exit." };
        var rCheck = new Option<bool>("--check") { Description = "Read-only pre-submit gate check (exit 0 when ready, nonzero with diagnostics otherwise)." };
        relStore.Options.Add(rPublisher);
        relStore.Options.Add(rAppId);
        relStore.Options.Add(rTenant);
        relStore.Options.Add(rClient);
        relStore.Options.Add(rSecret);
        relStore.Options.Add(rPublishMode);
        relStore.Options.Add(rSubmitter);
        relStore.Options.Add(rDescription);
        relStore.Options.Add(rShotsDir);
        relStore.Options.Add(rReleaseNotes);
        relStore.Options.Add(rCertNotes);
        relStore.Options.Add(rPackageDir);
        relStore.Options.Add(rSkipTests);
        relStore.Options.Add(rSkipBuild);
        relStore.Options.Add(rRequireShots);
        relStore.Options.Add(rSkipShots);
        relStore.Options.Add(rSkipWack);
        relStore.Options.Add(rCertified);
        relStore.Options.Add(rRehearse);
        relStore.Options.Add(rListingOnly);
        relStore.Options.Add(rSkipSubmit);
        relStore.Options.Add(rDryRun);
        relStore.Options.Add(rResume);
        relStore.Options.Add(rAllowDirty);
        relStore.Options.Add(rCleanupOnFail);
        relStore.Options.Add(rBuildTimeout);
        relStore.Options.Add(rPollTimeout);
        relStore.Options.Add(rWackTimeout);
        relStore.Options.Add(rStage);
        relStore.Options.Add(rListStages);
        relStore.Options.Add(rCheck);
        release.Subcommands.Add(relStore);
        relStore.SetAction((ParseResult pr) => RunReleaseStore(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(rPublisher) ?? string.Empty,
            pr.GetValue(rAppId) ?? string.Empty,
            pr.GetValue(rTenant) ?? string.Empty,
            pr.GetValue(rClient) ?? string.Empty,
            pr.GetValue(rSecret) ?? string.Empty,
            pr.GetValue(rPublishMode) ?? "Manual",
            pr.GetValue(rSubmitter) ?? "Api",
            pr.GetValue(rDescription) ?? string.Empty,
            pr.GetValue(rShotsDir) ?? string.Empty,
            pr.GetValue(rReleaseNotes) ?? string.Empty,
            pr.GetValue(rCertNotes) ?? string.Empty,
            pr.GetValue(rPackageDir) ?? string.Empty,
            pr.GetValue(rSkipTests),
            pr.GetValue(rSkipBuild),
            pr.GetValue(rRequireShots),
            pr.GetValue(rSkipShots),
            pr.GetValue(rSkipWack),
            pr.GetValue(rCertified),
            pr.GetValue(rRehearse),
            pr.GetValue(rListingOnly),
            pr.GetValue(rSkipSubmit),
            pr.GetValue(rDryRun),
            pr.GetValue(rResume),
            pr.GetValue(rAllowDirty),
            pr.GetValue(rCleanupOnFail),
            pr.GetValue(rBuildTimeout),
            pr.GetValue(rPollTimeout),
            pr.GetValue(rWackTimeout),
            pr.GetValue(rStage) ?? [],
            pr.GetValue(rListStages),
            pr.GetValue(rCheck)));
    }
}
