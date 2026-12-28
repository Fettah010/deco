// Command handlers: Store pricing + submission inspect.
using System.CommandLine;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;
using DevCli.Infrastructure.PartnerPortal;
using Spectre.Console;

static partial class Program
{
    private static int RunStorePricing(string verbosity, string format, bool noAnsi,
        string appId, string[] sets, string baseTier, bool allowMigration, bool dryRun)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        format = format.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(appId))
        {
            Console.Error.WriteLine("Error: Missing --app-id (Store Product ID, e.g. 9ABCDEF12345).");
            return ExitCodes.UsageOrAuthNeeded;
        }

        IProcessRunner runner = new ProcessRunner();
        try
        {
            string msstore = MsstoreConfig.RequireCli(runner);
            var markets = DevCli.Commands.StorePricing.ParseMarketPrices(sets);
            bool changingBase = !string.IsNullOrWhiteSpace(baseTier);

            ProcessResult get = runner.RunAsync(msstore,
                ["submission", "get", appId, "--output-stream", "stderr"],
                null, TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            if (get.ExitCode != 0)
            {
                throw new DecoException($"msstore submission get failed (exit {get.ExitCode}).", "pricing-get");
            }

            string raw = get.StdOut + "\n" + get.StdErr;
            int openAt = raw.IndexOf('{');
            int closeAt = raw.LastIndexOf('}');
            if (openAt < 0 || closeAt <= openAt)
            {
                throw new DecoException("Could not parse the submission JSON.", "pricing-parse");
            }

            using var sub = System.Text.Json.JsonDocument.Parse(raw.Substring(openAt, closeAt - openAt + 1));
            bool advanced = sub.RootElement.TryGetProperty("Pricing", out var pricingEl)
                && pricingEl.TryGetProperty("IsAdvancedPricingModel", out var adv)
                && adv.ValueKind == System.Text.Json.JsonValueKind.True;
            if (changingBase && advanced && !allowMigration)
            {
                throw new DecoException(
                    "Product uses advanced/per-market pricing: changing the base tier MIGRATES it to a single tier. "
                    + "Pass --allow-pricing-migration (explicit owner decision), or set per-market overrides with --set (migration-free).",
                    "pricing-migration",
                    ExitCodes.UsageOrAuthNeeded);
            }

            if (!changingBase && markets.Count == 0)
            {
                string baseId = pricingEl.ValueKind == System.Text.Json.JsonValueKind.Object
                    && pricingEl.TryGetProperty("PriceId", out var pid)
                    && pid.ValueKind == System.Text.Json.JsonValueKind.String
                    ? pid.GetString() ?? string.Empty : string.Empty;
                var rows = new List<(string Key, string Value)> { ("Base", baseId) };
                if (pricingEl.ValueKind == System.Text.Json.JsonValueKind.Object
                    && pricingEl.TryGetProperty("MarketSpecificPricings", out var mp)
                    && mp.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (var m in mp.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        rows.Add((m.Name, m.Value.ValueKind == System.Text.Json.JsonValueKind.String ? m.Value.GetString() ?? string.Empty : string.Empty));
                    }
                }

                if (format == "json")
                {
                    EmitJson(new
                    {
                        tool = CliConstants.ToolName,
                        version = CliConstants.Version,
                        command = "store pricing",
                        appId,
                        advanced,
                        markets = rows.Select(r => new { market = r.Key, tier = r.Value }).ToArray(),
                    });
                    return ExitCodes.Success;
                }

                DevCli.Commands.CliConsole.Rule($"Pricing for {appId}" + (advanced ? " (advanced/per-market)" : string.Empty), noAnsi);
                DevCli.Commands.CliConsole.KeyValues(rows, noAnsi, ["Market", "Tier"]);
                return ExitCodes.Success;
            }

            string merged = DevCli.Commands.StorePricing.MergePricing(
                pricingEl.ValueKind == System.Text.Json.JsonValueKind.Object ? pricingEl : default, markets, baseTier);
            if (dryRun)
            {
                Console.WriteLine("[dry-run] merged pricing (nothing sent):");
                Console.WriteLine(merged);
                return ExitCodes.Success;
            }

            string full = DevCli.Commands.StorePricing.ApplyPricing(sub.RootElement, merged);
            string tmp = Path.Combine(Path.GetTempPath(), "deco-pricing-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(tmp, full, new UTF8Encoding(false));
            try
            {
                ProcessResult put = runner.RunAsync(msstore,
                    ["submission", "updateMetadata", appId, "-p", tmp, "--output-stream", "stderr"],
                    null, TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
                if (put.ExitCode != 0)
                {
                    throw new DecoException($"msstore submission update failed (exit {put.ExitCode}).", "pricing-update");
                }
            }
            finally
            {
                try
                {
                    File.Delete(tmp);
                }
                catch
                {
                }
            }

            DevCli.Commands.CliConsole.Success($"Pricing updated on the pending draft for {appId} (uncommitted).", noAnsi);
            DevCli.Commands.CliConsole.Info("Review in Partner Center, then commit (msstore submission publish <appId>).", noAnsi);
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

    private static int RunStoreInspect(string? project, string verbosity, string format, bool noAnsi,
        string storeId, string version, string listingSource, string shotsDir,
        string engine, string submissionId, bool dryRun)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        format = format.Trim().ToLowerInvariant();
        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        string appId = StoreCred(storeId, "DEVCLOUD_STORE_APP_ID", "DECO_STORE_APP_ID", "DEVTEM_STORE_APP_ID");
        if (string.IsNullOrWhiteSpace(appId))
        {
            appId = ctx.StoreAppId ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(appId))
        {
            Console.Error.WriteLine("Error: Store Product ID missing. Pass --store-id or set storeAppId in .devcli.json.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        string normalizedEngine = string.IsNullOrWhiteSpace(engine) ? "auto" : engine.Trim().ToLowerInvariant();
        if (normalizedEngine is not ("auto" or "api" or "msstore"))
        {
            Console.Error.WriteLine($"Error: --engine must be auto, api, or msstore, got '{engine}'.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            version = ctx.InformationalVersion ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(listingSource))
        {
            listingSource = ctx.ListingSourceDir;
        }

        bool useApi = normalizedEngine == "api"
            || (normalizedEngine == "auto" && HasPortalApiAuth(ctx.AppId));

        if (dryRun)
        {
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store inspect",
                    dryRun = true,
                    storeId = appId,
                    listingVersion = version,
                    engine = useApi ? "api" : "msstore",
                    commands = useApi
                        ? new[]
                        {
                            "GET /en-us/dashboard/product/api/{storeId}/submissions?loadwitherrors=true",
                            "GET /en-us/dashboard/product/api/products/{numericProductId}/submissions/{submissionId}/managelanguages?productType=Application",
                            "GET /en-us/dashboard/product/api/nonjaguarlistings/products/{storeId}/submissions/{submissionId}/listings?languageId={languageId}",
                            "GET /dashboard/product/packages/api/v2.0/packagesets?productId={storeId}&submissionId={submissionId}&select=Validations",
                        }
                        : new[]
                        {
                            $"msstore apps get {appId} --output-stream stderr",
                            $"msstore submission get {appId} --output-stream stderr",
                        },
                });
            }
            else if (useApi)
            {
                Console.WriteLine($"[dry-run] Would read Partner Center portal API headlessly (no browser): submission, listings, screenshots, packages for {appId}.");
            }
            else
            {
                Console.WriteLine($"[dry-run] Would run: msstore apps get {appId} --output-stream stderr");
                Console.WriteLine($"[dry-run] Would run: msstore submission get {appId} --output-stream stderr");
            }

            return ExitCodes.Success;
        }

        try
        {
            IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings = null;
            IReadOnlyDictionary<string, List<string>>? localShots = null;
            if (!string.IsNullOrWhiteSpace(version) && Directory.Exists(listingSource))
            {
                try
                {
                    localListings = PortalContent.ResolveLocaleContent(
                        listingSource, version, ctx.Locales, string.Empty, string.Empty, certifiedConfirmed: true);
                }
                catch
                {
                }
            }

            if (!string.IsNullOrWhiteSpace(shotsDir) || Directory.Exists(ctx.StoreDir))
            {
                try
                {
                    string effectiveShots = string.IsNullOrWhiteSpace(shotsDir)
                        ? Path.Combine(ctx.StoreDir, version, "screenshots")
                        : shotsDir;
                    if (Directory.Exists(effectiveShots))
                    {
                        localShots = PortalContent.DiscoverShots(effectiveShots, ctx.Locales, null);
                    }
                }
                catch
                {
                }
            }

            StoreInspect.DraftSummary summary;
            bool usedApi = useApi;
            if (useApi)
            {
                try
                {
                    summary = InspectViaPortalApi(ctx.AppId, appId, submissionId, localListings, localShots, ctx.DevStudio);
                }
                catch (DecoException ex) when (normalizedEngine == "auto" && ex.Reason == "partner-auth-expired")
                {
                    Console.Error.WriteLine($"Warning: Portal API auth unavailable ({ex.Message}); falling back to msstore.");
                    summary = InspectViaMsstore(appId, localListings, localShots, ctx.DevStudio);
                    usedApi = false;
                }
            }
            else
            {
                summary = InspectViaMsstore(appId, localListings, localShots, ctx.DevStudio);
            }

            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store inspect",
                    dryRun = false,
                    storeId = appId,
                    transport = usedApi ? "api" : "msstore",
                    pendingSubmissionId = summary.PendingSubmissionId,
                    status = summary.Status,
                    targetPublishMode = summary.TargetPublishMode,
                    lastPublishedId = summary.LastPublishedId,
                    packages = summary.Packages,
                    locales = summary.Locales,
                    diffAgainstLocal = summary.DiffAgainstLocal,
                });
            }
            else
            {
                DevCli.Commands.CliConsole.Info($"Store Inspect ({appId})", noAnsi);
                Console.WriteLine($"  pendingSubmissionId: {summary.PendingSubmissionId ?? "(none)"}");
                Console.WriteLine($"  status:              {summary.Status}");
                Console.WriteLine($"  targetPublishMode:   {summary.TargetPublishMode}");
                Console.WriteLine($"  lastPublishedId:     {summary.LastPublishedId ?? "(unknown)"}");
                Console.WriteLine($"  packages:            {summary.Packages.Count}");
                foreach (var pkg in summary.Packages)
                {
                    Console.WriteLine($"    - {pkg.FileName} ({pkg.Version}, {pkg.Architecture}, {pkg.FileStatus})");
                }

                Console.WriteLine($"  locales:             {summary.Locales.Count}");
                foreach (var loc in summary.Locales.Values.OrderBy(l => l.Tag, StringComparer.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"    - {loc.Tag}: desc={loc.DescLen}, short={loc.ShortLen}, features={loc.FeaturesCount}, devStudio='{loc.DevStudio}', images={loc.Images.Count}");
                }

                if (summary.DiffAgainstLocal.Count == 0)
                {
                    DevCli.Commands.CliConsole.Success("Local diff: all checked fields match.", noAnsi);
                }
                else
                {
                    DevCli.Commands.CliConsole.Warn($"Local diff ({summary.DiffAgainstLocal.Count} mismatch(es)):", noAnsi);
                    foreach (string d in summary.DiffAgainstLocal)
                    {
                        Console.WriteLine($"    ! {d}");
                    }
                }
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            EmitStoreError(ex, format);
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static bool HasPortalApiAuth(string appId)
    {
        string profileDir = PortalSession.DefaultProfileDir(appId);
        if (Directory.Exists(profileDir) && Directory.GetFileSystemEntries(profileDir).Length > 0)
        {
            return true;
        }

        PartnerAuthState state = DpapiPartnerAuthCache.ForApp(appId).GetStatusAsync().GetAwaiter().GetResult();
        return state.IsUsable(DateTimeOffset.UtcNow);
    }

    private static StoreInspect.DraftSummary InspectViaPortalApi(
        string authAppId,
        string storeId,
        string submissionId,
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings,
        IReadOnlyDictionary<string, List<string>>? localShots,
        string? devStudio)
    {
        PartnerPortalClient client = PartnerPortalClientFactory.CreateForApp(authAppId);
        PartnerSubmissionOverview overview = client.GetSubmissionOverviewAsync(
            storeId, string.IsNullOrWhiteSpace(submissionId) ? null : submissionId.Trim()).GetAwaiter().GetResult();
        IReadOnlyDictionary<string, PartnerLocaleListingPatch> listings =
            client.GetListingsAsync(storeId, overview.SubmissionId).GetAwaiter().GetResult();
        var shotsByLocale = new Dictionary<string, IReadOnlyList<PartnerRemoteAsset>>(StringComparer.OrdinalIgnoreCase);
        foreach (string locale in listings.Keys)
        {
            shotsByLocale[locale] = client.GetScreenshotsAsync(storeId, overview.SubmissionId, locale).GetAwaiter().GetResult();
        }

        IReadOnlyList<PartnerPackageStatus> packages =
            client.GetPackageStatusAsync(storeId, overview.SubmissionId).GetAwaiter().GetResult();
        return StoreInspect.FromPartnerApi(overview, listings, shotsByLocale, packages, localListings, localShots, devStudio);
    }

    private static StoreInspect.DraftSummary InspectViaMsstore(
        string appId,
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings,
        IReadOnlyDictionary<string, List<string>>? localShots,
        string? devStudio)
    {
        IProcessRunner runner = new ProcessRunner();
        string msstore = MsstoreConfig.RequireCli(runner, "store inspect requires msstore");

        ProcessResult subRes = runner.RunAsync(msstore, ["submission", "get", appId, "--output-stream", "stderr"],
            timeout: TimeSpan.FromSeconds(120)).GetAwaiter().GetResult();
        if (subRes.ExitCode != 0)
        {
            throw new DecoException($"msstore submission get failed (exit {subRes.ExitCode}).", "store-inspect-failed");
        }

        string subJson = StoreInspect.ExtractFirstJsonObject(subRes.StdOut + "\n" + subRes.StdErr);

        string? appsJson = null;
        ProcessResult appsRes = runner.RunAsync(msstore, ["apps", "get", appId, "--output-stream", "stderr"],
            timeout: TimeSpan.FromSeconds(120)).GetAwaiter().GetResult();
        if (appsRes.ExitCode == 0)
        {
            try
            {
                appsJson = StoreInspect.ExtractFirstJsonObject(appsRes.StdOut + "\n" + appsRes.StdErr);
            }
            catch
            {
            }
        }

        return StoreInspect.Parse(subJson, appsJson, localListings, localShots, devStudio);
    }
}
