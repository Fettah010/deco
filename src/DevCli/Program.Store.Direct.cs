// Command handlers: Store direct price, screenshot upload, and listing fill.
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
    private static int RunStoreDirectPrice(string? project, string verbosity, string format, bool noAnsi,
        string storeId, string submissionId, string currency, string price,
        bool submit, bool allowFree, string engine, bool headed, bool noLoginAssist, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (!dryRun && Environment.UserInteractive && (string.IsNullOrWhiteSpace(currency) || string.IsNullOrWhiteSpace(price)))
        {
            if (string.IsNullOrWhiteSpace(currency))
            {
                Console.Write("Currency (e.g. USD - United States, EUR - France): ");
                currency = (Console.ReadLine() ?? string.Empty).Trim();
            }

            if (string.IsNullOrWhiteSpace(price))
            {
                Console.Write("Retail price (e.g. 2.99, € 2.99): ");
                price = (Console.ReadLine() ?? string.Empty).Trim();
            }

            if (!submit)
            {
                Console.Write("Save draft only or Save + Submit? [draft/submit] (default: draft): ");
                string choice = (Console.ReadLine() ?? string.Empty).Trim();
                submit = string.Equals(choice, "submit", StringComparison.OrdinalIgnoreCase);
            }
        }

        if (string.IsNullOrWhiteSpace(currency) || string.IsNullOrWhiteSpace(price))
        {
            Console.Error.WriteLine("Error: Both --currency and --price are required (or run interactively to be prompted).");
            return ExitCodes.UsageOrAuthNeeded;
        }

        return RunStorePortalPrice(
            project, verbosity, format, noAnsi,
            storeId, submissionId, currency, price, string.Empty,
            apply: true, submit, allowFree, autoConfirm: true, headed, noLoginAssist,
            loginTimeoutSec: 600, runDir: string.Empty, engine, dryRun, selfTest: false);
    }

    private static int RunStoreUploadShots(string? project, string verbosity, string format, bool noAnsi,
        string folder, string storeId, string submissionId, string localesCsv,
        string engine, bool headed, bool noLoginAssist, int loginTimeoutSec, string progressFile, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (loginTimeoutSec <= 0)
        {
            loginTimeoutSec = 600;
        }

        try
        {
            _ = PortalSession.ParseEngine(engine);
            if (string.IsNullOrWhiteSpace(folder) && Environment.UserInteractive && !dryRun)
            {
                Console.Write("Screenshots folder (language subfolders or single language folder): ");
                folder = (Console.ReadLine() ?? string.Empty).Trim().Trim('"');
            }

            string[]? targetLocales = string.IsNullOrWhiteSpace(localesCsv)
                ? null
                : localesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Dictionary<string, List<string>> shotsByLocale = PortalContent.DiscoverLanguageShots(
                folder, targetLocales, msg => DevCli.Commands.CliConsole.Warn(msg, noAnsi));

            ProjectContext ctx = ProjectDiscovery.Discover(project);
            (storeId, submissionId) = ResolveStoreAndSubmission(ctx, storeId, submissionId, dryRun);
            string profileDir = PortalSession.DefaultProfileDir(ctx.AppId);
            if (string.IsNullOrWhiteSpace(progressFile))
            {
                progressFile = Path.Combine(Path.GetTempPath(), $"portal-shots-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.jsonl");
            }

            if (dryRun)
            {
                if (format == "json")
                {
                    EmitJson(new
                    {
                        tool = CliConstants.ToolName,
                        version = CliConstants.Version,
                        command = "store upload-shots",
                        dryRun = true,
                        storeId,
                        submissionId = string.IsNullOrWhiteSpace(submissionId) ? null : submissionId,
                        engine,
                        locales = shotsByLocale.ToDictionary(
                            kv => kv.Key,
                            kv => kv.Value.Select(Path.GetFileName).ToList()),
                    });
                }
                else
                {
                    Console.WriteLine($"DRYRUN upload-shots OK (store={storeId}, submission={(string.IsNullOrWhiteSpace(submissionId) ? "auto-discover" : submissionId)}, engine={engine}):");
                    foreach (var (loc, files) in shotsByLocale.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        Console.WriteLine($"  {loc} ({files.Count}): {string.Join(", ", files.Select(Path.GetFileName))}");
                    }
                }

                return ExitCodes.Success;
            }

            var plan = new PortalSubmission.DirectShotsPlan(
                storeId, submissionId, shotsByLocale, profileDir, headed, noLoginAssist,
                loginTimeoutSec, progressFile, new PortalSubmission.Site(), engine);
            PortalSubmission.RunResult result = PortalSubmission.RunUploadShotsAsync(plan, Console.WriteLine)
                .GetAwaiter().GetResult();

            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store upload-shots",
                    dryRun = false,
                    storeId,
                    submissionId,
                    steps = result.Steps,
                    progressFile,
                });
            }
            else
            {
                DevCli.Commands.CliConsole.Success(
                    $"Uploaded screenshots for {shotsByLocale.Count} locale(s) to submission {submissionId}.", noAnsi);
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

    private static int RunStoreFillListing(string? project, string verbosity, string format, bool noAnsi,
        string storeId, string submissionId, string localeCsv, string name, string descriptionArg,
        string shortDesc, string[] features, string releaseNotes, string devStudio,
        string listingSource, string version, string engine, bool headed, bool noLoginAssist,
        int loginTimeoutSec, string progressFile, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (loginTimeoutSec <= 0)
        {
            loginTimeoutSec = 600;
        }

        try
        {
            _ = PortalSession.ParseEngine(engine);
            ProjectContext ctx = ProjectDiscovery.Discover(project);
            (storeId, submissionId) = ResolveStoreAndSubmission(ctx, storeId, submissionId, dryRun);

            string[] locales = string.IsNullOrWhiteSpace(localeCsv)
                ? ctx.Locales
                : localeCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (locales.Length == 0)
            {
                locales = ["en-US"];
            }

            string descriptionOverride = descriptionArg;
            if (!string.IsNullOrWhiteSpace(descriptionArg) && File.Exists(descriptionArg))
            {
                descriptionOverride = File.ReadAllText(descriptionArg, Encoding.UTF8).Trim();
            }

            string effectiveVersion = string.IsNullOrWhiteSpace(version) ? (ctx.InformationalVersion ?? string.Empty) : version;
            string effectiveSource = string.IsNullOrWhiteSpace(listingSource) ? ctx.ListingSourceDir : listingSource;
            string effectiveDevStudio = string.IsNullOrWhiteSpace(devStudio) ? (ctx.DevStudio ?? string.Empty) : devStudio;

            var texts = new Dictionary<string, PortalSubmission.LocaleText>(StringComparer.OrdinalIgnoreCase);
            bool hasDirectText = !string.IsNullOrWhiteSpace(name)
                || !string.IsNullOrWhiteSpace(descriptionOverride)
                || !string.IsNullOrWhiteSpace(shortDesc)
                || features.Length > 0
                || !string.IsNullOrWhiteSpace(releaseNotes);

            if (!hasDirectText && !string.IsNullOrWhiteSpace(effectiveVersion) && Directory.Exists(effectiveSource))
            {
                var resolved = PortalContent.ResolveLocaleContent(
                    effectiveSource, effectiveVersion, locales, descriptionOverride, releaseNotes, certifiedConfirmed: true);
                foreach (var (tag, c) in resolved)
                {
                    texts[tag] = new PortalSubmission.LocaleText(
                        tag, c.Description, c.Notes,
                        string.IsNullOrWhiteSpace(name) ? null : name,
                        string.IsNullOrWhiteSpace(shortDesc) ? c.Short : shortDesc,
                        features.Length > 0 ? features : c.Features,
                        string.IsNullOrWhiteSpace(effectiveDevStudio) ? null : effectiveDevStudio);
                }
            }
            else
            {
                if (!hasDirectText && Environment.UserInteractive && !dryRun)
                {
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        Console.Write("Product name (leave blank to keep existing): ");
                        name = (Console.ReadLine() ?? string.Empty).Trim();
                    }

                    if (string.IsNullOrWhiteSpace(shortDesc))
                    {
                        Console.Write("Short description (leave blank to keep existing): ");
                        shortDesc = (Console.ReadLine() ?? string.Empty).Trim();
                    }

                    if (string.IsNullOrWhiteSpace(descriptionOverride))
                    {
                        Console.Write("Description (leave blank to keep existing): ");
                        descriptionOverride = (Console.ReadLine() ?? string.Empty).Trim();
                    }

                    if (features.Length == 0)
                    {
                        Console.Write("Features (semicolon-separated, or blank to skip): ");
                        string rawFeats = (Console.ReadLine() ?? string.Empty).Trim();
                        if (!string.IsNullOrWhiteSpace(rawFeats))
                        {
                            features = rawFeats.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        }
                    }

                    if (string.IsNullOrWhiteSpace(releaseNotes))
                    {
                        Console.Write("Release notes (leave blank to keep existing): ");
                        releaseNotes = (Console.ReadLine() ?? string.Empty).Trim();
                    }
                }

                foreach (string tag in locales)
                {
                    texts[tag] = new PortalSubmission.LocaleText(
                        tag, descriptionOverride, releaseNotes,
                        string.IsNullOrWhiteSpace(name) ? null : name,
                        string.IsNullOrWhiteSpace(shortDesc) ? null : shortDesc,
                        features.Length > 0 ? features : null,
                        string.IsNullOrWhiteSpace(effectiveDevStudio) ? null : effectiveDevStudio);
                }
            }

            string profileDir = PortalSession.DefaultProfileDir(ctx.AppId);
            if (string.IsNullOrWhiteSpace(progressFile))
            {
                progressFile = Path.Combine(Path.GetTempPath(), $"portal-listing-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.jsonl");
            }

            if (dryRun)
            {
                if (format == "json")
                {
                    EmitJson(new
                    {
                        tool = CliConstants.ToolName,
                        version = CliConstants.Version,
                        command = "store fill-listing",
                        dryRun = true,
                        storeId,
                        submissionId = string.IsNullOrWhiteSpace(submissionId) ? null : submissionId,
                        engine,
                        locales = texts.Values.Select(t => new
                        {
                            tag = t.Tag,
                            hasName = !string.IsNullOrWhiteSpace(t.Name),
                            descLen = t.Description.Length,
                            shortLen = t.ShortDescription?.Length ?? 0,
                            featuresCount = t.Features?.Count ?? 0,
                            notesLen = t.Notes.Length,
                            devStudio = t.DevStudio,
                        }),
                    });
                }
                else
                {
                    Console.WriteLine($"DRYRUN fill-listing OK (store={storeId}, submission={(string.IsNullOrWhiteSpace(submissionId) ? "auto-discover" : submissionId)}, engine={engine}):");
                    foreach (var t in texts.Values.OrderBy(x => x.Tag, StringComparer.OrdinalIgnoreCase))
                    {
                        Console.WriteLine($"  {t.Tag}: name={(t.Name ?? "(keep)")}, desc={t.Description.Length}c, short={t.ShortDescription?.Length ?? 0}c, features={t.Features?.Count ?? 0}, notes={t.Notes.Length}c, devStudio='{t.DevStudio ?? "(keep)"}'");
                    }
                }

                return ExitCodes.Success;
            }

            var plan = new PortalSubmission.DirectListingPlan(
                storeId, submissionId, texts, profileDir, headed, noLoginAssist,
                loginTimeoutSec, progressFile, new PortalSubmission.Site(), engine,
                string.IsNullOrWhiteSpace(effectiveDevStudio) ? null : effectiveDevStudio);
            PortalSubmission.RunResult result = PortalSubmission.RunFillListingAsync(plan, Console.WriteLine)
                .GetAwaiter().GetResult();

            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store fill-listing",
                    dryRun = false,
                    storeId,
                    submissionId,
                    steps = result.Steps,
                    progressFile,
                });
            }
            else
            {
                DevCli.Commands.CliConsole.Success(
                    $"Updated listing fields for {texts.Count} locale(s) in submission {submissionId}.", noAnsi);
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
}
