using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevCli.Infrastructure;

/// <summary>
/// Dedicated Partner Center BASE-PRICE driver. Reads the base price through
/// JS that understands both native selects and the custom che-select /
/// listbox controls, sets currency + retail price, saves, reads back and
/// verifies. Every step screenshots into the run dir; diagnose mode is
/// strictly read-only (JS reads + screenshots, zero clicks).
/// </summary>
public static partial class PortalPricing
{
    // he-select drive internals (partial class; types + entry point in PortalPricing.cs).
    /// <summary>
    /// Opens an he-select dropdown (container click, toggle-click fallback)
    /// until its local option pool grows past a single collapsed entry.
    /// Returns the latest read (options may live in a body overlay — callers
    /// fall back to the global pool, which the reader also collects).
    /// </summary>
    internal static async Task<BasePrice> OpenHeSelectAsync(
        IPage page, string label, Func<BasePrice, List<string>> localOf, Action<string>? log)
    {
        BasePrice state = await ReadBasePriceAsync(page);
        int initial = localOf(state).Count;
        for (int i = 0; i < 4 && localOf(state).Count <= initial && localOf(state).Count <= 1; i++)
        {
            string res;
            if (i % 2 == 0)
            {
                res = await page.EvaluateAsync<string>(OpenSelectJs, label);
            }
            else
            {
                string shown = label == "Currency" ? state.Currency : state.Price;
                res = string.IsNullOrWhiteSpace(shown) ? "no-target"
                    : await ClickTextAsync(page, Core.PortalPriceMatch.Normalize(shown));
            }

            await Task.Delay(2000);
            log?.Invoke($"  open '{label}' try {i + 1}: {res}");
            state = await ReadBasePriceAsync(page);
        }

        return state;
    }

    internal static async Task SelectCurrencyAsync(IPage page, Plan plan, Action<string>? log)
    {
        // Strategy 1: native select in a currency context.
        foreach (var sel in await page.Locator("select").AllAsync())
        {
            string ctx;
            try
            {
                ctx = await sel.EvaluateAsync<string>(
                    "el => { let t=''; for (let d=0; d<4 && el; d++){ el=el.parentElement; if(!el) break; t += ' ' + ((el.innerText||'').replace(/\\s+/g,' ')); } return t.slice(0,500); }");
            }
            catch
            {
                continue;
            }

            if (ctx.Contains("currency", StringComparison.OrdinalIgnoreCase))
            {
                string[] texts;
                try
                {
                    texts = await sel.EvaluateAsync<string[]>(
                        "el => [...el.options].map(o => (o.text||'').replace(/[\\s\\u00a0]+/g,' ').trim())");
                }
                catch
                {
                    continue;
                }

                string? match = Core.PortalPriceMatch.TryMatchCurrency(texts, plan.Currency);
                if (match is null)
                {
                    throw new Core.DecoException(
                        $"Currency '{plan.Currency}' not among native options [{string.Join(" | ", texts)}].",
                        "portal-price-option");
                }

                log?.Invoke($"  currency: native select → '{match}'");
                await sel.SelectOptionAsync(new SelectOptionValue { Label = match });
                await Task.Delay(2500);
                return;
            }
        }

        // Strategy 2: labeled/he-select custom control — explicit open, match
        // against local options (global pool fallback), pick, read-back assert.
        BasePrice before = await ReadBasePriceAsync(page);
        if (string.IsNullOrWhiteSpace(before.Currency)
            && before.CurrencyOptions.Count == 0 && before.AllOptions.Count == 0)
        {
            throw new Core.DecoException("Currency control not readable (no native select, no labeled control, no options anywhere).", "portal-price-control");
        }

        BasePrice opened = await OpenHeSelectAsync(page, "Currency", s => s.CurrencyOptions, log);
        List<string> copts = opened.CurrencyOptions.Count > 0 ? opened.CurrencyOptions : opened.AllOptions;

        log?.Invoke($"  currency options: [{string.Join(" | ", copts)}]");
        string? pick = Core.PortalPriceMatch.TryMatchCurrency(copts, plan.Currency);
        if (pick is null)
        {
            throw new Core.DecoException(
                $"Currency '{plan.Currency}' not among options [{string.Join(" | ", copts)}].",
                "portal-price-option");
        }

        log?.Invoke($"  currency: picking '{pick}'");
        string clicked = await ClickTextAsync(page, Core.PortalPriceMatch.Normalize(pick));
        log?.Invoke($"  currency pick: {clicked}");
        if (clicked == "not-found")
        {
            throw new Core.DecoException($"Currency option '{pick}' vanished before the click.", "portal-price-option");
        }

        BasePrice after = await ReadBasePriceAsync(page);
        if (Core.PortalPriceMatch.TryMatchCurrency([after.Currency], plan.Currency) is null)
        {
            throw new Core.DecoException(
                $"Currency did not stick: want '{plan.Currency}', control shows '{after.Currency}'.",
                "portal-price-verify");
        }

        log?.Invoke($"  currency: now '{after.Currency}'");
    }

