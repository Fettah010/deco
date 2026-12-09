using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevCli.Infrastructure;

/// <summary>
/// Checkpointed Partner Center submission driver (port of
/// Scripts/portal/submit.mjs, 11 progress steps): headless-first persistent
/// profile, login assist only when needed, per-locale listings with read-back,
/// price baseline/verify, publish-mode gate, final checkpoint, submit, and a
/// step manifest. Any finder failure saves artifacts instead of clicking
/// blindly. URLs are parameterized (PortalSite) so the engine self-test can
/// run against local fixture pages.
/// </summary>
/// <summary>Direct screenshot-upload and listing-fill entry points for <see cref="PortalSubmission"/> (partial class).</summary>
public static partial class PortalSubmission
{
    public static async Task<RunResult> RunUploadShotsAsync(
        DirectShotsPlan plan, Action<string>? log = null, CancellationToken ct = default)
    {
        PortalDriver.PruneArtifacts();
        var progress = new PortalDriver.Progress(4, plan.ProgressFile);
        var steps = new List<string>();
        PortalDriver.Session? session = null;
        IPage page;
        Func<Task> close;
        try
        {
            progress.Step("launch browser");
            session = await PortalDriver.LaunchAsync(plan.ProfileDir, plan.Headed, trace: true, log, ct, plan.Engine);
            page = session.Page;
            close = session.Close;
            progress.Done();
            steps.Add("browser-ready");

            progress.Step("authenticate");
            (page, close) = await PortalDriver.EnsureAuthenticatedAsync(
                page, close, plan.ProfileDir, plan.Headed, plan.NoLoginAssist,
                plan.LoginTimeoutSec, plan.Engine, plan.SiteConfig.Listings(plan.StoreId, plan.SubmissionId), log);
            progress.Done();
            steps.Add("login-ok");

            progress.Step("open submission listings");
            string listingsUrl = plan.SiteConfig.Listings(plan.StoreId, plan.SubmissionId);
            await GotoNetworkIdleAsync(page, listingsUrl);
            await WaitForLanguageEntriesAsync(page, 60000, log);
            progress.Done();
            steps.Add("listings-open");

            progress.Step("upload numbered screenshots");
            var runPlan = new RunPlan(
                string.Empty,
                new Dictionary<string, LocaleText>(),
                plan.ShotsByLocale,
                string.Empty,
                plan.StoreId,
                string.Empty,
                plan.ProfileDir,
                "Manual",
                string.Empty,
                AutoConfirm: true,
                plan.Headed,
                plan.NoLoginAssist,
                SkipShots: false,
                SkipPackages: true,
                CertifiedConfirmed: true,
                plan.LoginTimeoutSec,
                120,
                plan.ProgressFile,
                string.Empty,
                plan.SiteConfig,
                string.Empty,
                plan.Engine,
                plan.SubmissionId);
            await UploadShotsAsync(page, runPlan, new HashSet<string>(StringComparer.OrdinalIgnoreCase), progress, log);
            progress.Done();
            steps.Add("screenshots-uploaded");

            await close();
            return new RunResult(string.Empty, steps);
        }
        catch
        {
            if (session is not null)
            {
                try
                {
                    await session.Close();
                }
                catch
                {
                }
            }

            throw;
        }
    }

