// Command handlers: Store portal browser drivers (auth, submission, setup, portal-price).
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
    private static int RunPortalAuth(string? project, string verbosity, string format, bool noAnsi,
        string profileDir, bool status, bool logout, bool dryRun, int loginTimeoutSec)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        format = format.Trim().ToLowerInvariant();
        if (loginTimeoutSec <= 0)
        {
            loginTimeoutSec = 600;
        }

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

        if (string.IsNullOrWhiteSpace(profileDir))
        {
            profileDir = PortalSession.DefaultProfileDir(ctx.AppId);
        }

        var apiAuthCache = DpapiPartnerAuthCache.ForApp(ctx.AppId);

        if (status)
        {
            try
            {
                PartnerAuthState apiState = apiAuthCache.GetStatusAsync().GetAwaiter().GetResult();
                bool legacyProfilePresent = Directory.Exists(profileDir)
                    && Directory.GetFileSystemEntries(profileDir).Length > 0;
                bool usable = apiState.IsUsable(DateTimeOffset.UtcNow);
                if (format == "json")
                {
                    EmitJson(new
                    {
                        tool = CliConstants.ToolName,
                        version = CliConstants.Version,
                        command = "store portal-auth",
                        statusOnly = true,
                        appId = ctx.AppId,
                        apiCache = new
                        {
                            authenticated = apiState.IsAuthenticated,
                            usable,
                            method = apiState.Method.ToString(),
                            account = apiState.AccountLabel,
                            tenantId = apiState.TenantId,
                            expiresAtUtc = apiState.ExpiresAtUtc,
                            cachePath = apiState.CachePath,
                        },
                        legacyProfile = new
                        {
                            present = legacyProfilePresent,
                            path = profileDir,
                        },
                    });
                }
                else
                {
                    var rows = new List<(string Key, string Value)>
                    {
                        ("App ID", ctx.AppId),
                        ("Headless API Auth", usable ? $"cached ({apiState.Method})" : "not cached / expired"),
                        ("API Account", string.IsNullOrWhiteSpace(apiState.AccountLabel) ? "(none)" : apiState.AccountLabel),
                        ("API Expires (UTC)", apiState.ExpiresAtUtc?.ToString("u") ?? "(none)"),
                        ("DPAPI Cache", apiState.CachePath),
                        ("Browser Profile", legacyProfilePresent ? $"present ({profileDir})" : $"missing ({profileDir})"),
                    };
                    DevCli.Commands.CliConsole.Rule("Partner Center auth status", noAnsi);
                    DevCli.Commands.CliConsole.KeyValues(rows, noAnsi, ["Item", "Value"]);
                }

                return ExitCodes.Success;
            }
            catch (DecoException ex)
            {
                EmitStoreError(ex, format);
                return ex.ExitCode;
            }
        }

        if (logout)
        {
            if (dryRun)
            {
                Console.WriteLine($"DRYRUN would delete browser profile: {profileDir}");
                Console.WriteLine($"DRYRUN would delete DPAPI auth cache: {apiAuthCache.CachePath}");
                return ExitCodes.Success;
            }

            try
            {
                PortalSession.WipeProfile(profileDir);
                apiAuthCache.LogoutAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return ExitCodes.Error;
            }

            Console.WriteLine("Portal profile and DPAPI auth cache wiped. Next run will ask you to log in again.");
            return ExitCodes.Success;
        }

        if (dryRun)
        {
            Console.WriteLine($"DRYRUN would: launch headed browser (profile {profileDir}) at Partner Center,");
            Console.WriteLine($"wait up to {loginTimeoutSec}s for a manual login, verify the dashboard, exit 0/2.");
            return ExitCodes.Success;
        }

        // Reuse an already-signed-in persistent profile headlessly so a valid
        // session does not reopen a login window just to refresh the API cache.
        if (Directory.Exists(profileDir) && Directory.GetFileSystemEntries(profileDir).Length > 0)
        {
            try
            {
                PartnerAuthSecretPayload? refreshed = PartnerAuthRefresh
                    .RefreshFromProfileAsync(profileDir, Math.Min(loginTimeoutSec, PartnerAuthRefresh.DefaultTimeoutSec))
                    .GetAwaiter().GetResult();
                if (refreshed is not null)
                {
                    apiAuthCache.SaveAsync(refreshed).GetAwaiter().GetResult();
                    if (format == "json")
                    {
                        EmitJson(new
                        {
                            tool = CliConstants.ToolName,
                            version = CliConstants.Version,
                            command = "store portal-auth",
                            loggedIn = true,
                            engine = "silent-refresh",
                            apiCacheSaved = true,
                            apiCachePath = apiAuthCache.CachePath,
                            apiCacheError = (string?)null,
                        });
                    }
                    else
                    {
                        Console.WriteLine("Existing browser session is still valid (silent refresh, no login window).");
                        Console.WriteLine($"Headless API auth cached at {apiAuthCache.CachePath}.");
                    }

                    return ExitCodes.Success;
                }
            }
            catch
            {
                // Fall through to interactive login when silent profile refresh is unavailable.
            }
        }

        try
        {
            // Auth is headed by design: Microsoft login hardening (2FA, CAPTCHA,
            // risk checks) requires the visible browser. Automation runs headless.
            PortalSession.SessionResult result = PortalSession.EnsureLoggedInAsync(
                profileDir, headed: true, timeoutSec: loginTimeoutSec, Console.WriteLine)
                .GetAwaiter().GetResult();
            if (result.LoggedIn)
            {
                bool apiCacheSaved = false;
                string? apiCacheError = null;
                try
                {
                    PartnerAuthSecretPayload payload = PartnerAuthSession.PayloadFromLogin(
                        result.Cookies, result.AuthContextJson);
                    apiAuthCache.SaveAsync(payload).GetAwaiter().GetResult();
                    apiCacheSaved = true;
                }
                catch (Exception ex)
                {
                    apiCacheError = ex.Message;
                }

                if (format.Trim().ToLowerInvariant() == "json")
                {
                    EmitJson(new
                    {
                        tool = CliConstants.ToolName,
                        version = CliConstants.Version,
                        command = "store portal-auth",
                        loggedIn = true,
                        engine = result.Engine,
                        apiCacheSaved,
                        apiCachePath = apiAuthCache.CachePath,
                        apiCacheError,
                    });
                }
                else if (apiCacheSaved)
                {
                    Console.WriteLine($"Headless API auth cached at {apiAuthCache.CachePath}.");
                }
                else
                {
                    Console.WriteLine($"Warning: headless API cache not saved ({apiCacheError}).");
                }

                return ExitCodes.Success;
            }

            Console.WriteLine($"Login still needed: re-run and complete the sign-in within {loginTimeoutSec} seconds.");
            return ExitCodes.UsageOrAuthNeeded;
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

    private static int RunStorePortal(string? project, string verbosity, string format, bool noAnsi,
        string upload, string descriptionFile, string shotsDir, string releaseNotesOverride,
        string publishMode, string storeId, string profileDir, string version, string listingSource,
        bool autoConfirm, bool headed, bool noLoginAssist, bool skipShots, bool skipPackages,
        bool certifiedConfirmed, int loginTimeoutSec, string progressFile,
        string engine, string submissionId, string localesCsv, bool stopBeforeSubmit, bool skipMatchingLocales,
        bool dryRun, bool selfTest)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        if (selfTest)
        {
            Console.WriteLine("Portal engine self-test (local fixtures, zero Partner Center contact)...");
            List<PortalSelfTest.Check> checks;
            try
            {
                checks = PortalSelfTest.RunAsync(Console.WriteLine).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return ExitCodes.Error;
            }

            int failed = checks.Count(c => !c.Passed);
            Console.WriteLine(failed == 0
                ? $"SELF-TEST: {checks.Count}/{checks.Count} engine checks green."
                : $"SELF-TEST: {failed} of {checks.Count} checks FAILED.");
            return failed == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        format = format.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(publishMode.Trim(), "^(Immediate|Manual)$", RegexOptions.IgnoreCase))
        {
            Console.Error.WriteLine($"Error: --publish-mode must be Immediate or Manual, got '{publishMode}'.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        try
        {
            _ = PortalSession.ParseEngine(engine);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        if (loginTimeoutSec <= 0)
        {
            loginTimeoutSec = 600;
        }

        if (string.IsNullOrWhiteSpace(storeId))
        {
            Console.Error.WriteLine("Error: Missing --store-id (Store Product ID).");
            return ExitCodes.UsageOrAuthNeeded;
        }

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

        if (string.IsNullOrWhiteSpace(upload))
        {
            string msixDir = ctx.MsixDir;
            if (Directory.Exists(msixDir))
            {
                upload = Directory.GetFiles(msixDir, "*.msixupload")
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault() ?? string.Empty;
            }
        }

        if (!skipPackages && (string.IsNullOrWhiteSpace(upload) || !File.Exists(upload)))
        {
            Console.Error.WriteLine("Error: No .msixupload found. Build one first.");
            return ExitCodes.Error;
        }

        string descriptionOverride = string.Empty;
        if (!string.IsNullOrWhiteSpace(descriptionFile))
        {
            if (!File.Exists(descriptionFile))
            {
                Console.Error.WriteLine($"Error: Description file not found: {descriptionFile}.");
                return ExitCodes.Error;
            }

            descriptionOverride = File.ReadAllText(descriptionFile, Encoding.UTF8).Trim();
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            version = ctx.InformationalVersion ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            Console.Error.WriteLine("Error: Cannot resolve listing version: pass --version or keep InformationalVersion in the csproj.");
            return ExitCodes.Error;
        }

        if (string.IsNullOrWhiteSpace(listingSource))
        {
            listingSource = ctx.ListingSourceDir;
        }

        string[] locales = string.IsNullOrWhiteSpace(localesCsv)
            ? ctx.Locales
            : localesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (locales.Length == 0)
        {
            Console.Error.WriteLine("Error: --locales resolved to an empty list.");
            return ExitCodes.UsageOrAuthNeeded;
        }
        Dictionary<string, PortalContent.LocaleContent> localeContent;
        try
        {
            localeContent = PortalContent.ResolveLocaleContent(
                listingSource, version, locales, descriptionOverride, releaseNotesOverride, certifiedConfirmed);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        var warnings = new List<string>();
        Dictionary<string, List<string>> shotsByLocale =
            PortalContent.DiscoverShots(shotsDir, locales, warnings.Add);
        foreach (string w in warnings)
        {
            Console.WriteLine(w);
        }

        if (string.IsNullOrWhiteSpace(profileDir))
        {
            profileDir = PortalSession.DefaultProfileDir(ctx.AppId);
        }

        if (string.IsNullOrWhiteSpace(progressFile))
        {
            progressFile = Path.Combine(Path.GetTempPath(), $"portal-progress-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.jsonl");
        }

        if (dryRun)
        {
            string uploadSummary = string.IsNullOrWhiteSpace(upload) || !File.Exists(upload)
                ? "(skipped via --skip-packages)"
                : $"{upload} ({Math.Round(new FileInfo(upload).Length / 1048576.0, 1)} MB)";
            Console.WriteLine("DRYRUN preflight OK:");
            Console.WriteLine($"  upload: {uploadSummary}");
            foreach (string loc in locales)
            {
                var c = localeContent[loc];
                int shots = shotsByLocale.TryGetValue(loc, out var files) ? files.Count : 0;
                Console.WriteLine($"  {loc}: description {c.Description.Length} chars, notes {c.Notes.Length} chars, shots {shots}");
            }

            Console.WriteLine($"  listing version: {version} (publish mode {publishMode})");
            Console.WriteLine($"  engine: {engine}, submission-id: {(string.IsNullOrWhiteSpace(submissionId) ? "(new)" : submissionId)}");
            Console.WriteLine($"  flags: stop-before-submit={stopBeforeSubmit}, skip-matching-locales={skipMatchingLocales}, skip-shots={skipShots}, skip-packages={skipPackages}");
            Console.WriteLine("  price gate: snapshot-then-compare the Portal price table (abort on any delta)");
            Console.WriteLine($"  profile: {profileDir}");
            Console.WriteLine($"  window: {(headed ? "headed (forced via --headed)" : "headless (login window only if needed)")}");
            Console.WriteLine($"  progress: {progressFile}");
            Console.WriteLine("DRYRUN would: ensure login -> "
                + (string.IsNullOrWhiteSpace(submissionId) ? "Apps and games card -> app -> start update -> " : $"resume submission {submissionId} -> ")
                + "price baseline -> "
                + (skipPackages ? "reuse staged packages -> " : "upload package -> ")
                + "per-locale listings (paste + read-back) -> "
                + (skipShots ? "skip screenshots -> " : "per-locale screenshots -> ")
                + "price verify -> publish-mode verify -> "
                + (stopBeforeSubmit ? "stop before submit -> manifest." : "checkpoint review -> submit -> manifest."));
            return ExitCodes.Success;
        }

        IProcessRunner runner = new ProcessRunner();
        string msstore = MsstoreConfig.RequireCli(runner, "API read-back baseline needs it");
        var texts = localeContent.ToDictionary(
            kv => kv.Key,
            kv => new PortalSubmission.LocaleText(kv.Key, kv.Value.Description, kv.Value.Notes),
            StringComparer.OrdinalIgnoreCase);
        var runPlan = new PortalSubmission.RunPlan(
            upload, texts, shotsByLocale, version, storeId, ctx.AppId, profileDir,
            publishMode, "See what's new in the app (Home > About) and the changelog.",
            autoConfirm, headed, noLoginAssist, skipShots, skipPackages, certifiedConfirmed,
            loginTimeoutSec, 120, progressFile,
            Path.Combine(ctx.MsixDir, "portal-manifest.json"),
            new PortalSubmission.Site(), msstore,
            engine,
            string.IsNullOrWhiteSpace(submissionId) ? null : submissionId.Trim(),
            ctx.DevStudio,
            stopBeforeSubmit,
            skipMatchingLocales);

        try
        {
            PortalSubmission.RunResult result = PortalSubmission.RunAsync(runPlan, Console.WriteLine)
                .GetAwaiter().GetResult();
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store portal",
                    dryRun = false,
                    manifest = result.ManifestPath,
                    steps = result.Steps,
                });
            }

            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            EmitStoreError(ex, format, "Portal submitter failed");
            Console.Error.WriteLine($"Trace (open in Playwright Trace Viewer): {Path.Combine(Path.GetTempPath(), "portal-trace-*.zip")}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Portal submitter failed: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static int RunPortalSetup(string? project, string verbosity, string format, bool noAnsi,
        string profileDir, bool dryRun)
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
            EmitStoreError(ex, format);
            return ex.ExitCode;
        }

        if (string.IsNullOrWhiteSpace(profileDir))
        {
            profileDir = PortalSession.DefaultProfileDir(ctx.AppId);
        }

        if (dryRun)
        {
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store portal-setup",
                    dryRun = true,
                    profileDir,
                    actions = new[] { "Check/download CloakBrowser stealth engine", "Check/install Playwright Chromium fallback" },
                });
            }
            else
            {
                Console.WriteLine($"[dry-run] Would verify/setup CloakBrowser and Playwright Chromium for profile {profileDir}.");
            }

            return ExitCodes.Success;
        }

        (bool cloakReady, bool pwReady) = PortalDriver.SetupEnginesAsync(profileDir, Console.WriteLine)
            .GetAwaiter().GetResult();
        bool ok = cloakReady || pwReady;
        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "store portal-setup",
                dryRun = false,
                cloakReady,
                playwrightReady = pwReady,
                ready = ok,
            });
        }
        else if (ok)
        {
            DevCli.Commands.CliConsole.Success(
                $"Browser engines ready (cloak={cloakReady}, playwright={pwReady}).", noAnsi);
        }
        else
        {
            Console.Error.WriteLine("Error: Neither CloakBrowser nor Playwright Chromium could be initialized.");
            string? fix = PortalRemediation.For("portal-driver-missing");
            if (fix is not null)
            {
                Console.Error.WriteLine($"Fix: {fix}");
            }
        }

        return ok ? ExitCodes.Success : ExitCodes.Error;
    }

    private static int RunStorePortalPrice(string? project, string verbosity, string format, bool noAnsi,
        string storeId, string submissionId, string currency, string price, string profileDir,
        bool apply, bool submit, bool allowFree, bool autoConfirm, bool headed, bool noLoginAssist,
        int loginTimeoutSec, string runDir, string engine, bool dryRun, bool selfTest)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        if (selfTest)
        {
            Console.WriteLine("Portal base-price self-test (behavioral fixture, zero Partner Center contact)...");
            List<PortalSelfTest.Check> checks;
            try
            {
                checks = PortalPricingSelfTest.RunAsync(Console.WriteLine).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return ExitCodes.Error;
            }

            int failed = checks.Count(c => !c.Passed);
            Console.WriteLine(failed == 0
                ? $"SELF-TEST: {checks.Count}/{checks.Count} pricing checks green."
                : $"SELF-TEST: {failed} of {checks.Count} checks FAILED.");
            return failed == 0 ? ExitCodes.Success : ExitCodes.Error;
        }

        format = format.Trim().ToLowerInvariant();
        try
        {
            _ = PortalSession.ParseEngine(engine);
        }
        catch (DecoException ex)
        {
            EmitStoreError(ex, format);
            return ex.ExitCode;
        }

        if (submit && !apply)
        {
            Console.Error.WriteLine("Error: --submit requires --apply in the same run (only verified pricing gets committed).");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (apply)
        {
            var target = PortalPriceMatch.ValidateTarget(currency, price);
            if (!target.Ok)
            {
                Console.Error.WriteLine($"Error: {target.Error}");
                return ExitCodes.UsageOrAuthNeeded;
            }

            if (target.FreeShaped && !allowFree)
            {
                Console.Error.WriteLine("Error: Refusing to set a Free-shaped base price without --allow-free (store pricing rule).");
                return ExitCodes.UsageOrAuthNeeded;
            }
        }

        if (loginTimeoutSec <= 0)
        {
            loginTimeoutSec = 600;
        }

        ProjectContext ctx;
        try
        {
            ctx = ProjectDiscovery.Discover(project);
        }
        catch (DecoException ex)
        {
            EmitStoreError(ex, format);
            return ex.ExitCode;
        }

        try
        {
            (storeId, submissionId) = ResolveStoreAndSubmission(ctx, storeId, submissionId, dryRun);
        }
        catch (DecoException ex)
        {
            EmitStoreError(ex, format);
            return ex.ExitCode;
        }

        if (string.IsNullOrWhiteSpace(profileDir))
        {
            profileDir = PortalSession.DefaultProfileDir(ctx.AppId);
        }

        if (string.IsNullOrWhiteSpace(runDir))
        {
            runDir = Path.Combine(Path.GetTempPath(), $"deco-portal-price-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        }

        if (dryRun)
        {
            Console.WriteLine("DRYRUN plan (no browser, nothing changed):");
            Console.WriteLine($"  submission: {(string.IsNullOrWhiteSpace(submissionId) ? "(auto-discover via msstore)" : submissionId)} (product {storeId})");
            Console.WriteLine($"  mode: {(apply ? $"APPLY currency '{currency}' + price '{price}' -> Save -> read-back verify" : "diagnose (read-only: open pricing page, read base price, screenshot)")} ");
            Console.WriteLine($"  commit: {(submit ? "yes (portal Submit for certification)" : "no")}");
            Console.WriteLine($"  engine: {engine}");
            Console.WriteLine($"  profile: {profileDir}");
            Console.WriteLine($"  run dir: {runDir}");
            Console.WriteLine($"  window: {(headed ? "headed (forced via --headed)" : "headless (login window only if needed)")}");
            return ExitCodes.Success;
        }

        var plan = new PortalPricing.Plan(
            storeId, submissionId, currency, price, profileDir, apply, submit, autoConfirm, headed,
            noLoginAssist, loginTimeoutSec, runDir, SkipLogin: false,
            AvailabilityUrlOverride: string.Empty, new PortalSubmission.Site(), engine);
        PortalPricing.RunResult result;
        try
        {
            result = PortalPricing.RunAsync(plan, Console.WriteLine).GetAwaiter().GetResult();
        }
        catch (DecoException ex)
        {
            EmitStoreError(ex, format, "Portal pricing failed");
            Console.Error.WriteLine($"Run dir (screenshots + manifest): {runDir}");
            Console.Error.WriteLine($"Trace (open in Playwright Trace Viewer): {Path.Combine(Path.GetTempPath(), "portal-trace-*.zip")}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Portal pricing failed: {ex.Message}");
            return ExitCodes.Error;
        }

        bool submitted = result.Submitted;
        if (submit && submitted)
        {
            // Independent read-only confirmation that the submission left the
            // pending state (no commit call here — the portal did the submit).
            try
            {
                IProcessRunner runner = new ProcessRunner();
                string msstore = MsstoreConfig.RequireCli(runner, "status check needs it");
                ProcessResult st = runner.RunAsync(msstore,
                    ["submission", "status", storeId, "--output-stream", "stderr"],
                    timeout: TimeSpan.FromMinutes(3)).GetAwaiter().GetResult();
                string tail = (st.StdOut + "\n" + st.StdErr).Trim();
                Console.WriteLine($"Submission status: {tail[^Math.Min(400, tail.Length)..]}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Status check hiccup ({ex.Message}) — confirm in Partner Center.");
            }
        }

        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "store portal-price",
                runDir = result.RunDir,
                manifest = result.ManifestPath,
                baseline = new { currency = result.Baseline.Currency, price = result.Baseline.Price },
                final = result.Final is null ? null : new { currency = result.Final.Currency, price = result.Final.Price },
                saved = result.Saved,
                submitted,
                steps = result.Steps,
            });
        }

        return ExitCodes.Success;
    }
}
