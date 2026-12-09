// Command handlers: Store. Shared helpers, types, Main, and the command tree stay in Program.cs.
using System.CommandLine;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;
using Spectre.Console;

static partial class Program
{
    private static string[] DefaultStoreLocales(string[] flag, ProjectContext ctx) =>
        flag.Length > 0 ? flag : ctx.Locales;

    private static string ResolveStoreVersion(ProjectContext ctx, string flag, bool informational)
    {
        if (!string.IsNullOrWhiteSpace(flag))
        {
            return flag.Trim();
        }

        string? v = informational ? ctx.InformationalVersion : ctx.Version;
        if (string.IsNullOrWhiteSpace(v))
        {
            throw new DecoException(
                "Could not resolve a version from the csproj; pass --version explicitly.",
                "store-no-version",
                ExitCodes.UsageOrAuthNeeded);
        }

        return v.Trim();
    }

    private static string ResolveCandidateDir(ProjectContext ctx, string candidate, string version)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return Path.Combine(ctx.StoreDir, version);
        }

        return Path.IsPathRooted(candidate) ? candidate : Path.Combine(ctx.RepoRoot, candidate);
    }

    private static StoreListingBundle.Bundle LoadStoreBundle(ProjectContext ctx, string source, string version, string[] locales, bool allowDraft)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            source = ctx.ListingSourceDir;
        }

        return StoreListingBundle.Load(source, version, ctx.RepoRoot, locales, allowDraft);
    }

    private static (StoreShots.ShotPlan Plan, string PlanSha) LoadShotPlan(ProjectContext ctx, string[] locales)
    {
        string planPath = Path.Combine(ctx.ListingSourceDir, "ScreenshotPlan.json");
        return (StoreShots.LoadPlan(planPath, locales), StoreJson.Sha256File(planPath));
    }

    private static ShotProvenance GatherShotProvenance(
        IProcessRunner runner, ProjectContext ctx, string version, string configuration, string[] locales)
    {
        (StoreShots.ShotPlan plan, string planSha) = LoadShotPlan(ctx, locales);

        if (!string.IsNullOrWhiteSpace(ctx.InformationalVersion)
            && ctx.InformationalVersion.Trim() != version)
        {
            throw new DecoException(
                $"Screenshot version '{version}' does not match csproj InformationalVersion '{ctx.InformationalVersion}'.",
                "shots-version");
        }

        string GitOut(string exe, List<string> args)
        {
            ProcessResult r = runner.RunAsync(exe, args, ctx.RepoRoot, TimeSpan.FromSeconds(60))
                .GetAwaiter().GetResult();
            if (r.ExitCode != 0)
            {
                throw new DecoException($"Could not resolve git provenance ({exe} {string.Join(" ", args)}).", "shots-git");
            }

            return r.StdOut;
        }

        string commit = GitOut("git", ["rev-parse", "HEAD"]).Trim();
        if (string.IsNullOrWhiteSpace(commit))
        {
            throw new DecoException("Could not resolve the current Git commit for screenshot provenance.", "shots-git");
        }

        string[] status = GitOut("git", ["status", "--porcelain", "--untracked-files=all"])
            .Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => StoreShots.IsProvenanceRelevantPath(StoreShots.ExtractPorcelainPath(l)))
            .ToArray();
        string[] dirtyTracked = GitOut("git", ["diff", "--name-only", "HEAD"])
            .Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(StoreShots.IsProvenanceRelevantPath)
            .ToArray();
        string trackedDiff = dirtyTracked.Length == 0
            ? string.Empty
            : GitOut("git", ["diff", "--binary", "HEAD", "--", .. dirtyTracked]);
        string[] untracked = GitOut("git", ["ls-files", "--others", "--exclude-standard"])
            .Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(StoreShots.IsProvenanceRelevantPath)
            .ToArray();
        var untrackedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string rel in untracked)
        {
            string full = Path.Combine(ctx.RepoRoot, rel);
            if (File.Exists(full))
            {
                untrackedHashes[rel] = StoreJson.Sha256File(full);
            }
        }

        string trackedSha = StoreJson.Sha256Text(trackedDiff);
        string statusSha = StoreJson.CanonicalWriter.Write(w =>
        {
            w.BeginObject();
            w.PropertyName("status");
            w.BeginArray();
            foreach (string s in status)
            {
                w.Value(s);
            }

            w.EndArray();
            w.PropertyName("trackedDiffSha256"); w.Value(trackedSha);
            w.PropertyName("untrackedFileHashes");
            w.BeginObject();
            foreach ((string k, string v) in untrackedHashes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                w.PropertyName(k); w.Value(v);
            }

            w.EndObject();
            w.EndObject();
        });
        statusSha = StoreJson.Sha256Text(statusSha);

        string binDir = Path.Combine(ctx.RepoRoot, "bin");
        string? binaryPath = Directory.Exists(binDir)
            ? Directory.GetFiles(binDir, ctx.AppId + ".exe", SearchOption.AllDirectories)
                .Where(p => p.Contains(configuration, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault()
            : null;
        string? binarySha = null;
        string? productVersion = null;
        if (binaryPath is not null)
        {
            binarySha = StoreJson.Sha256File(binaryPath);
            productVersion = FileVersionInfo.GetVersionInfo(binaryPath).ProductVersion;
            if (string.IsNullOrWhiteSpace(productVersion)
                || !productVersion.StartsWith(version + "+", StringComparison.OrdinalIgnoreCase)
                || !productVersion.Contains(commit, StringComparison.OrdinalIgnoreCase))
            {
                throw new DecoException(
                    $"The {configuration} app binary does not identify candidate version '{version}' and commit '{commit}'.",
                    "shots-binary");
            }
        }

        string harnessPath = Path.Combine(ctx.RepoRoot, "Tests", "UI", "StoreShotsTests.cs");
        string? harnessSha = File.Exists(harnessPath) ? StoreJson.Sha256File(harnessPath) : null;

        var listingHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string locale in locales)
        {
            string listingPath = Path.Combine(ctx.ListingSourceDir, locale, "listing.json");
            if (!File.Exists(listingPath))
            {
                throw new DecoException($"Localized listing source is missing for screenshot review: {listingPath}", "shots-listing");
            }

            listingHashes[locale] = StoreJson.Sha256File(listingPath);
        }

        string? binaryRel = binaryPath is null ? null
            : Path.GetRelativePath(ctx.RepoRoot, binaryPath).Replace('\\', '/');
        var provenance = new StoreShots.Provenance(
            commit, status.Length > 0, statusSha, binaryRel, binarySha, productVersion, harnessSha, listingHashes);
        return new ShotProvenance(provenance, planSha, plan);
    }

    private static int RunStoreListings(string? project, string verbosity, string format, bool noAnsi,
        string source, string version, string[] locales, bool preview, bool requireApproval, bool grammarCheck = false)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();

        ProjectContext ctx;
        StoreListingBundle.Bundle bundle;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
            locales = DefaultStoreLocales(locales, ctx);
            version = ResolveStoreVersion(ctx, version, informational: true);
            bundle = LoadStoreBundle(ctx, source, version, locales, allowDraft: preview);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        foreach (string loc in StoreListingBundle.FindEmbeddedReleaseNotes(bundle.Locales))
        {
            if (format != "json")
            {
                DevCli.Commands.CliConsole.Warn($"{loc} description embeds a versioned 'New in X' note; release notes belong in whatsNew, not the description.", noAnsi);
            }
        }

        var grammarIssues = new List<ListingGrammarCheck.GrammarIssue>();
        if (grammarCheck)
        {
            var lt = new LanguageToolClient();
            foreach (StoreListingBundle.LocaleEntry entry in bundle.Locales)
            {
                try
                {
                    string desc = Str(entry.Listing, "description");
                    string shrt = Str(entry.Listing, "shortDescription");
                    string wn = Str(entry.ReleaseNotes, "whatsNew");
                    grammarIssues.AddRange(lt.CheckTextAsync(desc, entry.Locale, "description").GetAwaiter().GetResult());
                    grammarIssues.AddRange(lt.CheckTextAsync(shrt, entry.Locale, "shortDescription").GetAwaiter().GetResult());
                    grammarIssues.AddRange(lt.CheckTextAsync(wn, entry.Locale, "whatsNew").GetAwaiter().GetResult());
                }
                catch (Exception ex)
                {
                    if (format != "json")
                    {
                        DevCli.Commands.CliConsole.Warn($"Grammar check skipped for {entry.Locale}: {ex.Message}", noAnsi);
                    }
                }
            }
        }

        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "store listings",
                requestedVersion = version,
                approved = bundle.IsApproved,
                issues = bundle.ReviewIssues,
                grammarIssues = grammarCheck ? grammarIssues : null,
                locales = bundle.Locales.Select(l => new
                {
                    locale = l.Locale,
                    product = l.Listing.TryGetProperty("productName", out var pn) ? pn.GetString() : null,
                    reviewStatus = l.Listing.TryGetProperty("reviewStatus", out var rs) ? rs.GetString() : null,
                }).ToArray(),
            });
            if (requireApproval && !bundle.IsApproved)
            {
                return ExitCodes.Error;
            }

            return ExitCodes.Success;
        }

        foreach (StoreListingBundle.LocaleEntry entry in bundle.Locales)
        {
            string listingStatus = StatusOf(entry.Listing) == "approved" && StatusOf(entry.ReleaseNotes) == "approved"
                ? "APPROVED" : "DRAFT - REVIEW REQUIRED";
            DevCli.Commands.CliConsole.Rule($"{entry.Locale} | {version} | {listingStatus}", noAnsi);
            Console.WriteLine($"Product: {Str(entry.Listing, "productName")}");
            Console.WriteLine($"Short description: {Str(entry.Listing, "shortDescription")}");
            Console.WriteLine("Description:");
            Console.WriteLine(Str(entry.Listing, "description"));
            Console.WriteLine("Product features:");
            if (entry.Listing.TryGetProperty("productFeatures", out var features))
            {
                foreach (var f in features.EnumerateArray())
                {
                    Console.WriteLine($"- [{Str(f, "id")}] {Str(f, "text")}");
                }
            }

            string whatsNew = Str(entry.ReleaseNotes, "whatsNew");
            Console.WriteLine(string.IsNullOrWhiteSpace(whatsNew) ? "What's new: (not provided)" : $"What's new: {whatsNew}");
            Console.WriteLine(string.Empty);
        }

        if (grammarCheck && format != "json")
        {
            if (grammarIssues.Count == 0)
            {
                DevCli.Commands.CliConsole.Success("LanguageTool grammar check: 0 issues found.", noAnsi);
            }
            else
            {
                DevCli.Commands.CliConsole.Warn($"LanguageTool grammar check: {grammarIssues.Count} suggestion(s):", noAnsi);
                foreach (var g in grammarIssues.Take(15))
                {
                    string reps = g.Replacements.Count > 0 ? $" (try: {string.Join(", ", g.Replacements)})" : string.Empty;
                    Console.WriteLine($"  [{g.Locale}/{g.Field}] {g.Message}{reps}");
                }
            }
        }

        if (!bundle.IsApproved)
        {
            if (requireApproval)
            {
                Console.Error.WriteLine($"Error: Listing source is not approved for submission. {string.Join(" ", bundle.ReviewIssues)}");
                return ExitCodes.Error;
            }

            DevCli.Commands.CliConsole.Warn($"Draft preview only; not approved for submission. {string.Join(" ", bundle.ReviewIssues)}", noAnsi);
        }
        else if (preview)
        {
            DevCli.Commands.CliConsole.Warn("Preview requested; content is approved, but this command never submits to Partner Center.", noAnsi);
        }
        else
        {
            Console.WriteLine($"Listing source validated for {version}. This command does not submit to Partner Center.");
        }

        return ExitCodes.Success;

        static string Str(System.Text.Json.JsonElement e, string n) =>
            e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        static string StatusOf(System.Text.Json.JsonElement e) => Str(e, "reviewStatus");
    }

    private static int RunStoreShots(string? project, string verbosity, string format, bool noAnsi,
        string candidate, string version, string configuration, string[] locales,
        bool requireApproval, bool newManifest)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (configuration != "Debug" && configuration != "Release")
        {
            Console.Error.WriteLine($"Error: Configuration must be Debug|Release, got '{configuration}'.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        try
        {
            ProjectContext ctx = ProjectDiscovery.Discover(project);
            locales = DefaultStoreLocales(locales, ctx);
            version = ResolveStoreVersion(ctx, version, informational: true);
            candidate = ResolveCandidateDir(ctx, candidate, version);
            IProcessRunner runner = new ProcessRunner();
            ShotProvenance prov = GatherShotProvenance(runner, ctx, version, configuration, locales);

            if (newManifest)
            {
                (_, string sha) = StoreShots.NewManifest(candidate, version, configuration, prov.Plan, prov.PlanSha, prov.Provenance);
                using var manifestDoc = StoreJson.Load(Path.Combine(candidate, "screenshot-manifest.json"), "Screenshot manifest");
                StoreShots.WriteReviewAssets(candidate, manifestDoc.RootElement, prov.Plan.Locales);
                Console.WriteLine($"Screenshot manifest created: {Path.Combine(candidate, "screenshot-manifest.json")} ({sha[..12]})");
            }

            StoreShots.TestedManifest tested = StoreShots.TestManifest(
                candidate, version, configuration, prov.Plan, prov.PlanSha, prov.Provenance, requireApproval);
            int images = tested.Manifest.GetProperty("images").GetArrayLength();
            int localeCount = tested.Manifest.GetProperty("locales").GetArrayLength();
            Console.WriteLine($"Valid screenshot set: {images} images, {localeCount} locales.");
            Console.WriteLine($"Manifest SHA-256: {tested.ManifestSha}");
            Console.WriteLine($"Approval: {(File.Exists(Path.Combine(candidate, "review", "approval.json")) ? "valid" : "pending human review")}");
            foreach (var dup in StoreShots.FindDuplicateImages(tested.Manifest))
            {
                if (format != "json")
                {
                    DevCli.Commands.CliConsole.Warn($"identical screenshots (each page should photograph differently): {string.Join(", ", dup)}", noAnsi);
                }
            }
            Console.WriteLine("This command validates local evidence only; it does not submit to Partner Center.");

            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store shots",
                    candidate,
                    images,
                    locales = localeCount,
                    manifestSha256 = tested.ManifestSha,
                    approvalRequired = requireApproval,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static int RunStoreApprove(string? project, string verbosity, string format, bool noAnsi,
        string reviewer, string candidate, string version, string configuration, string[] locales)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(reviewer))
        {
            Console.Error.WriteLine("Error: --reviewer is required.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        try
        {
            ProjectContext ctx = ProjectDiscovery.Discover(project);
            locales = DefaultStoreLocales(locales, ctx);
            version = ResolveStoreVersion(ctx, version, informational: true);
            candidate = ResolveCandidateDir(ctx, candidate, version);

            string candidateFull = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar);
            string storeRoot = Path.GetFullPath(ctx.StoreDir).TrimEnd(Path.DirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!candidateFull.StartsWith(storeRoot, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(candidateFull) != version)
            {
                throw new DecoException(
                    $"Screenshot approval must target '{Path.Combine(ctx.StoreDir, version)}'.",
                    "shots-approve-path",
                    ExitCodes.UsageOrAuthNeeded);
            }

            IProcessRunner runner = new ProcessRunner();
            ShotProvenance prov = GatherShotProvenance(runner, ctx, version, configuration, locales);
            StoreShots.TestedManifest tested = StoreShots.TestManifest(
                candidateFull, version, configuration, prov.Plan, prov.PlanSha, prov.Provenance, requireApproval: false);
            StoreShots.Approval approval = StoreShots.NewApproval(
                candidateFull, tested, prov.Plan, prov.PlanSha, prov.Provenance.ListingHashes, reviewer);

            Console.WriteLine($"Approval recorded for {approval.ScreenshotCount} screenshots by {approval.ApprovedBy}.");
            Console.WriteLine($"Approval file: {Path.Combine(candidateFull, "review", "approval.json")}");
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store approve",
                    candidate = candidateFull,
                    approvedBy = approval.ApprovedBy,
                    approvedUtc = approval.ApprovedUtc,
                    screenshotCount = approval.ScreenshotCount,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static int RunStoreEvidence(string? project, string verbosity, string format, bool noAnsi,
        string releaseManifest, string output, string candidate, string listingVersion,
        string wackStatus, string wackReason, string uiStatus, string uiReason, bool clean, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();

        try
        {
            ProjectContext ctx = ProjectDiscovery.Discover(project);
            string packageVersion;
            string infoVersion;
            if (string.IsNullOrWhiteSpace(releaseManifest))
            {
                packageVersion = ResolveStoreVersion(ctx, "", informational: false);
                infoVersion = ResolveStoreVersion(ctx, "", informational: true);
                releaseManifest = Path.Combine(ctx.MsixDir, $"release-manifest-{packageVersion}.json");
            }
            else
            {
                using var probe = StoreJson.Load(releaseManifest, "Release manifest");
                packageVersion = probe.RootElement.TryGetProperty("version", out var pv) && pv.ValueKind == System.Text.Json.JsonValueKind.String
                    ? pv.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(packageVersion))
                {
                    throw new DecoException("Release manifest has no version.", "store-release-manifest");
                }

                infoVersion = ctx.InformationalVersion ?? packageVersion;
            }

            if (!File.Exists(releaseManifest))
            {
                throw new DecoException($"Release manifest not found: {releaseManifest}", "store-release-manifest");
            }

            using var relDoc = StoreJson.Load(releaseManifest, "Release manifest");
            string relVersion = relDoc.RootElement.TryGetProperty("version", out var rv) && rv.ValueKind == System.Text.Json.JsonValueKind.String
                ? rv.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(listingVersion))
            {
                listingVersion = relVersion == packageVersion ? infoVersion : relVersion;
            }

            if (string.IsNullOrWhiteSpace(output))
            {
                output = Path.Combine(ctx.RepoRoot, "Releases", "StoreEvidence", relVersion);
            }
            else if (!Path.IsPathRooted(output))
            {
                output = Path.Combine(ctx.RepoRoot, output);
            }

            var bundle = LoadStoreBundle(ctx, string.Empty, listingVersion,
                ctx.Locales, allowDraft: true);

            StoreShots.TestedManifest? tested = null;
            string candidateDir = ResolveCandidateDir(ctx, candidate, relVersion);
            if (File.Exists(Path.Combine(candidateDir, "screenshot-manifest.json")))
            {
                IProcessRunner runner = new ProcessRunner();
                ShotProvenance prov = GatherShotProvenance(runner, ctx, relVersion, "Release", ctx.Locales);
                tested = StoreShots.TestManifest(candidateDir, relVersion, "Release", prov.Plan, prov.PlanSha, prov.Provenance, requireApproval: true);
            }

            if (dryRun)
            {
                string guarded = StoreEvidence.GuardOutputDir(ctx.RepoRoot, output);
                Console.WriteLine($"[dry-run] would assemble evidence for {relVersion} -> {guarded}");
                Console.WriteLine($"  listing: {(bundle.IsApproved ? "approved" : "draft")}, screenshots: {(tested is null ? "not-provided" : "approved")}");
                return ExitCodes.Success;
            }

            string gitSha = "unknown";
            bool cleanTree = false;
            try
            {
                IProcessRunner grunner = new ProcessRunner();
                ProcessResult head = grunner.RunAsync("git", ["rev-parse", "HEAD"], ctx.RepoRoot, TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                ProcessResult status = grunner.RunAsync("git", ["status", "--porcelain=v1", "--untracked-files=all"], ctx.RepoRoot, TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                if (head.ExitCode == 0 && !string.IsNullOrWhiteSpace(head.StdOut))
                {
                    gitSha = head.StdOut.Trim();
                }

                if (status.ExitCode == 0)
                {
                    cleanTree = string.IsNullOrWhiteSpace(status.StdOut);
                }
            }
            catch
            {
                // Best effort; evidence records unknown/dirty.
            }

            var paths = StoreEvidence.Assemble(
                new StoreEvidence.Input(ctx.RepoRoot, releaseManifest, output, listingVersion, candidateDir,
                    wackStatus.Trim().ToLowerInvariant(), wackReason, uiStatus.Trim().ToLowerInvariant(), uiReason,
                    clean, ctx.AppId, gitSha, cleanTree, ctx.ListingSourceDir),
                bundle, tested);

            DevCli.Commands.CliConsole.Success($"Review artifact ready: {paths.OutputDir}", noAnsi);
            DevCli.Commands.CliConsole.Info($"Evidence manifest: {paths.ManifestPath}", noAnsi);
            DevCli.Commands.CliConsole.WriteLine(
                $"Listing status: {DevCli.Commands.CliConsole.StatusWord(bundle.IsApproved ? "approved" : "draft", noAnsi)}",
                $"Listing status: {(bundle.IsApproved ? "approved" : "draft")}",
                noAnsi);
            DevCli.Commands.CliConsole.WriteLine(
                $"Screenshot status: {DevCli.Commands.CliConsole.StatusWord(tested is null ? "not-provided" : "approved", noAnsi)}",
                $"Screenshot status: {(tested is null ? "not-provided" : "approved")}",
                noAnsi);
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store evidence",
                    outputDir = paths.OutputDir,
                    manifest = paths.ManifestPath,
                    listingApproved = bundle.IsApproved,
                    screenshotsApproved = tested is not null,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static int RunStoreReview(string? project, string verbosity, string format, bool noAnsi,
        string version, string candidate)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();

        try
        {
            ProjectContext ctx = ProjectDiscovery.Discover(project);
            version = ResolveStoreVersion(ctx, version, informational: true);
            candidate = ResolveCandidateDir(ctx, candidate, version);
            if (!File.Exists(Path.Combine(candidate, "screenshot-manifest.json")))
            {
                throw new DecoException($"Screenshot manifest missing: {Path.Combine(candidate, "screenshot-manifest.json")}.", "shots-manifest-missing");
            }

            using var manifestDoc = StoreJson.Load(Path.Combine(candidate, "screenshot-manifest.json"), "Screenshot manifest");
            (string gallery, string summary, string? baselineVer) =
                StoreReviewWorkflow.Build(ctx, version, candidate, manifestDoc.RootElement);

            Console.WriteLine($"Review gallery: {gallery}");
            Console.WriteLine($"Review summary: {summary}");
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store review",
                    candidate,
                    gallery,
                    summary,
                    baseline = baselineVer,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static int RunStorePlan(string? project, string verbosity, string format, bool noAnsi,
        string snapshot, string bundlePath, string candidate, string version,
        string configuration, string[] locales, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        try
        {
            ProjectContext ctx = ProjectDiscovery.Discover(project);
            locales = DefaultStoreLocales(locales, ctx);
            version = ResolveStoreVersion(ctx, version, informational: true);
            candidate = ResolveCandidateDir(ctx, candidate, version);
            if (!Directory.Exists(candidate))
            {
                throw new DecoException($"Screenshot candidate not found: {candidate}", "shots-candidate-missing");
            }

            if (string.IsNullOrWhiteSpace(snapshot) || !File.Exists(snapshot))
            {
                throw new DecoException($"Submission snapshot not found: {snapshot}", "store-snapshot-missing");
            }

            if (string.IsNullOrWhiteSpace(bundlePath) || !File.Exists(bundlePath))
            {
                throw new DecoException($"Submission bundle is missing: {bundlePath}", "store-bundle-missing");
            }

            var bundle = LoadStoreBundle(ctx, string.Empty, version, locales, allowDraft: false);
            IProcessRunner runner = new ProcessRunner();
            ShotProvenance prov = GatherShotProvenance(runner, ctx, version, configuration, locales);
            StoreShots.TestedManifest tested = StoreShots.TestManifest(
                candidate, version, configuration, prov.Plan, prov.PlanSha, prov.Provenance, requireApproval: false);

            if (dryRun)
            {
                string reviewDir = Path.Combine(candidate, "review");
                Console.WriteLine($"[dry-run] would plan offline submission for {version}:");
                Console.WriteLine($"  locales: {string.Join(",", locales)}, images: {tested.Manifest.GetProperty("images").GetArrayLength()}");
                Console.WriteLine($"  plan: {Path.Combine(reviewDir, "submission-payload.json")}");
                Console.WriteLine($"  zip: {Path.Combine(reviewDir, "submission-upload.zip")}");
                Console.WriteLine("No Partner Center API request, upload, draft creation, or submission commit would be performed.");
                return ExitCodes.Success;
            }

            StorePlan.BuiltPlan built = StorePlan.Build(
                Path.GetFullPath(snapshot), Path.GetFullPath(bundlePath), candidate, version,
                bundle, tested, locales);
            Console.WriteLine($"Offline submission contract plan created: {built.PlanPath}");
            Console.WriteLine($"Payload SHA-256: {built.PayloadSha256}");
            Console.WriteLine($"Upload archive: {built.ZipPath}");
            Console.WriteLine("No Partner Center API request, upload, draft creation, or submission commit was performed.");
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store plan",
                    plan = built.PlanPath,
                    zip = built.ZipPath,
                    payloadSha256 = built.PayloadSha256,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static void EmitStoreError(DecoException ex, string format, string prefix = "Error")
    {
        string? remediation = PortalRemediation.For(ex.Reason, ex.Message);
        if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                error = ex.Message,
                reason = ex.Reason,
                remediation,
            });
            return;
        }

        Console.Error.WriteLine($"{prefix}: {ex.Message}");
        if (!string.IsNullOrWhiteSpace(remediation))
        {
            Console.Error.WriteLine($"Fix: {remediation}");
        }
    }

    private static (string StoreId, string SubmissionId) ResolveStoreAndSubmission(
        ProjectContext ctx, string storeId, string submissionId, bool dryRun)
    {
        string resolvedStore = StoreCred(storeId, "DEVCLOUD_STORE_APP_ID", "DECO_STORE_APP_ID", "DEVTEM_STORE_APP_ID");
        if (string.IsNullOrWhiteSpace(resolvedStore))
        {
            resolvedStore = ctx.StoreAppId ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(resolvedStore))
        {
            throw new DecoException(
                "Store Product ID missing. Pass --store-id or set storeAppId in .devcli.json.",
                "store-inspect-failed",
                ExitCodes.UsageOrAuthNeeded);
        }

        string resolvedSub = submissionId.Trim();
        if (string.IsNullOrWhiteSpace(resolvedSub) && !dryRun)
        {
            IProcessRunner runner = new ProcessRunner();
            string msstore = MsstoreConfig.RequireCli(runner, "auto-discovering pending submission ID");
            resolvedSub = PortalSubmission.ResolvePendingSubmissionIdAsync(runner, msstore, resolvedStore)
                .GetAwaiter().GetResult();
            Console.WriteLine($"Auto-discovered pending submission ID: {resolvedSub}");
        }

        return (resolvedStore, resolvedSub);
    }
}