    public static async Task<RunResult> RunFillListingAsync(
        DirectListingPlan plan, Action<string>? log = null, CancellationToken ct = default)
    {
        PortalDriver.PruneArtifacts();
        var progress = new PortalDriver.Progress(4, plan.ProgressFile);
        var steps = new List<string>();
        PortalDriver.Session? session = null;
        IPage page;
        Func<Task> close;
        try
        {
            progress.Step("launch browser");
            session = await PortalDriver.LaunchAsync(plan.ProfileDir, plan.Headed, trace: true, log, ct, plan.Engine);
            page = session.Page;
            close = session.Close;
            progress.Done();
            steps.Add("browser-ready");

            progress.Step("authenticate");
            (page, close) = await PortalDriver.EnsureAuthenticatedAsync(
                page, close, plan.ProfileDir, plan.Headed, plan.NoLoginAssist,
                plan.LoginTimeoutSec, plan.Engine, plan.SiteConfig.Listings(plan.StoreId, plan.SubmissionId), log);
            progress.Done();
            steps.Add("login-ok");

            progress.Step("open submission listings");
            string listingsUrl = plan.SiteConfig.Listings(plan.StoreId, plan.SubmissionId);
            await GotoNetworkIdleAsync(page, listingsUrl);
            await WaitForLanguageEntriesAsync(page, 60000, log);
            progress.Done();
            steps.Add("listings-open");

            progress.Step("fill listing fields");
            var runPlan = new RunPlan(
                string.Empty,
                plan.LocaleContent,
                new Dictionary<string, List<string>>(),
                string.Empty,
                plan.StoreId,
                string.Empty,
                plan.ProfileDir,
                "Manual",
                string.Empty,
                AutoConfirm: true,
                plan.Headed,
                plan.NoLoginAssist,
                SkipShots: true,
                SkipPackages: true,
                CertifiedConfirmed: true,
                plan.LoginTimeoutSec,
                120,
                plan.ProgressFile,
                string.Empty,
                plan.SiteConfig,
                string.Empty,
                plan.Engine,
                plan.SubmissionId,
                plan.DevStudio);
            var sections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["submissionId"] = plan.SubmissionId,
                ["listings"] = listingsUrl,
            };
            await EditListingsAsync(page, runPlan, sections, new HashSet<string>(StringComparer.OrdinalIgnoreCase), progress, log);
            progress.Done();
            steps.Add("listings-saved");

            await close();
            return new RunResult(string.Empty, steps);
        }
        catch
        {
            if (session is not null)
            {
                try
                {
                    await session.Close();
                }
                catch
                {
                }
            }

            throw;
        }
    }

    internal static async Task RestoreDevStudioAsync(IPage page, string expectedDevStudio, Action<string>? log)
    {
        foreach (var frame in page.Frames)
        {
            try
            {
                ILocator devInput = frame.Locator("#devStudio, input[name*=\"devStudio\" i]");
                if (await devInput.CountAsync() == 0)
                {
                    devInput = frame.GetByLabel(new Regex("developed by", RegexOptions.IgnoreCase));
                }

                if (await devInput.CountAsync() > 0 && await devInput.First.IsVisibleAsync())
                {
                    string current = (await devInput.First.InputValueAsync()).Trim();
                    if (!string.Equals(current, expectedDevStudio.Trim(), StringComparison.Ordinal))
                    {
                        await devInput.First.FillAsync(expectedDevStudio.Trim());
                        log?.Invoke($"  restored 'Developed by' -> '{expectedDevStudio.Trim()}' (was '{current}')");
                    }

                    return;
                }
            }
            catch
            {
            }
        }
    }

    internal static string LanguageNameRe(string tag) => tag switch
    {
        "en-US" => "english",
        "es-ES" => "spanish|españa",
        "fr-FR" => "french|français|france",
        _ => Regex.Escape(tag),
    };

    internal sealed record LangHref(string Href, string Text);

    internal static async Task<List<LangHref>> CollectLangHrefsAsync(IPage page)
    {
        var all = new List<LangHref>();
        foreach (string selector in new[] { "a[href*=\"languageid=\"]", "a[href*=\"/submissions/\"]" })
        {
            foreach (var frame in page.Frames)
            {
                try
                {
                    var hrefs = await frame.Locator(selector).EvaluateAllAsync<JsonElement>(
                        "els => els.map(el => ({ href: el.getAttribute('href') || '', text: (el.innerText || '').replace(/\\s+/g, ' ').trim().slice(0, 60) }))");
                    foreach (var h in hrefs.EnumerateArray())
                    {
                        string href = h.TryGetProperty("href", out var hv) ? hv.GetString() ?? string.Empty : string.Empty;
                        string text = h.TryGetProperty("text", out var tv) ? tv.GetString() ?? string.Empty : string.Empty;
                        if (!string.IsNullOrWhiteSpace(href) && !all.Any(x => x.Href == href))
                        {
                            all.Add(new LangHref(href, text));
                        }
                    }
                }
                catch
                {
                }
            }

            if (all.Count > 0)
            {
                break;
            }
        }

        return all.Where(h => Regex.IsMatch(h.Text, "english|french|spanish|german|united states|france|espana|spain|deutschland", RegexOptions.IgnoreCase)).ToList();
    }

    internal static async Task UploadShotsAsync(
        IPage page,
        RunPlan plan,
        HashSet<string> skippedLocales,
        PortalDriver.Progress progress,
        Action<string>? log)
    {
        bool uploadedAny = false;
        foreach (var (tag, files) in plan.ShotsByLocale)
        {
            if (files.Count == 0 || skippedLocales.Contains(tag))
            {
                continue;
            }

            foreach (string shot in files)
            {
                var inputs = page.Locator("input[type=\"file\"]");
                if (await inputs.CountAsync() == 0)
                {
                    await PortalDriver.InventoryAsync(page);
                    await PortalDriver.ArtifactAsync(page, $"shots-input-missing-{Now()}");
                    throw new Core.DecoException("No file input for screenshots.", "portal-shots");
                }

                await inputs.First.SetInputFilesAsync(shot);
                uploadedAny = true;
                progress.SubStep($"screenshot:{tag}:{Path.GetFileName(shot)}", "uploaded");
                await Task.Delay(5000);
            }

            log?.Invoke($"  {tag}: {files.Count} screenshot(s) uploaded");
        }

        if (uploadedAny)
        {
            await PortalDriver.ClickStepAsync(page, "save screenshots",
                page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new Regex("^save$", RegexOptions.IgnoreCase) }));
        }
    }

    internal static async Task EnsurePublishModeAsync(
        IPage page, RunPlan plan, Dictionary<string, string> sections, Action<string>? log)
    {
        string optionsUrl = string.Empty;
        if (sections.TryGetValue("submissionId", out string? sid) && !string.IsNullOrWhiteSpace(sid))
        {
            var fresh = await PortalDriver.SectionUrlsAsync(page);
            optionsUrl = fresh.FirstOrDefault(kv => Regex.IsMatch(kv.Key, "submissionoption", RegexOptions.IgnoreCase)).Value ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(optionsUrl))
        {
            foreach (var frame in page.Frames)
            {
                try
                {
                    string href = await frame
                        .GetByRole(AriaRole.Link, new FrameGetByRoleOptions { NameRegex = new Regex("submission options", RegexOptions.IgnoreCase) })
                        .First.GetAttributeAsync("href") ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(href))
                    {
                        optionsUrl = href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                            ? href : $"https://partner.microsoft.com{href}";
                        break;
                    }
                }
                catch
                {
                }
            }
        }

        if (string.IsNullOrWhiteSpace(optionsUrl) && sections.TryGetValue("submissionId", out string? sid2))
        {
            optionsUrl = plan.SiteConfig.Options(plan.StoreId, sid2);
        }

        if (string.IsNullOrWhiteSpace(optionsUrl))
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"submission-options-missing-{Now()}");
            throw new Core.DecoException("Submission Options section not found.", "portal-options");
        }

        await GotoNetworkIdleAsync(page, optionsUrl);
        bool wantImmediate = Regex.IsMatch(plan.PublishMode, "^immediate$", RegexOptions.IgnoreCase);
        string modeNow = await ReadPublishModeAsync(page);
        if (!string.IsNullOrWhiteSpace(modeNow)
            && !string.Equals(modeNow, plan.PublishMode, StringComparison.OrdinalIgnoreCase))
        {
            var label = new Regex(wantImmediate
                ? "publish this submission as soon as"
                : "don't publish this submission until i select publish now", RegexOptions.IgnoreCase);
            bool set = false;
            foreach (var frame in page.Frames)
            {
                try
                {
                    var radio = frame.GetByRole(AriaRole.Radio, new FrameGetByRoleOptions { NameRegex = label }).First;
                    if (await radio.IsVisibleAsync())
                    {
                        await radio.CheckAsync(new LocatorCheckOptions { Timeout = 10000 });
                        set = true;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (!set)
            {
                throw new Core.DecoException("Could not set the publish mode (control unrecognizable) — aborting instead of assuming.", "portal-options");
            }

            await PortalDriver.ClickStepAsync(page, "save the Submission options",
                page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new Regex("^save$", RegexOptions.IgnoreCase) }));
            if (!Regex.IsMatch(page.Url, "/options", RegexOptions.IgnoreCase))
            {
                log?.Invoke($"  options Save redirected to {page.Url}; reloading {optionsUrl} to verify publish mode");
                await GotoNetworkIdleAsync(page, optionsUrl);
            }

            modeNow = await ReadPublishModeAsync(page);
        }

        if (!string.Equals(modeNow, plan.PublishMode, StringComparison.OrdinalIgnoreCase))
        {
            throw new Core.DecoException($"Publish mode is '{modeNow}', want '{plan.PublishMode}'.", "portal-options");
        }

        log?.Invoke($"  publish mode verified: {modeNow}");
    }

    internal static async Task<string> ReadPublishModeAsync(IPage page)
    {
        foreach (var frame in page.Frames)
        {
            try
            {
                var radios = frame.GetByRole(AriaRole.Radio);
                int n = await radios.CountAsync();
                for (int k = 0; k < n; k++)
                {
                    var r = radios.Nth(k);
                    if (!await r.IsVisibleAsync())
                    {
                        continue;
                    }

                    string name = await r.GetAttributeAsync("aria-label") ?? string.Empty;
                    string text = (((await r.InnerTextAsync()) ?? string.Empty) + " " + name)
                        .Replace("\n", " ").Replace("\r", " ").Trim();
                    if (!Regex.IsMatch(text, "publish this submission|publish now|start publishing", RegexOptions.IgnoreCase))
                    {
                        continue;
                    }

                    if (await r.IsCheckedAsync())
                    {
                        if (Regex.IsMatch(text, "don't publish this submission until", RegexOptions.IgnoreCase))
                        {
                            return "Manual";
                        }

                        if (Regex.IsMatch(text, "publish this submission as soon as", RegexOptions.IgnoreCase))
                        {
                            return "Immediate";
                        }

                        return $"Scheduled:{text[..Math.Min(60, text.Length)]}";
                    }
                }
            }
            catch
            {
            }
        }

        return string.Empty;
    }

    internal static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
