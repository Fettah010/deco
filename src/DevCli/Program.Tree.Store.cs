// Command-tree builders extracted from Main (Program.cs).
// Each Add* method registers one domain's commands on the root;
// handlers themselves live in the Program.<Domain>.cs files.
using System.CommandLine;
using DevCli.Core;

static partial class Program
{
    private static void AddStoreCommands(RootCommand root, GlobalOptions globals)
    {
        var store = new Command("store", "Microsoft Store listing, screenshot and evidence workflows.");
        root.Subcommands.Add(store);
        var localeOption = new Option<string[]>("--locale")
        {
            Description = "Expected locales, repeatable (default: en-US es-ES fr-FR). First is the reference.",
        };
        var stVersion = new Option<string>("--version") { Description = "Release version (default: csproj InformationalVersion)." };
        var stCandidate = new Option<string>("--candidate") { Description = "Screenshot candidate dir (default: <repo>/Releases/Store/<version>)." };
        var stConfig = new Option<string>("--configuration") { Description = "Debug|Release (default: Release)." };

        var listings = new Command("listings", "Validate Store/ListingSource (words, translations, approval). E.g. deco store listings --preview");
        var lSource = new Option<string>("--source") { Description = "ListingSource dir (default: manifest paths.listingSourceDir or <repo>/Store/ListingSource)." };
        var lPreview = new Option<bool>("--preview") { Description = "Inspect drafts (allow unapproved)." };
        var lRequireApproval = new Option<bool>("--require-approval") { Description = "Fail when not approved (default without --preview)." };
        var lGrammarCheck = new Option<bool>("--grammar-check") { Description = "Check listing copy via LanguageTool public API (free, no key)." };
        listings.Options.Add(lSource);
        listings.Options.Add(stVersion);
        listings.Options.Add(localeOption);
        listings.Options.Add(lPreview);
        listings.Options.Add(lRequireApproval);
        listings.Options.Add(lGrammarCheck);
        store.Subcommands.Add(listings);
        listings.SetAction((ParseResult pr) => RunStoreListings(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(lSource) ?? string.Empty,
            pr.GetValue(stVersion) ?? string.Empty,
            pr.GetValue(localeOption) ?? [],
            pr.GetValue(lPreview),
            pr.GetValue(lRequireApproval),
            pr.GetValue(lGrammarCheck)));

        var shots = new Command("shots", "Validate (or create) the screenshot manifest. E.g. deco store shots --require-approval");
        var sRequireApproval = new Option<bool>("--require-approval") { Description = "Require review/approval.json." };
        var sNewManifest = new Option<bool>("--new-manifest") { Description = "Build screenshot-manifest.json from screenshots/ (capture step)." };
        shots.Options.Add(stCandidate);
        shots.Options.Add(stVersion);
        shots.Options.Add(stConfig);
        shots.Options.Add(localeOption);
        shots.Options.Add(sRequireApproval);
        shots.Options.Add(sNewManifest);
        store.Subcommands.Add(shots);
        shots.SetAction((ParseResult pr) => RunStoreShots(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(stCandidate) ?? string.Empty,
            pr.GetValue(stVersion) ?? string.Empty,
            pr.GetValue(stConfig) ?? "Release",
            pr.GetValue(localeOption) ?? [],
            pr.GetValue(sRequireApproval),
            pr.GetValue(sNewManifest)));

        var approve = new Command("approve", "Record a human approval receipt. E.g. deco store approve --reviewer ana");
        var aReviewer = new Option<string>("--reviewer") { Description = "Reviewer identity (required, max 120 chars)." };
        approve.Options.Add(aReviewer);
        approve.Options.Add(stCandidate);
        approve.Options.Add(stVersion);
        approve.Options.Add(stConfig);
        approve.Options.Add(localeOption);
        store.Subcommands.Add(approve);
        approve.SetAction((ParseResult pr) => RunStoreApprove(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(aReviewer) ?? string.Empty,
            pr.GetValue(stCandidate) ?? string.Empty,
            pr.GetValue(stVersion) ?? string.Empty,
            pr.GetValue(stConfig) ?? "Release",
            pr.GetValue(localeOption) ?? []));

        var evidence = new Command("evidence", "Assemble the release-evidence bundle. E.g. deco store evidence --dry-run");
        var eManifest = new Option<string>("--release-manifest") { Description = "release-manifest-*.json (default: Releases/Msix/release-manifest-<Version>.json)." };
        var eOutput = new Option<string>("--output") { Description = "Output dir, must be inside Releases/StoreEvidence (default there)." };
        var eListingVersion = new Option<string>("--listing-version") { Description = "Listing source version (default: release version)." };
        var eWack = new Option<string>("--wack-status") { Description = "passed|failed|skipped|not-run (default: not-run)." };
        var eWackReason = new Option<string>("--wack-reason") { Description = "WACK status reason." };
        var eUi = new Option<string>("--ui-status") { Description = "passed|failed|skipped|not-run (default: not-run)." };
        var eUiReason = new Option<string>("--ui-reason") { Description = "UI smoke status reason." };
        var eClean = new Option<bool>("--clean") { Description = "Remove a pre-existing output dir." };
        var eDryRun = new Option<bool>("--dry-run") { Description = "Validate inputs, assemble nothing." };
        evidence.Options.Add(eManifest);
        evidence.Options.Add(eOutput);
        evidence.Options.Add(stCandidate);
        evidence.Options.Add(eListingVersion);
        evidence.Options.Add(eWack);
        evidence.Options.Add(eWackReason);
        evidence.Options.Add(eUi);
        evidence.Options.Add(eUiReason);
        evidence.Options.Add(eClean);
        evidence.Options.Add(eDryRun);
        store.Subcommands.Add(evidence);
        evidence.SetAction((ParseResult pr) => RunStoreEvidence(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(eManifest) ?? string.Empty,
            pr.GetValue(eOutput) ?? string.Empty,
            pr.GetValue(stCandidate) ?? string.Empty,
            pr.GetValue(eListingVersion) ?? string.Empty,
            pr.GetValue(eWack) ?? "not-run",
            pr.GetValue(eWackReason) ?? string.Empty,
            pr.GetValue(eUi) ?? "not-run",
            pr.GetValue(eUiReason) ?? string.Empty,
            pr.GetValue(eClean),
            pr.GetValue(eDryRun)));

        var review = new Command("review", "Build the read-only review gallery (index.html + index.json). E.g. deco store review --version 0.8.0-beta");
        var rVersion = new Option<string>("--version") { Description = "Release version (default: csproj InformationalVersion)." };
        var rCandidate = new Option<string>("--candidate") { Description = "Screenshot candidate dir (default: <repo>/Releases/Store/<version>)." };
        review.Options.Add(rVersion);
        review.Options.Add(rCandidate);
        store.Subcommands.Add(review);
        review.SetAction((ParseResult pr) => RunStoreReview(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(rVersion) ?? string.Empty,
            pr.GetValue(rCandidate) ?? string.Empty));

        var plan = new Command("plan", "Build the offline submission contract (payload + ZIP + plan JSON). E.g. deco store plan --snapshot sub.json --bundle App.msixbundle --dry-run");
        var pSnapshot = new Option<string>("--snapshot") { Description = "Partner Center submission snapshot JSON (required)." };
        var pBundle = new Option<string>("--bundle") { Description = "Package bundle path (required)." };
        var pCandidate = new Option<string>("--candidate") { Description = "Screenshot candidate dir (default: <repo>/Releases/Store/<version>)." };
        var pVersion = new Option<string>("--version") { Description = "Release version (default: csproj InformationalVersion)." };
        var pConfig = new Option<string>("--configuration") { Description = "Debug|Release (default: Release)." };
        var pDryRun = new Option<bool>("--dry-run") { Description = "Validate only, write nothing." };
        plan.Options.Add(pSnapshot);
        plan.Options.Add(pBundle);
        plan.Options.Add(pCandidate);
        plan.Options.Add(pVersion);
        plan.Options.Add(pConfig);
        plan.Options.Add(localeOption);
        plan.Options.Add(pDryRun);
        store.Subcommands.Add(plan);
        plan.SetAction((ParseResult pr) => RunStorePlan(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(pSnapshot) ?? string.Empty,
            pr.GetValue(pBundle) ?? string.Empty,
            pr.GetValue(pCandidate) ?? string.Empty,
            pr.GetValue(pVersion) ?? string.Empty,
            pr.GetValue(pConfig) ?? "Release",
            pr.GetValue(localeOption) ?? [],
            pr.GetValue(pDryRun)));

        var submit = new Command("submit", "Submit a .msixupload via the Partner Center API (create, upload, commit, poll). E.g. deco store submit --dry-run");
        var sMsixUpload = new Option<string>("--msixupload") { Description = "Package path (default: newest Releases/Msix/*.msixupload)." };
        var sAppId = new Option<string>("--app-id") { Description = "Store Product ID (default: manifest storeAppId or DECO_STORE_APP_ID)." };
        var sTenant = new Option<string>("--tenant-id") { Description = "Entra tenant ID." };
        var sClient = new Option<string>("--client-id") { Description = "Entra app client ID." };
        var sSecret = new Option<string>("--client-secret") { Description = "Entra app secret (never logged)." };
        var sPublishMode = new Option<string>("--publish-mode") { Description = "Immediate|Manual (default: Immediate)." };
        var sCertNotes = new Option<string>("--cert-notes") { Description = "Notes for certification." };
        var sWait = new Option<bool>("--wait") { Description = "Poll until Published instead of returning after commit." };
        var sPollTimeout = new Option<int>("--poll-timeout-sec") { Description = "Status poll timeout (default: 1200)." };
        var subDryRun = new Option<bool>("--dry-run") { Description = "Validate inputs, call nothing." };
        submit.Options.Add(sMsixUpload);
        submit.Options.Add(sAppId);
        submit.Options.Add(sTenant);
        submit.Options.Add(sClient);
        submit.Options.Add(sSecret);
        submit.Options.Add(sPublishMode);
        submit.Options.Add(sCertNotes);
        submit.Options.Add(sWait);
        submit.Options.Add(sPollTimeout);
        submit.Options.Add(subDryRun);
        store.Subcommands.Add(submit);
        submit.SetAction((ParseResult pr) => RunStoreSubmit(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(sMsixUpload) ?? string.Empty,
            pr.GetValue(sAppId) ?? string.Empty,
            pr.GetValue(sTenant) ?? string.Empty,
            pr.GetValue(sClient) ?? string.Empty,
            pr.GetValue(sSecret) ?? string.Empty,
            pr.GetValue(sPublishMode) ?? "Immediate",
            pr.GetValue(sCertNotes) ?? string.Empty,
            pr.GetValue(sWait),
            pr.GetValue(sPollTimeout),
            pr.GetValue(subDryRun)));

        var portalAuth = new Command("portal-auth", "Partner Center login session (persistent profile + DPAPI API cache). E.g. deco store portal-auth --status");
        portalAuth.Aliases.Add("login");
        var paProfile = new Option<string>("--profile-dir") { Description = "Browser profile dir (default: %LocalAppData%/<App>/portal-profile)." };
        var paStatus = new Option<bool>("--status") { Description = "Check cached headless auth and legacy browser profile status without opening a browser." };
        var paLogout = new Option<bool>("--logout") { Description = "Wipe the profile and DPAPI auth cache (log out). Your own Edge windows are never touched." };
        var paDryRun = new Option<bool>("--dry-run") { Description = "Print the plan, change nothing." };
        var paTimeout = new Option<int>("--login-timeout-sec") { Description = "Manual-login wait (default: 600)." };
        portalAuth.Options.Add(paProfile);
        portalAuth.Options.Add(paStatus);
        portalAuth.Options.Add(paLogout);
        portalAuth.Options.Add(paDryRun);
        portalAuth.Options.Add(paTimeout);
        store.Subcommands.Add(portalAuth);
        portalAuth.SetAction((ParseResult pr) => RunPortalAuth(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(paProfile) ?? string.Empty,
            pr.GetValue(paStatus),
            pr.GetValue(paLogout),
            pr.GetValue(paDryRun),
            pr.GetValue(paTimeout)));

        var portalSetup = new Command("portal-setup", "Install or verify CloakBrowser and Playwright browser dependencies. E.g. deco store portal-setup");
        var psProfile = new Option<string>("--profile-dir") { Description = "Browser profile dir (default: %LocalAppData%/<App>/portal-profile)." };
        var psDryRun = new Option<bool>("--dry-run") { Description = "Print what would be checked/installed without downloading." };
        portalSetup.Options.Add(psProfile);
        portalSetup.Options.Add(psDryRun);
        store.Subcommands.Add(portalSetup);
        portalSetup.SetAction((ParseResult pr) => RunPortalSetup(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(psProfile) ?? string.Empty,
            pr.GetValue(psDryRun)));

        var portal = new Command("portal", "Checkpointed Partner Center submission driver (headless-first, auto-auth, smart session saving). E.g. deco store portal --dry-run");
        var ptUpload = new Option<string>("--upload") { Description = "Package path (default: newest Releases/Msix/*.msixupload)." };
        var ptDescription = new Option<string>("--description") { Description = "Description override FILE (en-US only)." };
        var ptShots = new Option<string>("--shots") { Description = "Screenshots dir or matrix root (siblings auto-discovered)." };
        var ptNotes = new Option<string>("--release-notes") { Description = "Release-notes text override (en-US only)." };
        var ptPublishMode = new Option<string>("--publish-mode") { Description = "Immediate|Manual (default: Manual)." };
        var ptStoreId = StoreIdOption("Store Product ID (required).");
        var ptProfile = new Option<string>("--profile") { Description = "Browser profile dir (default: %LocalAppData%/<App>/portal-profile)." };
        var ptVersion = new Option<string>("--version") { Description = "Listing version (default: csproj InformationalVersion)." };
        var ptListingSource = new Option<string>("--listing-source") { Description = "ListingSource dir (default: manifest paths.listingSourceDir or <repo>/Store/ListingSource)." };
        var ptAutoConfirm = new Option<bool>("--auto-confirm") { Description = "Auto-confirm all checkpoints, including final review (pair with --stop-before-submit to inspect first)." };
        var ptHeaded = HeadedOption();
        var ptNoLoginAssist = NoLoginAssistOption();
        var ptSkipShots = new Option<bool>("--skip-shots") { Description = "Do not upload listing images." };
        var ptSkipPackages = new Option<bool>("--skip-packages") { Description = "Do not upload the package (draft must have staged packages)." };
        var ptCertified = new Option<bool>("--certified-confirmed") { Description = "Confirm 'certified' wording cross-check done." };
        var ptLoginTimeout = new Option<int>("--login-timeout") { Description = "Manual sign-in wait seconds (default: 600)." };
        var ptProgress = new Option<string>("--progress-json") { Description = "JSONL progress file (default: temp)." };
        var ptEngine = EngineOption();
        var ptSubmissionId = SubmissionIdOption("Resume an existing PendingCommit submission ID.");
        var ptLocales = new Option<string>("--locales") { Description = "Comma-separated locale subset to process (default: project locales)." };
        var ptStopBeforeSubmit = new Option<bool>("--stop-before-submit") { Description = "Save and verify draft, then stop before clicking Submit." };
        var ptSkipMatchingLocales = new Option<bool>("--skip-matching-locales") { Description = "Skip locales whose remote API baseline already matches local content." };
        var ptDryRun = new Option<bool>("--dry-run") { Description = "Preflight only, no browser." };
        var ptSelfTest = new Option<bool>("--self-test") { Description = "Engine self-test on local fixtures (no Partner Center contact)." };
        portal.Options.Add(ptUpload);
        portal.Options.Add(ptDescription);
        portal.Options.Add(ptShots);
        portal.Options.Add(ptNotes);
        portal.Options.Add(ptPublishMode);
        portal.Options.Add(ptStoreId);
        portal.Options.Add(ptProfile);
        portal.Options.Add(ptVersion);
        portal.Options.Add(ptListingSource);
        portal.Options.Add(ptAutoConfirm);
        portal.Options.Add(ptHeaded);
        portal.Options.Add(ptNoLoginAssist);
        portal.Options.Add(ptSkipShots);
        portal.Options.Add(ptSkipPackages);
        portal.Options.Add(ptCertified);
        portal.Options.Add(ptLoginTimeout);
        portal.Options.Add(ptProgress);
        portal.Options.Add(ptEngine);
        portal.Options.Add(ptSubmissionId);
        portal.Options.Add(ptLocales);
        portal.Options.Add(ptStopBeforeSubmit);
        portal.Options.Add(ptSkipMatchingLocales);
        portal.Options.Add(ptDryRun);
        portal.Options.Add(ptSelfTest);
        store.Subcommands.Add(portal);
        portal.SetAction((ParseResult pr) => RunStorePortal(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(ptUpload) ?? string.Empty,
            pr.GetValue(ptDescription) ?? string.Empty,
            pr.GetValue(ptShots) ?? string.Empty,
            pr.GetValue(ptNotes) ?? string.Empty,
            pr.GetValue(ptPublishMode) ?? "Manual",
            pr.GetValue(ptStoreId) ?? string.Empty,
            pr.GetValue(ptProfile) ?? string.Empty,
            pr.GetValue(ptVersion) ?? string.Empty,
            pr.GetValue(ptListingSource) ?? string.Empty,
            pr.GetValue(ptAutoConfirm),
            pr.GetValue(ptHeaded),
            pr.GetValue(ptNoLoginAssist),
            pr.GetValue(ptSkipShots),
            pr.GetValue(ptSkipPackages),
            pr.GetValue(ptCertified),
            pr.GetValue(ptLoginTimeout),
            pr.GetValue(ptProgress) ?? string.Empty,
            pr.GetValue(ptEngine) ?? "auto",
            pr.GetValue(ptSubmissionId) ?? string.Empty,
            pr.GetValue(ptLocales) ?? string.Empty,
            pr.GetValue(ptStopBeforeSubmit),
            pr.GetValue(ptSkipMatchingLocales),
            pr.GetValue(ptDryRun),
            pr.GetValue(ptSelfTest)));

        var portalPrice = new Command("portal-price", "Partner Center base-price driver (CloakBrowser/Playwright, step screenshots; default is read-only diagnose). E.g. deco store portal-price --store-id 9ABCDEF12345 --submission-id 123 --currency \"EUR - France\" --price \"€ 2.99\" --apply");
        var ppStoreId = StoreIdOption("Store Product ID (required).");
        var ppSubmission = SubmissionIdOption("Pending submission ID (required; from the portal URL or cert-watch).");
        var ppCurrency = new Option<string>("--currency") { Description = "Base-price currency label (e.g. \"EUR - France\"). Required for --apply." };
        var ppPrice = new Option<string>("--price") { Description = "Base retail price label (e.g. \"€ 2.99\"). Required for --apply; never guessed." };
        var ppProfile = new Option<string>("--profile-dir") { Description = "Browser profile dir (default: %LocalAppData%/<App>/portal-profile)." };
        var ppApply = new Option<bool>("--apply") { Description = "Set currency + price, Save, and read-back verify. Without it: read-only diagnose." };
        var ppSubmit = new Option<bool>("--submit") { Description = "Submit for certification in the portal after verified pricing (requires --apply). Starts certification." };
        var ppAllowFree = new Option<bool>("--allow-free") { Description = "Allow setting a Free-shaped price (refused by default)." };
        var ppAutoConfirm = new Option<bool>("--auto-confirm") { Description = "Auto-confirm the apply/commit checkpoints." };
        var ppHeaded = HeadedOption();
        var ppNoLoginAssist = NoLoginAssistOption();
        var ppLoginTimeout = new Option<int>("--login-timeout-sec") { Description = "Manual sign-in wait seconds (default: 600)." };
        var ppRunDir = new Option<string>("--run-dir") { Description = "Step screenshots + manifest dir (default: temp)." };
        var ppEngine = EngineOption();
        var ppDryRun = new Option<bool>("--dry-run") { Description = "Print the plan, change nothing (no browser)." };
        var ppSelfTest = new Option<bool>("--self-test") { Description = "Behavioral fixture E2E on local pages (no Partner Center contact)." };
        portalPrice.Options.Add(ppStoreId);
        portalPrice.Options.Add(ppSubmission);
        portalPrice.Options.Add(ppCurrency);
        portalPrice.Options.Add(ppPrice);
        portalPrice.Options.Add(ppProfile);
        portalPrice.Options.Add(ppApply);
        portalPrice.Options.Add(ppSubmit);
        portalPrice.Options.Add(ppAllowFree);
        portalPrice.Options.Add(ppAutoConfirm);
        portalPrice.Options.Add(ppHeaded);
        portalPrice.Options.Add(ppNoLoginAssist);
        portalPrice.Options.Add(ppLoginTimeout);
        portalPrice.Options.Add(ppRunDir);
        portalPrice.Options.Add(ppEngine);
        portalPrice.Options.Add(ppDryRun);
        portalPrice.Options.Add(ppSelfTest);
        store.Subcommands.Add(portalPrice);
        portalPrice.SetAction((ParseResult pr) => RunStorePortalPrice(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(ppStoreId) ?? string.Empty,
            pr.GetValue(ppSubmission) ?? string.Empty,
            pr.GetValue(ppCurrency) ?? string.Empty,
            pr.GetValue(ppPrice) ?? string.Empty,
            pr.GetValue(ppProfile) ?? string.Empty,
            pr.GetValue(ppApply),
            pr.GetValue(ppSubmit),
            pr.GetValue(ppAllowFree),
            pr.GetValue(ppAutoConfirm),
            pr.GetValue(ppHeaded),
            pr.GetValue(ppNoLoginAssist),
            pr.GetValue(ppLoginTimeout),
            pr.GetValue(ppRunDir) ?? string.Empty,
            pr.GetValue(ppEngine) ?? "auto",
            pr.GetValue(ppDryRun),
            pr.GetValue(ppSelfTest)));

        var directPrice = new Command("price", "Set Partner Center base currency and retail price directly (interactive if omitted, auto-discovers store/submission IDs). E.g. deco store price --currency \"EUR - France\" --price \"€ 2.99\"");
        var dpStoreId = StoreIdOption();
        var dpSubmission = SubmissionIdOption();
        var dpCurrency = new Option<string>("--currency") { Description = "Currency label or code (prompted interactively if omitted)." };
        var dpPrice = new Option<string>("--price") { Description = "Retail price label or amount (prompted interactively if omitted)." };
        var dpSubmit = new Option<bool>("--submit") { Description = "Submit for certification after verified price save." };
        var dpAllowFree = new Option<bool>("--allow-free") { Description = "Allow setting a Free-shaped price." };
        var dpEngine = EngineOption();
        var dpHeaded = HeadedOption("Force a visible browser window.");
        var dpNoLoginAssist = NoLoginAssistOption("Fail instead of popping a sign-in window.");
        var dpDryRun = new Option<bool>("--dry-run") { Description = "Preview target price and auto-discovered IDs without opening a browser." };
        directPrice.Options.Add(dpStoreId);
        directPrice.Options.Add(dpSubmission);
        directPrice.Options.Add(dpCurrency);
        directPrice.Options.Add(dpPrice);
        directPrice.Options.Add(dpSubmit);
        directPrice.Options.Add(dpAllowFree);
        directPrice.Options.Add(dpEngine);
        directPrice.Options.Add(dpHeaded);
        directPrice.Options.Add(dpNoLoginAssist);
        directPrice.Options.Add(dpDryRun);
        store.Subcommands.Add(directPrice);
        directPrice.SetAction((ParseResult pr) => RunStoreDirectPrice(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(dpStoreId) ?? string.Empty,
            pr.GetValue(dpSubmission) ?? string.Empty,
            pr.GetValue(dpCurrency) ?? string.Empty,
            pr.GetValue(dpPrice) ?? string.Empty,
            pr.GetValue(dpSubmit),
            pr.GetValue(dpAllowFree),
            pr.GetValue(dpEngine) ?? "auto",
            pr.GetValue(dpHeaded),
            pr.GetValue(dpNoLoginAssist),
            pr.GetValue(dpDryRun)));

        var uploadShots = new Command("upload-shots", "Upload ordered screenshots from language-named folders (<folder>/<lang>/01-shot.png) directly to Partner Center. E.g. deco store upload-shots --folder Releases/Store/1.0.2/screenshots");
        uploadShots.Aliases.Add("shots-upload");
        var usFolder = new Option<string>("--folder") { Description = "Screenshots folder containing language subfolders (e.g. en-US/01-home.png) or a single language folder." };
        usFolder.Aliases.Add("--dir");
        var usStoreId = StoreIdOption();
        var usSubmission = SubmissionIdOption();
        var usLocales = new Option<string>("--locales") { Description = "Comma-separated locale subset (default: all discovered language folders)." };
        var usEngine = EngineOption();
        var usHeaded = HeadedOption("Force a visible browser window.");
        var usNoLoginAssist = NoLoginAssistOption("Fail instead of popping a sign-in window.");
        var usLoginTimeout = new Option<int>("--login-timeout") { Description = "Manual sign-in wait seconds (default: 600)." };
        var usProgress = new Option<string>("--progress-json") { Description = "JSONL progress file (default: temp)." };
        var usDryRun = new Option<bool>("--dry-run") { Description = "Validate folder names and numbered image order without opening a browser." };
        uploadShots.Options.Add(usFolder);
        uploadShots.Options.Add(usStoreId);
        uploadShots.Options.Add(usSubmission);
        uploadShots.Options.Add(usLocales);
        uploadShots.Options.Add(usEngine);
        uploadShots.Options.Add(usHeaded);
        uploadShots.Options.Add(usNoLoginAssist);
        uploadShots.Options.Add(usLoginTimeout);
        uploadShots.Options.Add(usProgress);
        uploadShots.Options.Add(usDryRun);
        store.Subcommands.Add(uploadShots);
        uploadShots.SetAction((ParseResult pr) => RunStoreUploadShots(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(usFolder) ?? string.Empty,
            pr.GetValue(usStoreId) ?? string.Empty,
            pr.GetValue(usSubmission) ?? string.Empty,
            pr.GetValue(usLocales) ?? string.Empty,
            pr.GetValue(usEngine) ?? "auto",
            pr.GetValue(usHeaded),
            pr.GetValue(usNoLoginAssist),
            pr.GetValue(usLoginTimeout),
            pr.GetValue(usProgress) ?? string.Empty,
            pr.GetValue(usDryRun)));

        var fillListing = new Command("fill-listing", "Fill Partner Center listing fields (name, description, short description, features, release notes, devStudio) directly or from ListingSource. E.g. deco store fill-listing --locale en-US --short-description \"Fast local PDF tool\"");
        fillListing.Aliases.Add("listing-fill");
        var flStoreId = StoreIdOption();
        var flSubmission = SubmissionIdOption();
        var flLocale = new Option<string>("--locale") { Description = "Target locale(s), comma-separated (default: project locales or en-US)." };
        var flName = new Option<string>("--name") { Description = "Product / app name override." };
        var flDescription = new Option<string>("--description") { Description = "Description text override (or path to .txt file)." };
        var flShortDesc = new Option<string>("--short-description") { Description = "Short description text override." };
        var flFeatures = new Option<string[]>("--feature") { Description = "Product feature bullet (repeatable, up to 20)." };
        var flNotes = new Option<string>("--release-notes") { Description = "Release notes (What's new) text override." };
        var flDevStudio = new Option<string>("--dev-studio") { Description = "Developed by display name (default: manifest devStudio)." };
        var flListingSource = new Option<string>("--listing-source") { Description = "ListingSource dir (default: manifest paths.listingSourceDir)." };
        var flVersion = new Option<string>("--version") { Description = "Listing version for release notes (default: csproj InformationalVersion)." };
        var flEngine = EngineOption();
        var flHeaded = HeadedOption("Force a visible browser window.");
        var flNoLoginAssist = NoLoginAssistOption("Fail instead of popping a sign-in window.");
        var flLoginTimeout = new Option<int>("--login-timeout") { Description = "Manual sign-in wait seconds (default: 600)." };
        var flProgress = new Option<string>("--progress-json") { Description = "JSONL progress file (default: temp)." };
        var flDryRun = new Option<bool>("--dry-run") { Description = "Preview resolved listing fields without opening a browser." };
        fillListing.Options.Add(flStoreId);
        fillListing.Options.Add(flSubmission);
        fillListing.Options.Add(flLocale);
        fillListing.Options.Add(flName);
        fillListing.Options.Add(flDescription);
        fillListing.Options.Add(flShortDesc);
        fillListing.Options.Add(flFeatures);
        fillListing.Options.Add(flNotes);
        fillListing.Options.Add(flDevStudio);
        fillListing.Options.Add(flListingSource);
        fillListing.Options.Add(flVersion);
        fillListing.Options.Add(flEngine);
        fillListing.Options.Add(flHeaded);
        fillListing.Options.Add(flNoLoginAssist);
        fillListing.Options.Add(flLoginTimeout);
        fillListing.Options.Add(flProgress);
        fillListing.Options.Add(flDryRun);
        store.Subcommands.Add(fillListing);
        fillListing.SetAction((ParseResult pr) => RunStoreFillListing(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(flStoreId) ?? string.Empty,
            pr.GetValue(flSubmission) ?? string.Empty,
            pr.GetValue(flLocale) ?? string.Empty,
            pr.GetValue(flName) ?? string.Empty,
            pr.GetValue(flDescription) ?? string.Empty,
            pr.GetValue(flShortDesc) ?? string.Empty,
            pr.GetValue(flFeatures) ?? [],
            pr.GetValue(flNotes) ?? string.Empty,
            pr.GetValue(flDevStudio) ?? string.Empty,
            pr.GetValue(flListingSource) ?? string.Empty,
            pr.GetValue(flVersion) ?? string.Empty,
            pr.GetValue(flEngine) ?? "auto",
            pr.GetValue(flHeaded),
            pr.GetValue(flNoLoginAssist),
            pr.GetValue(flLoginTimeout),
            pr.GetValue(flProgress) ?? string.Empty,
            pr.GetValue(flDryRun)));

        var inspect = new Command("inspect", "Inspect the remote Partner Center submission draft and diff against local sources. E.g. deco store inspect --store-id 9P6W3CDKNPMH --format json");
        var inStoreId = StoreIdOption();
        var inVersion = new Option<string>("--version") { Description = "Listing version for local diff (default: csproj InformationalVersion)." };
        var inListingSource = new Option<string>("--listing-source") { Description = "ListingSource dir (default: manifest paths.listingSourceDir or <repo>/Store/ListingSource)." };
        var inShots = new Option<string>("--shots") { Description = "Screenshots dir or matrix root for local diff." };
        var inEngine = new Option<string>("--engine") { Description = "Transport: auto|api|msstore (default: auto — cached Portal API, else msstore)." };
        var inSubmission = SubmissionIdOption("Target a specific submission ID via the portal API.");
        var inDryRun = new Option<bool>("--dry-run") { Description = "Print the transport/requests that would run without contacting Partner Center." };
        inspect.Options.Add(inStoreId);
        inspect.Options.Add(inVersion);
        inspect.Options.Add(inListingSource);
        inspect.Options.Add(inShots);
        inspect.Options.Add(inEngine);
        inspect.Options.Add(inSubmission);
        inspect.Options.Add(inDryRun);
        store.Subcommands.Add(inspect);
        inspect.SetAction((ParseResult pr) => RunStoreInspect(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(inStoreId) ?? string.Empty,
            pr.GetValue(inVersion) ?? string.Empty,
            pr.GetValue(inListingSource) ?? string.Empty,
            pr.GetValue(inShots) ?? string.Empty,
            pr.GetValue(inEngine) ?? "auto",
            pr.GetValue(inSubmission) ?? string.Empty,
            pr.GetValue(inDryRun)));

        var certWatch = new Command("cert-watch", "Watch Partner Center certification (polls msstore status; --list/--all for multiple apps, hourly task for multi-day waits). E.g. deco store cert-watch --once");
        certWatch.Aliases.Add("certwatch");
        var cwAppId = new Option<string>("--app-id") { Description = "Store Product ID (remembered per project after first use)." };
        var cwTimeout = new Option<int>("--timeout-min") { Description = "Stop watching after N minutes (default: 120)." };
        var cwInterval = new Option<int>("--interval-min") { Description = "Minutes between polls (default: 15, min: 1)." };
        var cwOnce = new Option<bool>("--once") { Description = "Single check, then exit (for tasks and quick peeks)." };
        var cwNotify = new Option<bool>("--notify") { Description = "Banner + state file on terminal state (for scheduled runs)." };
        var cwRegister = new Option<bool>("--register-task") { Description = "Register an hourly per-user task (one bounded pass per hour) and exit." };
        var cwUnregister = new Option<bool>("--unregister-task") { Description = "Remove the hourly task and exit." };
        certWatch.Options.Add(cwAppId);
        certWatch.Options.Add(cwTimeout);
        certWatch.Options.Add(cwInterval);
        certWatch.Options.Add(cwOnce);
        certWatch.Options.Add(cwNotify);
        var cwNoCache = new Option<bool>("--no-cache") { Description = "Skip the instant cached answer, always poll live." };
        var cwList = new Option<bool>("--list") { Description = "List remembered apps with last known state, then exit." };
        var cwAll = new Option<bool>("--all") { Description = "Check every remembered app once (table), then exit." };
        var cwNotifyTopic = new Option<string>("--notify-topic") { Description = "ntfy.sh topic or webhook URL (or DECO_NOTIFY_TOPIC) for terminal certification alerts." };
        certWatch.Options.Add(cwRegister);
        certWatch.Options.Add(cwUnregister);
        certWatch.Options.Add(cwNoCache);
        certWatch.Options.Add(cwList);
        certWatch.Options.Add(cwAll);
        certWatch.Options.Add(cwNotifyTopic);
        store.Subcommands.Add(certWatch);
        certWatch.SetAction((ParseResult pr) => RunStoreCertWatch(
            pr.GetValue(globals.Project),
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(cwAppId) ?? string.Empty,
            pr.GetValue(cwTimeout),
            pr.GetValue(cwInterval),
            pr.GetValue(cwOnce),
            pr.GetValue(cwNotify),
            pr.GetValue(cwRegister),
            pr.GetValue(cwUnregister),
            pr.GetValue(cwNoCache),
            pr.GetValue(cwList),
            pr.GetValue(cwAll),
            pr.GetValue(cwNotifyTopic) ?? string.Empty));

        var pricing = new Command("pricing", "Read or set per-market submission pricing (base tier + MARKET=TIER overrides). E.g. deco store pricing --app-id 9ABCDEF12345 --set FR=Tier1012 --dry-run");
        var pcAppId = new Option<string>("--app-id") { Description = "Store Product ID (required)." };
        var pcSet = new Option<string[]>("--set") { Description = "MARKET=TIER override, repeatable (e.g. FR=Tier1012). Merged, never deletes." };
        var pcBase = new Option<string>("--base-tier") { Description = "Base price tier (owner-confirmed). Needs --allow-pricing-migration on advanced products." };
        var pcAllow = new Option<bool>("--allow-pricing-migration") { Description = "REQUIRED to change the base tier on advanced/per-market products (explicit owner decision)." };
        var pcDryRun = new Option<bool>("--dry-run") { Description = "Print the merged pricing, touch nothing." };
        pricing.Options.Add(pcAppId);
        pricing.Options.Add(pcSet);
        pricing.Options.Add(pcBase);
        pricing.Options.Add(pcAllow);
        pricing.Options.Add(pcDryRun);
        store.Subcommands.Add(pricing);
        pricing.SetAction((ParseResult pr) => RunStorePricing(
            pr.GetValue(globals.Verbosity) ?? "normal",
            pr.GetValue(globals.Format) ?? "table",
            pr.GetValue(globals.NoAnsi),
            pr.GetValue(pcAppId) ?? string.Empty,
            pr.GetValue(pcSet) ?? [],
            pr.GetValue(pcBase) ?? string.Empty,
            pr.GetValue(pcAllow),
            pr.GetValue(pcDryRun)));
    }
}