    public const string ScrollTextJs = """
        (want) => {
          const norm = (s) => (s || '').replace(/[\s ]+/g, ' ').trim();
          const els = [...document.querySelectorAll('he-select[label="Retail price"] he-option')];
          const hit = els.find(e => norm(e.innerText) === want);
          if (!hit) return 'not-found';
          try { hit.scrollIntoView({ block: 'center' }); return 'scrolled'; }
          catch (e) { return 'scroll-threw:' + e; }
        }
        """;

    /// <summary>
    /// Fills the retail filter with ONE text (input if rendered, keystrokes
    /// otherwise). Callers try locale variants and check visibility between.
    /// </summary>
    internal static async Task FillFilterAsync(IPage page, string text, Action<string>? log)
    {
        try
        {
            var inputs = page.Locator("he-select[label=\"Retail price\"] input");
            int n = await inputs.CountAsync();
            if (n > 0)
            {
                await inputs.First.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                await inputs.First.FillAsync(text, new LocatorFillOptions { Timeout = 10000 });
                log?.Invoke($"  price filter: typed '{text}'");
            }
            else
            {
                var sel = page.Locator("he-select[label=\"Retail price\"]");
                await sel.First.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                await sel.First.PressSequentiallyAsync(text, new LocatorPressSequentiallyOptions { Timeout = 10000 });
                log?.Invoke($"  price filter (keys): typed '{text}'");
            }

            await Task.Delay(4000);
        }
        catch (Exception ex)
        {
            log?.Invoke($"  price filter hiccup ({ex.Message}) — the option read decides");
        }
    }

    internal static bool TargetVisible(BasePrice state, string want) =>
        Core.PortalPriceMatch.TryMatchComposedPrice(
            state.VisiblePriceRawOptions, state.PricePrefix, want) is not null;

