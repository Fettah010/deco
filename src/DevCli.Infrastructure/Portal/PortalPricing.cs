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
    public sealed record Plan(
        string StoreId,
        string SubmissionId,
        string Currency,
        string Price,
        string ProfileDir,
        bool Apply,
        bool Submit,
        bool AutoConfirm,
        bool Headed,
        bool NoLoginAssist,
        int LoginTimeoutSec,
        string RunDir,
        bool SkipLogin,
        string AvailabilityUrlOverride,
        PortalSubmission.Site SiteConfig,
        string Engine = "auto");

    public sealed record BasePrice(
        string Currency, string Price,
        string CurrencyStrategy, string PriceStrategy,
        List<string> PriceOptions, List<string> CurrencyOptions,
        string PricePrefix, List<string> PriceRawOptions, List<string> VisiblePriceRawOptions,
        List<string> AllOptions);

    public sealed record RunResult(
        string RunDir, string ManifestPath,
        BasePrice Baseline, BasePrice? Final,
        bool Saved, bool SaveSignal, bool Submitted, string SubmitNote,
        List<string> Steps, List<string> Shots);

    public const string ReadBasePriceJs = """
        () => {
          const norm = (s) => (s || '').replace(/[\s ]+/g, ' ').trim();
          const out = { currency: '', price: '', cstrat: '', pstrat: '', prefix: '', options: [], coptions: [], praw: [], visraw: [], alloptions: [] };
          const ctxText = (el, depth) => {
            let t = ''; let e = el;
            for (let d = 0; d < depth && e; d++) { e = e.parentElement; if (!e) break; t += ' ' + norm(e.innerText || ''); }
            return t.slice(0, 500);
          };
          for (const sel of document.querySelectorAll('select')) {
            if (/currency/i.test(ctxText(sel, 4))) {
              const t = norm(sel.options[sel.selectedIndex]?.text || sel.value || '');
              if (t) { out.currency = t; out.cstrat = 'native-select'; out.coptions = [...sel.options].map(o => norm(o.text)).filter(x => x); break; }
            }
          }
          // he-select controls (label attr, he-option children, selected via
          // aria-selected; the retail control prefixes a slot="start" symbol).
          // A collapsed he-select re-rendered after save carries the current
          // value in its `value` attribute and drops aria-selected="true", so
          // fall back to that attribute (retail) or the matching option value
          // (currency) instead of reporting an empty selection.
          for (const hs of document.querySelectorAll('he-select')) {
            const lab = norm(hs.getAttribute('label') || hs.getAttribute('aria-label') || '');
            const selOpt = hs.querySelector('he-option[aria-selected="true"], he-option[selected]');
            const selText = norm(selOpt ? selOpt.innerText : '');
            const local = [...hs.querySelectorAll('he-option')].map(o => norm(o.innerText)).filter(t => t);
            const attrValue = norm(hs.getAttribute('value') || hs.value || '');
            if (/^currency$/i.test(lab)) {
              let curText = selText;
              if (!curText && attrValue) {
                const byVal = [...hs.querySelectorAll('he-option')].find(o => norm(o.getAttribute('value') || o.value || '') === attrValue);
                if (byVal) curText = norm(byVal.innerText);
              }
              if (curText) { out.currency = curText; out.cstrat = 'he-select'; }
              out.coptions = local;
            }
            if (/retail price/i.test(lab)) {
              const slot = hs.querySelector('[slot="start"]');
              const prefix = norm(slot ? slot.innerText : '');
              out.prefix = prefix;
              if (selText) { out.price = norm(prefix + ' ' + selText); out.pstrat = 'he-select'; }
              else if (attrValue) { out.price = norm(prefix + ' ' + attrValue); out.pstrat = 'he-select-value'; }
              out.options = local.map(t => norm(prefix + ' ' + t)).filter(t => t);
              out.praw = local;
              const isVis = (el) => {
                try {
                  const r = el.getBoundingClientRect();
                  const cs = getComputedStyle(el);
                  return r.width > 0 && r.height > 0 && cs.visibility !== 'hidden' && cs.display !== 'none';
                } catch { return false; }
              };
              out.visraw = [...hs.querySelectorAll('he-option')].filter(isVis).map(o => norm(o.innerText)).filter(t => t);
            }
          }
          // Global option pool (covers body-level overlays + shadow roots).
          const seen = new Set();
          const walk = (root) => {
            for (const o of root.querySelectorAll('he-option, [role="option"], option')) {
              const t = norm(o.innerText);
              if (t && !seen.has(t)) { seen.add(t); out.alloptions.push(t); }
            }
            for (const el of root.querySelectorAll('*')) { if (el.shadowRoot) walk(el.shadowRoot); }
          };
          try { walk(document); } catch {}
          if (!out.currency) {
            for (const c of document.querySelectorAll('che-select, [role="combobox"]')) {
              const lab = norm(c.getAttribute('label') || c.getAttribute('aria-label') || '');
              if (/^currency$/i.test(lab)) {
                const first = norm((c.innerText || '').split('\n')[0]);
                if (first) {
                  out.currency = first; out.cstrat = 'labeled-control';
                  out.coptions = [...c.querySelectorAll('[role="option"], option, .che-option, li')].map(o => norm(o.innerText)).filter(x => x && x !== first);
                  break;
                }
              }
            }
          }
          const lbs = [...document.querySelectorAll('[role="listbox"]')];
          const lb = lbs.find(e => /retail price/i.test(e.getAttribute('aria-label') || ''));
          if (lb) {
            const opts = [...lb.querySelectorAll('[role="option"]')].map(o => norm(o.innerText)).filter(t => t);
            out.options = opts;
            const sel = lb.querySelector('[aria-selected="true"], .selected, .active');
            if (sel) { out.price = norm(sel.innerText); out.pstrat = 'listbox-selected'; }
            else if (opts.length === 0) { out.price = norm(lb.innerText); out.pstrat = 'collapsed-trigger'; }
          }
          if (!out.price) {
            const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
            let labelNode = null;
            while (walker.nextNode()) {
              if (/retail price/i.test(walker.currentNode.nodeValue || '')) { labelNode = walker.currentNode; break; }
            }
            if (labelNode) {
              let box = labelNode.parentElement;
              for (let d = 0; d < 6 && box && box !== document.body; d++) box = box.parentElement;
              const cands = [];
              const w2 = document.createTreeWalker(box || document.body, NodeFilter.SHOW_TEXT);
              while (w2.nextNode()) {
                const t = norm(w2.currentNode.nodeValue || '');
                if (t.length > 0 && t.length < 40 && /[$€£¥]\s*\d/.test(t)) cands.push(t);
              }
              if (cands.length > 0) { out.price = cands[0]; out.pstrat = 'label-proximity'; }
            }
          }
          return JSON.stringify(out);
        }
        """;

    public const string ClickTextJs = """
        (want) => {
          const norm = (s) => (s || '').replace(/[\s ]+/g, ' ').trim();
          const scopeSel = '.price-tier-selection, [role="listbox"], che-select, he-select';
          const inScope = (el) => el && el.closest && el.closest(scopeSel);
          const isOption = (el) => el && ((el.tagName === 'HE-OPTION' || el.tagName === 'OPTION') || (el.getAttribute && el.getAttribute('role') === 'option'));
          const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
          const cands = [];
          while (walker.nextNode()) {
            if (norm(walker.currentNode.nodeValue) === want) {
              let el = walker.currentNode.parentElement;
              while (el && el !== document.body && norm(el.innerText) !== want) el = el.parentElement;
              if (el && el !== document.body) cands.push(el);
            }
          }
          if (cands.length === 0) return 'not-found';
          cands.sort((a, b) => ((inScope(a) ? 0 : 1) - (inScope(b) ? 0 : 1)) || ((isOption(a) ? 0 : 1) - (isOption(b) ? 0 : 1)));
          const el = cands[0];
          try { el.scrollIntoView({ block: 'center' }); } catch {}
          try { el.click(); return 'clicked:' + (el.tagName || '?') + '#' + (el.id || ''); }
          catch (e) { return 'click-threw:' + e; }
        }
        """;

    public const string OpenSelectJs = """
        (label) => {
          const norm = (s) => (s || '').replace(/[\s ]+/g, ' ').trim();
          const hs = [...document.querySelectorAll('he-select')].find(e => norm(e.getAttribute('label') || '') === label);
          if (!hs) return 'no-select';
          try { hs.scrollIntoView({ block: 'center' }); } catch {}
          try { hs.click(); return 'opened'; }
          catch (e) { return 'click-threw:' + e; }
        }
        """;

    public static string AvailabilityUrl(Plan plan) =>
        string.IsNullOrWhiteSpace(plan.AvailabilityUrlOverride)
            ? $"{plan.SiteConfig.ProductBase}/{plan.StoreId}/submissions/{plan.SubmissionId}/availability"
            : plan.AvailabilityUrlOverride;

    public static async Task<BasePrice> ReadBasePriceAsync(IPage page)
    {
        string json = await page.EvaluateAsync<string>(ReadBasePriceJs);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        var options = new List<string>();
        if (root.TryGetProperty("options", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in arr.EnumerateArray())
            {
                if (o.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(o.GetString()))
                {
                    options.Add(o.GetString()!);
                }
            }
        }

        var coptions = new List<string>();
        if (root.TryGetProperty("coptions", out var carr) && carr.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in carr.EnumerateArray())
            {
                if (o.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(o.GetString()))
                {
                    coptions.Add(o.GetString()!);
                }
            }
        }

        var alloptions = new List<string>();
        if (root.TryGetProperty("alloptions", out var aarr) && aarr.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in aarr.EnumerateArray())
            {
                if (o.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(o.GetString()))
                {
                    alloptions.Add(o.GetString()!);
                }
            }
        }

        var praw = new List<string>();
        if (root.TryGetProperty("praw", out var prawArr) && prawArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in prawArr.EnumerateArray())
            {
                if (o.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(o.GetString()))
                {
                    praw.Add(o.GetString()!);
                }
            }
        }

        var visraw = new List<string>();
        if (root.TryGetProperty("visraw", out var visArr) && visArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in visArr.EnumerateArray())
            {
                if (o.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(o.GetString()))
                {
                    visraw.Add(o.GetString()!);
                }
            }
        }

        return new BasePrice(
            Str(root, "currency"), Str(root, "price"),
            Str(root, "cstrat"), Str(root, "pstrat"),
            options.Distinct().ToList(), coptions.Distinct().ToList(),
            Str(root, "prefix"), praw.Distinct().ToList(), visraw.Distinct().ToList(),
            alloptions.Distinct().ToList());
    }

    public static async Task<string> ShotAsync(IPage page, string runDir, string name, Action<string>? log = null)
    {
        Directory.CreateDirectory(runDir);
        string path = Path.Combine(runDir, $"{name}.png");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = path });
        log?.Invoke($"  shot: {path}");
        return path;
    }

    internal static async Task<string> ClickTextAsync(IPage page, string normalizedText)
    {
        string res = await page.EvaluateAsync<string>(ClickTextJs, normalizedText);
        await Task.Delay(2500);
        return res;
    }

    /// <summary>Full run: login → pricing page → baseline → (diagnose | apply+verify) → (portal submit). Throws DecoException with artifacts on any gate failure.</summary>
    public static async Task<RunResult> RunAsync(Plan plan, Action<string>? log = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(plan.RunDir);
        string progressFile = Path.Combine(plan.RunDir, "steps.jsonl");
        int total = !plan.Apply ? 3 : (plan.Submit ? 8 : 7);
        var progress = new PortalDriver.Progress(total, progressFile);
        var steps = new List<string>();
        var shots = new List<string>();
        var manifest = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["storeId"] = plan.StoreId,
            ["submissionId"] = plan.SubmissionId,
            ["currency"] = plan.Currency,
            ["price"] = plan.Price,
            ["apply"] = plan.Apply,
            ["startedUtc"] = DateTime.UtcNow.ToString("o"),
            ["steps"] = steps,
        };
        void StepDone(string name)
        {
            steps.Add(name);
            progress.Done();
        }

        async Task WriteManifestAsync()
        {
            manifest["finishedUtc"] = DateTime.UtcNow.ToString("o");
            manifest["progressFile"] = progressFile;
            await File.WriteAllTextAsync(Path.Combine(plan.RunDir, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        }

        PortalDriver.Session? session = null;
        try
        {
            session = await PortalDriver.LaunchAsync(plan.ProfileDir, plan.Headed, trace: true, log, ct, plan.Engine);
            IPage page = session.Page;
            manifest["engine"] = session.Engine;

            progress.Step("login");
            if (plan.SkipLogin)
            {
                log?.Invoke("  login: skipped (--skip-login)");
            }
            else
            {
                Func<Task> close = session.Close;
                (page, close) = await PortalDriver.EnsureAuthenticatedAsync(
                    page, close, plan.ProfileDir, plan.Headed, plan.NoLoginAssist,
                    plan.LoginTimeoutSec, plan.Engine, PortalSession.DashboardUrl, log);
                session = new PortalDriver.Session(page, close, session.Engine, session.TracePath, session.FlushStorage);
            }

            StepDone("login-ok");
            shots.Add(await ShotAsync(page, plan.RunDir, "01-dashboard", log));

            progress.Step("pricing page");
            await PortalSubmission.GotoNetworkIdleAsync(page, AvailabilityUrl(plan));
            shots.Add(await ShotAsync(page, plan.RunDir, "02-pricing-before", log));
            StepDone("pricing-open");

            progress.Step("read baseline");
            BasePrice baseline = await ReadBasePriceAsync(page);
            log?.Invoke($"  baseline: currency='{baseline.Currency}' price='{baseline.Price}' (via {baseline.CurrencyStrategy}/{baseline.PriceStrategy})");
            manifest["baseline"] = new { currency = baseline.Currency, price = baseline.Price };
            if (string.IsNullOrWhiteSpace(baseline.Price) && string.IsNullOrWhiteSpace(baseline.Currency))
            {
                await PortalDriver.InventoryAsync(page);
                await PortalDriver.ArtifactAsync(page, $"portal-price-unreadable-{Now()}");
                throw new Core.DecoException("Base price unreadable (no currency, no retail-price value) — refusing to continue blind.", "portal-price");
            }

            if (string.IsNullOrWhiteSpace(baseline.Price))
            {
                log?.Invoke("  baseline price empty (currency readable) — apply will set it explicitly.");
            }

            StepDone("baseline-read");

            if (!plan.Apply)
            {
                await WriteManifestAsync();
                log?.Invoke($"Diagnose complete (read-only, no clicks). Run dir: {plan.RunDir}");
                return new RunResult(plan.RunDir, Path.Combine(plan.RunDir, "manifest.json"), baseline, null, false, false, false, string.Empty, steps, shots);
            }

            PortalDriver.Checkpoint("Apply base price",
                $"Submission {plan.SubmissionId}: set Currency '{plan.Currency}' + Retail price '{plan.Price}' (was '{baseline.Currency}' / '{baseline.Price}'), then Save. Screenshots land in {plan.RunDir}.",
                plan.AutoConfirm);

            progress.Step("set currency");
            await SelectCurrencyAsync(page, plan, log);
            shots.Add(await ShotAsync(page, plan.RunDir, "03-currency-set", log));
            StepDone("currency-set");

            progress.Step("set price");
            await SelectPriceAsync(page, plan, log);
            shots.Add(await ShotAsync(page, plan.RunDir, "04-price-set", log));
            StepDone("price-set");

            progress.Step("save");
            bool saveSignal = await SaveAsync(page, log);
            // Save draft posts back and may route away: if we landed
            // elsewhere, return to the pricing section; if the URL is
            // unchanged, just settle — the read-back must be meaningful.
            string target = AvailabilityUrl(plan);
            static string Canon(string u) => u.Split('#')[0].TrimEnd('/');
            if (!string.Equals(Canon(page.Url), Canon(target), StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke("  save routed away — returning to the pricing section...");
                await PortalSubmission.GotoNetworkIdleAsync(page, target);
            }
            else
            {
                try
                {
                    await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions { Timeout = 15000 });
                }
                catch
                {
                }

                await Task.Delay(3000);
            }

            shots.Add(await ShotAsync(page, plan.RunDir, "05-after-save", log));
            StepDone("saved");

            progress.Step("verify read-back");
            BasePrice final = await ReadBasePriceAsync(page);
            log?.Invoke($"  read-back: currency='{final.Currency}' price='{final.Price}'");
            manifest["final"] = new { currency = final.Currency, price = final.Price };
            bool currencyOk = Core.PortalPriceMatch.TryMatchCurrency([final.Currency], plan.Currency) is not null;
            bool priceOk = Core.PortalPriceMatch.TryMatchPrice([final.Price], plan.Price) is not null;
            if (!currencyOk || !priceOk)
            {
                await PortalDriver.ArtifactAsync(page, $"portal-price-verify-fail-{Now()}");
                throw new Core.DecoException(
                    $"Read-back mismatch: want '{plan.Currency}'/'{plan.Price}', page shows '{final.Currency}'/'{final.Price}'.",
                    "portal-price-verify");
            }

            log?.Invoke("  verify: read-back matches — pricing is set.");
            StepDone("verified");
            manifest["saved"] = true;
            manifest["saveSignal"] = saveSignal;

            bool submitted = false;
            string submitNote = string.Empty;
            if (plan.Submit)
            {
                progress.Step("submit for certification");
                PortalDriver.Checkpoint("Submit for certification",
                    $"Submission {plan.SubmissionId}: submit the draft with verified base price '{final.Currency}' / '{final.Price}'. This starts certification and translates the portal-side pricing into the submission.",
                    plan.AutoConfirm);
                SubmitOutcome outcome = await SubmitForCertificationAsync(page, plan, plan.RunDir, log);
                submitted = outcome.Submitted;
                submitNote = outcome.Note;
                manifest["submitted"] = submitted;
                manifest["submitNote"] = submitNote;
                if (!submitted)
                {
                    await WriteManifestAsync();
                    throw new Core.DecoException(
                        $"Submit did not complete: {submitNote} (run dir {plan.RunDir}).",
                        "portal-submit");
                }

                StepDone("submitted");
            }

            await WriteManifestAsync();
            log?.Invoke($"Pricing run complete. Manifest: {Path.Combine(plan.RunDir, "manifest.json")}");
            return new RunResult(plan.RunDir, Path.Combine(plan.RunDir, "manifest.json"), baseline, final, true, saveSignal, submitted, submitNote, steps, shots);
        }
        catch
        {
            if (session is not null)
            {
                try
                {
                    await PortalDriver.ArtifactAsync(session.Page, "portal-price-failed");
                }
                catch
                {
                }
            }

            throw;
        }
        finally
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
        }
    }

    internal static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
