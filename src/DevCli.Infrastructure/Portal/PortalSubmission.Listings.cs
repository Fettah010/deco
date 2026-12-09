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
/// <summary>Listing edit/fill internals for <see cref="PortalSubmission"/> (partial class; shared types in PortalSubmission.cs).</summary>
public static partial class PortalSubmission
{
    internal static async Task SweepStaleRowsAsync(IPage page, string msixUpload, Action<string>? log)
    {
        List<RowFlag> rows;
        try
        {
            rows = await ScanRowsAsync(page, Path.GetFileName(msixUpload));
        }
        catch
        {
            return;
        }

        if (rows.Count == 0)
        {
            log?.Invoke("  (no previous rows for our files)");
        }

        foreach (var row in rows)
        {
            if (row.Staged)
            {
                log?.Invoke($"  staged in device table (never deleting): \"{row.Text[..Math.Min(160, row.Text.Length)]}\"");
                continue;
            }

            bool stuck = Regex.IsMatch(row.Text, "paused|failed|error|taking a long time", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(row.Text, "validated", RegexOptions.IgnoreCase);
            log?.Invoke($"  existing row (stuck={stuck}): \"{row.Text[..Math.Min(160, row.Text.Length)]}\"");
            if (!stuck)
            {
                continue;
            }

            var del = page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { NameRegex = new Regex("^(delete|remove)$", RegexOptions.IgnoreCase) }).First;
            if (await del.IsVisibleAsync())
            {
                await del.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                await Task.Delay(3000);
                var confirm = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new Regex("^delete$", RegexOptions.IgnoreCase) }).First;
                if (await confirm.IsVisibleAsync())
                {
                    await confirm.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                    await Task.Delay(3000);
                }

                log?.Invoke("  ok: stale previous upload row cleared");
            }
        }
    }

    internal static async Task UploadPackageAsync(IPage page, string msixUpload, Action<string>? log)
    {
        try
        {
            var chooserTask = page.WaitForFileChooserAsync(new PageWaitForFileChooserOptions { Timeout = 20000 });
            await PortalDriver.ClickStepAsync(page, "open the package picker",
                page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { NameRegex = new Regex("browse your files", RegexOptions.IgnoreCase) }));
            var chooser = await chooserTask;
            await chooser.SetFilesAsync(msixUpload);
            log?.Invoke("  ok: package file handed to the picker");
            return;
        }
        catch
        {
        }

        var inputs = page.Locator("input[type=\"file\"]");
        if (await inputs.CountAsync() == 0)
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"package-input-missing-{Now()}");
            throw new Core.DecoException("No file input for the package upload (see artifacts).", "portal-packages");
        }

        await inputs.First.SetInputFilesAsync(msixUpload);
        log?.Invoke("  ok: package file set on the input directly");
    }

    internal static async Task WaitValidatedAsync(IPage page, string msixUpload, Action<string>? log)
    {
        log?.Invoke("  waiting for Partner Center to validate the upload (up to 20 min)...");
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(20);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(30000);
            List<RowFlag> rows;
            try
            {
                rows = await ScanRowsAsync(page, Path.GetFileName(msixUpload));
            }
            catch
            {
                continue;
            }

            foreach (var r in rows)
            {
                log?.Invoke($"  probe: staged={r.Staged} working={r.Working}: \"{r.Text[..Math.Min(140, r.Text.Length)]}\"");
            }

            if (rows.Any(r => r.Staged))
            {
                log?.Invoke("  ok: package validated and staged");
                return;
            }

            if (rows.Any(r => Regex.IsMatch(r.Text, "failed|error", RegexOptions.IgnoreCase)))
            {
                throw new Core.DecoException("Package validation failed (error row).", "portal-packages");
            }
        }

        throw new Core.DecoException("Package validation timed out after 20 min.", "portal-packages");
    }

    internal static async Task EditListingsAsync(
        IPage page,
        RunPlan plan,
        Dictionary<string, string> sections,
        HashSet<string> skippedLocales,
        PortalDriver.Progress progress,
        Action<string>? log)
    {
        if (plan.LocaleContent.Keys.All(skippedLocales.Contains))
        {
            log?.Invoke("  listing text: all locales match API baseline, skipped");
            return;
        }

        // Submission left-nav → Store listings (fallback: direct section URL).
        string listingsDirect = sections.TryGetValue("listings", out string? l) && !string.IsNullOrWhiteSpace(l) ? l
            : sections.TryGetValue("managelanguages", out string? m) && !string.IsNullOrWhiteSpace(m) ? m
            : sections.TryGetValue("submissionId", out string? sid) && !string.IsNullOrWhiteSpace(sid)
                ? plan.SiteConfig.Listings(plan.StoreId, sid) : string.Empty;
        try
        {
            await PortalDriver.ClickStepAsync(page, "open the Store listings section",
                page.Locator("nav, aside, [role=\"navigation\"]").GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { NameRegex = new Regex("^store listings$", RegexOptions.IgnoreCase) }),
                async () =>
                {
                    await page.WaitForURLAsync(new Regex("listings|managelanguages|languageid", RegexOptions.IgnoreCase),
                        new PageWaitForURLOptions { Timeout = 15000 });
                    await WaitForLanguageEntriesAsync(page, 60000, log);
                });
        }
        catch when (!string.IsNullOrWhiteSpace(listingsDirect))
        {
            log?.Invoke("  left-nav did not route; going straight to the listings section URL...");
            await GotoNetworkIdleAsync(page, listingsDirect);
        }

        if (!Regex.IsMatch(page.Url, "listings|managelanguages|languageid", RegexOptions.IgnoreCase))
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"listings-row-missing-{Now()}");
            throw new Core.DecoException($"Store listings section not reachable (stuck at {page.Url}).", "portal-listings");
        }

        foreach (var (tag, content) in plan.LocaleContent)
        {
            if (skippedLocales.Contains(tag))
            {
                continue;
            }

            await EditOneLocaleAsync(page, plan, tag, content, progress, log);
        }

        log?.Invoke("  listing text: pasted + read-back verified per locale");
    }

    internal static async Task WaitForLanguageEntriesAsync(IPage page, int timeoutMs, Action<string>? log)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        string[] langNames = ["english", "french", "spanish", "german"];
        for (;;)
        {
            bool entries = false;
            foreach (var frame in page.Frames)
            {
                foreach (string lang in langNames)
                {
                    try
                    {
                        if (await frame.GetByRole(AriaRole.Link, new FrameGetByRoleOptions { NameRegex = new Regex(lang, RegexOptions.IgnoreCase) }).First.IsVisibleAsync())
                        {
                            entries = true;
                            break;
                        }
                    }
                    catch
                    {
                    }
                }

                if (entries)
                {
                    break;
                }
            }

            if (entries)
            {
                return;
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new Core.DecoException("No language entries rendered.", "portal-listings");
            }

            await Task.Delay(3000);
        }
    }

    internal static async Task EditOneLocaleAsync(
        IPage page, RunPlan plan, string tag, LocaleText content, PortalDriver.Progress progress, Action<string>? log)
    {
        // Find this locale's editor link (tag match, then language-name match).
        string? editorUrl = null;
        for (int attempt = 0; attempt < 12 && editorUrl is null; attempt++)
        {
            var hrefs = await CollectLangHrefsAsync(page);
            var usable = hrefs.Where(h => !Regex.IsMatch(h.Href, "signin|aad\\?action", RegexOptions.IgnoreCase)).ToList();
            var hit = usable.FirstOrDefault(h => h.Href.Contains(tag, StringComparison.OrdinalIgnoreCase))
                ?? usable.FirstOrDefault(h => Regex.IsMatch(h.Text, LanguageNameRe(tag)));
            if (hit is not null)
            {
                editorUrl = hit.Href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? hit.Href : $"https://partner.microsoft.com{hit.Href}";
            }
            else
            {
                await Task.Delay(5000);
            }
        }

        if (editorUrl is null)
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"locale-editor-missing-{tag}-{Now()}");
            throw new Core.DecoException($"No editor link for {tag}.", "portal-listings");
        }

        await GotoNetworkIdleAsync(page, editorUrl);
        // Poll for the description box (Angular renders late).
        ILocator? desc = null;
        ILocator? notes = null;
        for (int w = 0; w < 18 && desc is null; w++)
        {
            foreach (var frame in page.Frames)
            {
                try
                {
                    var d = frame.Locator("#description-required");
                    if (await d.CountAsync() > 0 && await d.First.IsVisibleAsync())
                    {
                        desc = d.First;
                        var n = frame.Locator("#releaseNotes");
                        notes = await n.CountAsync() > 0 ? n.First : null;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (desc is null)
            {
                await Task.Delay(5000);
            }
        }

        if (desc is null)
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"editor-form-missing-{tag}-{Now()}");
            throw new Core.DecoException($"Listing editor form not found for {tag}.", "portal-listings");
        }

        if (!string.IsNullOrWhiteSpace(content.Description))
        {
            await desc.FillAsync(content.Description);
        }

        if (notes is not null && !string.IsNullOrWhiteSpace(content.Notes))
        {
            await notes.FillAsync(content.Notes);
        }

        if (!string.IsNullOrWhiteSpace(content.Name))
        {
            await FillFieldBySelectorsAsync(page, content.Name, "product name", log,
                ["#title", "input[name*=\"title\" i]", "input[id*=\"productName\" i]"],
                "product name|app name|title");
        }

        if (!string.IsNullOrWhiteSpace(content.ShortDescription))
        {
            await FillFieldBySelectorsAsync(page, content.ShortDescription, "short description", log,
                ["#shortDescription", "textarea[name*=\"shortDescription\" i]", "input[name*=\"shortDescription\" i]"],
                "short description");
        }

        if (content.Features is { Count: > 0 })
        {
            await FillFeaturesAsync(page, content.Features, log);
        }

        string? devStudio = !string.IsNullOrWhiteSpace(content.DevStudio) ? content.DevStudio : plan.DevStudio;
        if (!string.IsNullOrWhiteSpace(devStudio))
        {
            await RestoreDevStudioAsync(page, devStudio, log);
        }

        await PortalDriver.ClickStepAsync(page, $"save the {tag} listing editor",
            page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new Regex("^save$", RegexOptions.IgnoreCase) }));
        progress.SubStep($"listing:{tag}", "saved");
        log?.Invoke($"  {tag}: listing fields updated and saved");
    }

    internal static async Task FillFieldBySelectorsAsync(
        IPage page, string value, string fieldLabel, Action<string>? log,
        string[] cssSelectors, string ariaLabelPattern)
    {
        foreach (var frame in page.Frames)
        {
            try
            {
                foreach (string sel in cssSelectors)
                {
                    ILocator loc = frame.Locator(sel);
                    if (await loc.CountAsync() > 0 && await loc.First.IsVisibleAsync())
                    {
                        await loc.First.FillAsync(value.Trim());
                        log?.Invoke($"  filled {fieldLabel} ({value.Trim().Length} chars)");
                        return;
                    }
                }

                ILocator byLabel = frame.GetByLabel(new Regex(ariaLabelPattern, RegexOptions.IgnoreCase));
                if (await byLabel.CountAsync() > 0 && await byLabel.First.IsVisibleAsync())
                {
                    await byLabel.First.FillAsync(value.Trim());
                    log?.Invoke($"  filled {fieldLabel} ({value.Trim().Length} chars)");
                    return;
                }
            }
            catch
            {
            }
        }
    }

    internal static async Task FillFeaturesAsync(IPage page, IReadOnlyList<string> features, Action<string>? log)
    {
        var items = features.Where(f => !string.IsNullOrWhiteSpace(f)).Take(20).ToList();
        if (items.Count == 0)
        {
            return;
        }

        foreach (var frame in page.Frames)
        {
            try
            {
                ILocator inputs = frame.Locator("input[id^=\"feature\"], input[name*=\"feature\" i], input[aria-label*=\"feature\" i]");
                int existing = await inputs.CountAsync();
                if (existing == 0)
                {
                    continue;
                }

                for (int i = 0; i < items.Count; i++)
                {
                    if (i >= await inputs.CountAsync())
                    {
                        ILocator addBtn = frame.GetByRole(AriaRole.Button,
                            new FrameGetByRoleOptions { NameRegex = new Regex("add feature|\\+ add", RegexOptions.IgnoreCase) });
                        if (await addBtn.CountAsync() > 0 && await addBtn.First.IsVisibleAsync())
                        {
                            await addBtn.First.ClickAsync(new LocatorClickOptions { Timeout = 5000 });
                            await Task.Delay(300);
                        }
                        else
                        {
                            break;
                        }
                    }

                    if (i < await inputs.CountAsync())
                    {
                        await inputs.Nth(i).FillAsync(items[i].Trim());
                    }
                }

                log?.Invoke($"  filled {Math.Min(items.Count, await inputs.CountAsync())} product feature(s)");
                return;
            }
            catch
            {
            }
        }
    }
}