    internal static async Task SelectPriceAsync(IPage page, Plan plan, Action<string>? log)
    {
        BasePrice before = await ReadBasePriceAsync(page);
        if (string.IsNullOrWhiteSpace(before.Price) && string.IsNullOrWhiteSpace(before.Currency)
            && before.PriceOptions.Count == 0 && before.PriceRawOptions.Count == 0 && before.AllOptions.Count == 0)
        {
            throw new Core.DecoException("Retail price control not readable (no value, no options anywhere).", "portal-price-control");
        }

        // Explicit open (container clicks — the trigger text vanishes once
        // open, so no text-toggle here), then type-ahead if the tier list
        // still hasn't rendered, then match + pick + read-back assert.
        BasePrice opened = await ReadBasePriceAsync(page);
        bool heSelect = false;
        for (int i = 0; i < 2 && opened.PriceRawOptions.Count <= 1; i++)
        {
            string res = await page.EvaluateAsync<string>(OpenSelectJs, "Retail price");
            if (res == "opened")
            {
                heSelect = true;
            }
            if (res == "no-select" && !string.IsNullOrWhiteSpace(opened.Price))
            {
                // No he-select (older/custom controls): toggle via the
                // currently displayed value instead.
                res = await ClickTextAsync(page, Core.PortalPriceMatch.Normalize(opened.Price));
                opened = await ReadBasePriceAsync(page);
            }
            else
            {
                await Task.Delay(2500);
                opened = await ReadBasePriceAsync(page);
            }

            log?.Invoke($"  open 'Retail price' try {i + 1}: {res}");
        }

        // Patient poll: the per-currency tier fetch can lag the open by many
        // seconds. A list that renders on its own needs no filter (and no
        // filter text means nothing can shadow the pick at save time).
        for (int w = 0; w < 6 && opened.PriceRawOptions.Count <= 1; w++)
        {
            await Task.Delay(5000);
            opened = await ReadBasePriceAsync(page);
        }

        if (opened.PriceRawOptions.Count > 1)
        {
            log?.Invoke("  tier list rendered without filter");
        }

        if (opened.PriceRawOptions.Count <= 1)
        {
            // Render trigger: the want's own number token first, the
            // separator-swapped variant second — a locale-wrong filter hides
            // the target, so visibility (not DOM presence) decides.
            string token = new(Core.PortalPriceMatch.Normalize(plan.Price)
                .Where(c => char.IsDigit(c) || c == '.' || c == ',').ToArray());
            if (!string.IsNullOrWhiteSpace(token))
            {
                await FillFilterAsync(page, token, log);
                opened = await ReadBasePriceAsync(page);
                log?.Invoke($"  price visible options: [{string.Join(" | ", opened.VisiblePriceRawOptions.Take(12))}{(opened.VisiblePriceRawOptions.Count > 12 ? " | ..." : string.Empty)}]");
                if (!TargetVisible(opened, plan.Price))
                {
                    string swapped = Core.PortalPriceMatch.SwapSeparators(token);
                    if (swapped != token)
                    {
                        await FillFilterAsync(page, swapped, log);
                        opened = await ReadBasePriceAsync(page);
                        log?.Invoke($"  price visible options (swapped): [{string.Join(" | ", opened.VisiblePriceRawOptions.Take(12))}{(opened.VisiblePriceRawOptions.Count > 12 ? " | ..." : string.Empty)}]");
                    }
                }
            }
        }

        List<string> raws = opened.PriceRawOptions.Count > 0 ? opened.PriceRawOptions : opened.AllOptions;
        log?.Invoke($"  price options (raw): [{string.Join(" | ", raws)}] prefix='{opened.PricePrefix}'");

        string? pick = Core.PortalPriceMatch.TryMatchComposedPrice(raws, opened.PricePrefix, plan.Price);
        if (pick is null)
        {
            throw new Core.DecoException(
                $"Price '{plan.Price}' not among options (raw [{string.Join(" | ", raws)}], prefix '{opened.PricePrefix}').",
                "portal-price-option");
        }

        log?.Invoke($"  price: picking '{pick}'");
        string clicked;
        if (heSelect)
        {
            // Keyboard commit first (component-native path): focus the filter,
            // step to the match, commit with Enter. A mouse click only paints
            // the marker; only the component's own commit reaches the model.
            bool kbCommitted = false;
            try
            {
                var inputs = page.Locator("he-select[label=\"Retail price\"] input");
                if (await inputs.CountAsync() > 0)
                {
                    await inputs.First.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                    await page.Keyboard.PressAsync("ArrowDown");
                    await Task.Delay(1000);
                    await page.Keyboard.PressAsync("Enter");
                    await Task.Delay(2500);
                    BasePrice kb = await ReadBasePriceAsync(page);
                    kbCommitted = Core.PortalPriceMatch.TryMatchPrice([kb.Price], plan.Price) is not null;
                    log?.Invoke($"  price keyboard commit: marker='{kb.Price}' committed={kbCommitted}");
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"  price keyboard commit hiccup ({ex.Message.Split('\n')[0]})");
            }

            if (kbCommitted)
            {
                clicked = "clicked:keyboard";
            }
            else
            {
                // Mouse fallback: scroll into view (layout only), then a real
                // trusted click on the option.
                try
                {
                    string normPick = Core.PortalPriceMatch.Normalize(pick);
                    log?.Invoke($"  price scroll: {await page.EvaluateAsync<string>(ScrollTextJs, normPick)}");
                    await Task.Delay(1000);
                    var opt = page.Locator("he-select[label=\"Retail price\"] he-option",
                        new PageLocatorOptions
                        {
                            HasTextRegex = new Regex(Core.PortalPriceMatch.OptionTextPattern(normPick)),
                        });
                    await opt.First.ClickAsync(new LocatorClickOptions { Timeout = 15000 });
                    await Task.Delay(2500);
                    clicked = "clicked:real";
                }
                catch (Exception ex)
                {
                    log?.Invoke($"  price real-click failed ({ex.Message.Split('\n')[0]}) — JS fallback");
                    clicked = await ClickTextAsync(page, Core.PortalPriceMatch.Normalize(pick));
                }
            }
        }
        else
        {
            clicked = await ClickTextAsync(page, Core.PortalPriceMatch.Normalize(pick));
        }

        log?.Invoke($"  price pick: {clicked}");
        if (clicked == "not-found")
        {
            throw new Core.DecoException($"Price option '{pick}' vanished before the click.", "portal-price-option");
        }

        // Commit the combobox selection WITHOUT Enter (on a freeform control
        // Enter converts the pick back into typed text, which the server then
        // drops): Tab out, then a REAL trusted click on neutral page text so
        // focus genuinely leaves the control. A synthetic JS click does not
        // move focus, so it cannot commit.
        try
        {
            await page.Keyboard.PressAsync("Tab");
            await Task.Delay(1500);
            var neutral = page.GetByText("Base price", new PageGetByTextOptions { Exact = true });
            string blurred;
            if (await neutral.CountAsync() > 0)
            {
                await neutral.First.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                blurred = "clicked:real-neutral";
            }
            else
            {
                blurred = await ClickTextAsync(page, "Base price");
            }

            log?.Invoke($"  price blur: {blurred}");
            await Task.Delay(2000);
        }
        catch (Exception ex)
        {
            log?.Invoke($"  price blur hiccup ({ex.Message.Split('\n')[0]}) — the read-back decides");
        }

        BasePrice afterPrice = await ReadBasePriceAsync(page);
        if (Core.PortalPriceMatch.TryMatchPrice([afterPrice.Price], plan.Price) is null)
        {
            throw new Core.DecoException(
                $"Price did not stick: want '{plan.Price}', control shows '{afterPrice.Price}'.",
                "portal-price-verify");
        }

        log?.Invoke($"  price: now '{afterPrice.Price}'");
    }

    internal static async Task<bool> SaveAsync(IPage page, Action<string>? log)
    {
        // The draft save is an input[type=submit][value="Save draft"], not a
        // <button> — role-based lookup (which maps submit inputs) first, raw
        // input selector second. The button enables only once dirty.
        ILocator save = page.GetByRole(AriaRole.Button,
            new PageGetByRoleOptions { NameRegex = new Regex("^save( draft)?$", RegexOptions.IgnoreCase) });
        bool visible = false;
        try
        {
            await save.First.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 15000,
            });
            visible = true;
        }
        catch
        {
        }

        if (!visible)
        {
            var inp = page.Locator("input#saveButtonPricing, input[value=\"Save draft\"], input[type=\"submit\"]");
            try
            {
                if (await inp.CountAsync() > 0)
                {
                    save = inp.First;
                    visible = await save.IsVisibleAsync();
                }
            }
            catch
            {
            }
        }

        if (!visible)
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"portal-price-save-missing-{Now()}");
            throw new Core.DecoException("Save draft control not found (tried role=button 'save draft', input#saveButtonPricing).", "portal-control-missing");
        }

        for (int i = 0; i < 6; i++)
        {
            try
            {
                if (await save.IsEnabledAsync())
                {
                    break;
                }
            }
            catch
            {
            }

            await Task.Delay(2500);
        }

        await PortalDriver.ClickStepAsync(page, "save pricing draft", save);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        bool saved = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(5000);
            string body;
            try
            {
                body = await page.Locator("body").InnerTextAsync() ?? string.Empty;
            }
            catch
            {
                continue;
            }

            if (body.Contains("saved", StringComparison.OrdinalIgnoreCase)
                || body.Contains("save successful", StringComparison.OrdinalIgnoreCase)
                || body.Contains("changes saved", StringComparison.OrdinalIgnoreCase))
            {
                saved = true;
                break;
            }
        }

        log?.Invoke(saved ? "  save: confirmed (saved signal on page)" : "  save: no saved toast seen — verifying by read-back");
        return saved;
    }

    internal sealed record SubmitOutcome(bool Submitted, string Note);

    /// <summary>
    /// Clicks "Submit for certification" on the submission overview. This is
    /// the operation that translates portal-side selections (which the API
    /// never sees — split-brain) into a committed submission. Classifies the
    /// outcome from page signals; anything but clear success throws loud.
    /// </summary>
    internal static async Task<SubmitOutcome> SubmitForCertificationAsync(
        IPage page, Plan plan, string runDir, Action<string>? log)
    {
        string overview = $"{plan.SiteConfig.ProductBase}/{plan.StoreId}/submissions/{plan.SubmissionId}";
        await PortalSubmission.GotoNetworkIdleAsync(page, overview);
        await ShotAsync(page, runDir, "06-before-submit", log);
        var btn = page.GetByRole(AriaRole.Button,
            new PageGetByRoleOptions { NameRegex = new Regex("submit for certification", RegexOptions.IgnoreCase) });
        bool found = false;
        try
        {
            await btn.First.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 20000,
            });
            found = true;
        }
        catch
        {
        }

        if (!found)
        {
            await PortalDriver.InventoryAsync(page);
            await PortalDriver.ArtifactAsync(page, $"portal-submit-missing-{Now()}");
            throw new Core.DecoException(
                $"No 'Submit for certification' button at {overview} (see 06-before-submit.png).",
                "portal-control-missing");
        }

        await PortalDriver.ClickStepAsync(page, "submit for certification", btn.First);
        await Task.Delay(10000);
        await ShotAsync(page, runDir, "07-after-submit", log);
        string body;
        try
        {
            body = await page.Locator("body").InnerTextAsync() ?? string.Empty;
        }
        catch
        {
            body = string.Empty;
        }

        Match bad = Regex.Match(body, "CommitFailed|InvalidState|cannot commit|failed to submit|not submitted",
            RegexOptions.IgnoreCase);
        if (bad.Success)
        {
            int at = Math.Max(0, bad.Index - 120);
            string snippet = body.Substring(at, Math.Min(300, body.Length - at))
                .Replace('\n', ' ').Replace('\r', ' ').Trim();
            return new SubmitOutcome(false, $"portal refused: {snippet}");
        }

        if (Regex.IsMatch(body, "certification|in review|submitted for|submission complete",
            RegexOptions.IgnoreCase))
        {
            return new SubmitOutcome(true, "success signals on page");
        }

        return new SubmitOutcome(false, "unclear outcome — see 07-after-submit.png");
    }
}
