using CloakBrowser;
using Microsoft.Playwright;

namespace DevCli.Infrastructure;

/// <summary>
/// Browser engine primitives for Partner Center automation (port of
/// Scripts/portal/lib.mjs): CloakBrowser-first stealth launch with msedge
/// fallback, tracing, checkpoints, failure artifacts (screenshot + DOM),
/// control inventory, verified click steps, section-URL mapping, login
/// waiting/assist, and JSONL progress. Headless-first everywhere; a headed
/// window appears only for manual login assist (closes itself after).
/// </summary>
public static class PortalDriver
{
    public sealed record Session(IPage Page, Func<Task> Close, string Engine, string TracePath, Func<Task>? FlushStorage = null);

    public static bool IsMissingBrowserError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        return message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase)
            || message.Contains("playwright install", StringComparison.OrdinalIgnoreCase)
            || message.Contains("driver not found", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Failed to find", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLoginWall(string? url, string? title)
    {
        url ??= string.Empty;
        title ??= string.Empty;
        return System.Text.RegularExpressions.Regex.IsMatch(
                url,
                "login\\.microsoftonline\\.com|login\\.live\\.com|account\\.microsoft\\.com|/signin|/aad\\?action",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            || title.Contains("sign in", StringComparison.OrdinalIgnoreCase);
    }

    public static string FailDir =>
        Path.Combine(Path.GetTempPath(), "deco-portal-fail");

    /// <summary>Prunes our failure artifacts older than 30 days (best effort).</summary>
    public static int PruneArtifacts()
    {
        int pruned = 0;
        var dirs = new[] { FailDir, Path.GetTempPath() };
        foreach (string dir in dirs)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch
            {
                continue;
            }

            foreach (string f in files)
            {
                string n = Path.GetFileName(f);
                bool ours = dir == FailDir
                    || System.Text.RegularExpressions.Regex.IsMatch(n, @"^portal-trace-.*\.zip$")
                    || System.Text.RegularExpressions.Regex.IsMatch(n, @"^portal-progress-.*\.jsonl$");
                if (!ours)
                {
                    continue;
                }

                try
                {
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-30))
                    {
                        File.Delete(f);
                        pruned++;
                    }
                }
                catch
                {
                    // Best effort.
                }
            }
        }

        return pruned;
    }

    public static async Task<Session> LaunchAsync(
        string profileDir, bool headed, bool trace, Action<string>? log = null,
        CancellationToken ct = default, string engine = "auto")
    {
        PortalSession.BrowserEngine selectedEngine = PortalSession.ParseEngine(engine);
        Directory.CreateDirectory(profileDir);
        string tracePath = Path.Combine(Path.GetTempPath(), $"portal-trace-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.zip");

        // Engine 1: CloakBrowser stealth persistent context.
        if (selectedEngine is PortalSession.BrowserEngine.Auto or PortalSession.BrowserEngine.Cloak)
        {
            try
            {
                var handle = await CloakLauncher.LaunchPersistentContextAsync(
                    profileDir,
                    new LaunchContextOptions { Headless = !headed, Humanize = true });
                IBrowserContext cloakCtx = handle.Context;
                if (trace)
                {
                    await cloakCtx.Tracing.StartAsync(new TracingStartOptions
                    {
                        Screenshots = true,
                        Snapshots = true,
                    });
                }

                IPage cloakPage = await cloakCtx.NewPageAsync();
                log?.Invoke("  engine: cloak (stealth)");
                return new Session(cloakPage, async () =>
                {
                    try
                    {
                        if (trace)
                        {
                            await cloakCtx.Tracing.StopAsync(new TracingStopOptions { Path = tracePath });
                        }
                    }
                    catch
                    {
                    }

                    await handle.CloseAsync();
                }, "cloak", tracePath, async () =>
                {
                    try
                    {
                        await cloakCtx.StorageStateAsync();
                    }
                    catch
                    {
                    }
                });
            }
            catch (Exception ex) when (selectedEngine == PortalSession.BrowserEngine.Auto)
            {
                log?.Invoke($"  cloak unavailable ({ex.Message}); falling back to Playwright Edge/Chromium.");
            }
        }

        // Engine 2: stock Playwright, installed Edge channel with auto-setup fallback to Chromium.
        return await LaunchPlaywrightWithAutoSetupAsync(profileDir, headed, trace, tracePath, log);
    }

    private static async Task<Session> LaunchPlaywrightWithAutoSetupAsync(
        string profileDir, bool headed, bool trace, string tracePath, Action<string>? log)
    {
        var playwright = await Playwright.CreateAsync();
        IBrowserContext? context = null;
        string activeEngine = "msedge";
        try
        {
            context = await playwright.Chromium.LaunchPersistentContextAsync(
                profileDir,
                new BrowserTypeLaunchPersistentContextOptions
                {
                    Channel = "msedge",
                    Headless = !headed,
                });
        }
        catch (Exception ex) when (IsMissingBrowserError(ex.Message))
        {
            log?.Invoke("  Playwright Edge/Chromium missing — installing Playwright Chromium automatically...");
            int rc = Microsoft.Playwright.Program.Main(["install", "chromium"]);
            if (rc != 0)
            {
                playwright.Dispose();
                throw new Core.DecoException(
                    $"Automatic Playwright browser install failed (exit {rc}).",
                    "portal-driver-missing");
            }

            activeEngine = "chromium";
            context = await playwright.Chromium.LaunchPersistentContextAsync(
                profileDir,
                new BrowserTypeLaunchPersistentContextOptions
                {
                    Headless = !headed,
                });
        }
        catch (Exception)
        {
            // If msedge channel failed for another reason (e.g. Edge not installed), try bundled Chromium.
            try
            {
                activeEngine = "chromium";
                context = await playwright.Chromium.LaunchPersistentContextAsync(
                    profileDir,
                    new BrowserTypeLaunchPersistentContextOptions
                    {
                        Headless = !headed,
                    });
            }
            catch (Exception innerEx) when (IsMissingBrowserError(innerEx.Message))
            {
                log?.Invoke("  installing Playwright Chromium fallback...");
                int rc = Microsoft.Playwright.Program.Main(["install", "chromium"]);
                if (rc != 0)
                {
                    playwright.Dispose();
                    throw new Core.DecoException(
                        $"Automatic Playwright browser install failed (exit {rc}).",
                        "portal-driver-missing");
                }

                context = await playwright.Chromium.LaunchPersistentContextAsync(
                    profileDir,
                    new BrowserTypeLaunchPersistentContextOptions
                    {
                        Headless = !headed,
                    });
            }
        }

        if (trace)
        {
            await context.Tracing.StartAsync(new TracingStartOptions
            {
                Screenshots = true,
                Snapshots = true,
            });
        }

        IPage page = await context.NewPageAsync();
        log?.Invoke($"  engine: {activeEngine}");
        return new Session(page, async () =>
        {
            try
            {
                if (trace)
                {
                    await context.Tracing.StopAsync(new TracingStopOptions { Path = tracePath });
                }
            }
            catch
            {
            }

            await context.CloseAsync();
            playwright.Dispose();
        }, activeEngine, tracePath, async () =>
        {
            try
            {
                await context.StorageStateAsync();
            }
            catch
            {
            }
        });
    }

    public static async Task<(bool CloakReady, bool PlaywrightReady)> SetupEnginesAsync(
        string profileDir, Action<string>? log = null, CancellationToken ct = default)
    {
        bool cloakReady = false;
        bool pwReady = false;
        Directory.CreateDirectory(profileDir);

        log?.Invoke("Checking/updating CloakBrowser stealth engine...");
        try
        {
            await using var handle = await CloakLauncher.LaunchPersistentContextAsync(
                profileDir,
                new LaunchContextOptions { Headless = true, Humanize = true });
            await handle.CloseAsync();
            cloakReady = true;
            log?.Invoke("  CloakBrowser: ready");
        }
        catch (Exception ex)
        {
            log?.Invoke($"  CloakBrowser: unavailable ({ex.Message})");
        }

        log?.Invoke("Checking/installing Playwright fallback browser...");
        try
        {
            int rc = Microsoft.Playwright.Program.Main(["install", "chromium"]);
            pwReady = rc == 0;
            log?.Invoke(pwReady ? "  Playwright Chromium: ready" : $"  Playwright install exited {rc}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"  Playwright setup failed: {ex.Message}");
        }

        ct.ThrowIfCancellationRequested();
        return (cloakReady, pwReady);
    }

    /// <summary>
    /// Confirmation gate before every irreversible step. Auto-confirm covers
    /// all checkpoints, including the final review (pair with --stop-before-submit
    /// when you want a pre-submit review without submitting).
    /// </summary>
    public static void Checkpoint(string label, string detail, bool autoConfirm, bool final = false)
    {
        _ = final;
        Console.WriteLine(string.Empty);
        Console.WriteLine($"CHECKPOINT: {label}");
        Console.WriteLine(detail);
        if (autoConfirm)
        {
            Console.WriteLine("(auto-confirmed)");
            return;
        }

        if (!Environment.UserInteractive)
        {
            throw new Core.DecoException(
                "This step needs an interactive console: re-run in a normal window (or pass --auto-confirm, final review included).",
                "portal-not-interactive",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        Console.Write("Type YES to continue, anything else aborts: ");
        if (Console.ReadLine() != "YES")
        {
            throw new Core.DecoException($"Aborted at checkpoint: {label}.", "portal-aborted");
        }
    }

    /// <summary>Saves screenshot + DOM dump; prints paths instead of clicking blindly.</summary>
    public static async Task ArtifactAsync(IPage page, string name)
    {
        try
        {
            Directory.CreateDirectory(FailDir);
            string shot = Path.Combine(FailDir, $"{name}.png");
            string dom = Path.Combine(FailDir, $"{name}.html");
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = shot, FullPage = true });
            string html = await page.ContentAsync();
            await File.WriteAllTextAsync(dom, html);
            Console.WriteLine($"  artifact: {shot}");
            Console.WriteLine($"  artifact: {dom}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  (artifact failed: {ex.Message})");
        }
    }

    /// <summary>Dumps visible buttons/inputs for finder hardening (paste back).</summary>
    public static async Task InventoryAsync(IPage page)
    {
        Console.WriteLine("Control inventory (paste back for finder hardening):");
        try
        {
            var buttons = await page.Locator("button").AllAsync();
            int n = 0;
            foreach (var b in buttons.Take(40))
            {
                try
                {
                    string text = await b.InnerTextAsync();
                    string aria = await b.GetAttributeAsync("aria-label") ?? string.Empty;
                    Console.WriteLine($"  BTN text='{text.Trim()}' aria='{aria}'");
                    if (++n >= 40)
                    {
                        break;
                    }
                }
                catch
                {
                }
            }

            var inputs = page.Locator("//input | //textarea");
            int count = await inputs.CountAsync();
            for (int i = 0; i < Math.Min(count, 20); i++)
            {
                try
                {
                    var el = inputs.Nth(i);
                    Console.WriteLine($"  IN type='{await el.GetAttributeAsync("type")}' name='{await el.GetAttributeAsync("name")}' ph='{await el.GetAttributeAsync("placeholder")}'");
                }
                catch
                {
                }
            }
        }
        catch
        {
            Console.WriteLine("  (inventory unavailable)");
        }
    }

    /// <summary>Click with normal + JS fallback, then run the verify callback.</summary>
    public static async Task ClickStepAsync(
        IPage page, string description, ILocator locator, Func<Task>? verify = null,
        int timeoutMs = 30000)
    {
        try
        {
            await locator.First.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs });
            await Task.Delay(3000);
        }
        catch
        {
            try
            {
                await locator.First.EvaluateAsync("el => el.click()");
                await Task.Delay(3000);
            }
            catch (Exception ex)
            {
                throw new Core.DecoException($"Click failed ({description}): {ex.Message}", "portal-click");
            }
        }

        if (verify is not null)
        {
            await verify();
        }
    }

    /// <summary>Multi-strategy control finder: exact/contains text, aria-label, title.</summary>
    public static async Task<ILocator?> FindControlAsync(IPage page, string kind, string[] texts)
    {
        foreach (string text in texts)
        {
            string escaped = text.Replace("'", "", StringComparison.Ordinal);
            string[] xpaths =
            [
                $"//{kind}[normalize-space(.)='{escaped}']",
                $"//{kind}[contains(normalize-space(),'{escaped}')]",
                $"//*[@aria-label='{escaped}']",
                $"//{kind}[@title='{escaped}']",
            ];
            foreach (string xp in xpaths)
            {
                try
                {
                    var el = page.Locator($"xpath={xp}").First;
                    if (await el.IsVisibleAsync())
                    {
                        return el;
                    }
                }
                catch
                {
                }
            }
        }

        return null;
    }

    /// <summary>Innermost element with exactly this text, else nearest clickable ancestor.</summary>
    public static async Task<ILocator?> FindClickableForTextAsync(IPage page, string text)
    {
        string escaped = text.Replace("'", "", StringComparison.Ordinal);
        ILocator node;
        try
        {
            node = page.Locator($"xpath=//*[normalize-space(.)='{escaped}' and not(*[normalize-space(.)='{escaped}'])]").First;
            await node.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Attached,
                Timeout = 5000,
            });
        }
        catch
        {
            return null;
        }

        foreach (string axis in new[]
                 {
                     "./ancestor::a[1]",
                     "./ancestor::button[1]",
                     "./ancestor::*[@role='button'][1]",
                     "./ancestor::*[@onclick][1]",
                 })
        {
            try
            {
                var hit = node.Locator($"xpath={axis}");
                if (await hit.IsVisibleAsync())
                {
                    return hit;
                }
            }
            catch
            {
            }
        }

        return node;
    }

    public static async Task<ILocator> RequireControlAsync(IPage page, string kind, string[] texts, string label)
    {
        ILocator? el = await FindControlAsync(page, kind, texts);
        if (el is null)
        {
            await InventoryAsync(page);
            throw new Core.DecoException(
                $"Control not found: {label} (tried: {string.Join(" / ", texts)}).",
                "portal-control-missing");
        }

        return el;
    }

    /// <summary>Maps dashboard DOM anchors to section URLs (incl. submission id).</summary>
    public static async Task<Dictionary<string, string>> SectionUrlsAsync(IPage page)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string json = await page.EvaluateAsync<string>(@"() => {
        const out = {};
        for (const a of document.querySelectorAll('a[href]')) {
          const href = a.getAttribute('href') || '';
          const text = (a.innerText || '').replace(/\s+/g, ' ').trim().slice(0, 80);
          if (/\/submissions\/[^/]+\/packages/i.test(href)) out.packages = new URL(href, location.href).href;
          const m = href.match(/\/submissions\/([^/]+)/i);
          if (m) out.submissionId = m[1];
          if (/pricing|availability/i.test(href) || /pricing and availability/i.test(text)) {
            try { out.pricing = new URL(href, location.href).href; } catch {}
          }
          if (/submission.?options|options/i.test(href) && /option/i.test(text)) {
            try { out.options = new URL(href, location.href).href; } catch {}
          }
        }
        return JSON.stringify(out);
      }");
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                map[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
        }
        catch
        {
            // Empty map: callers fail loudly with inventory instead.
        }

        return map;
    }

    public static async Task<bool> WaitForLoginAsync(
        IPage page, int timeoutSec, Action<int, int, string>? onTick = null, bool fastFailOnLoginWall = false)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSec);
        int attempt = 0;
        int loginWallHits = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(3000);
            attempt++;
            string url, title;
            try
            {
                url = page.Url;
            }
            catch
            {
                url = string.Empty;
            }

            try
            {
                title = await page.TitleAsync();
            }
            catch
            {
                title = string.Empty;
            }

            if (PortalSession.IsLoggedInUrl(url, title))
            {
                return true;
            }

            if (fastFailOnLoginWall && IsLoginWall(url, title))
            {
                loginWallHits++;
                if (loginWallHits >= 2)
                {
                    return false;
                }
            }
            else
            {
                loginWallHits = 0;
            }

            onTick?.Invoke(attempt, (int)(deadline - DateTimeOffset.UtcNow).TotalSeconds, url);
        }

        return false;
    }

    /// <summary>Headless session needs login: pop ONE headed window, save session on success, and close it automatically.</summary>
    public static async Task<(IPage Page, Func<Task> Close)> LoginAssistAsync(
        Func<Task> closeCurrent, string profileDir, int timeoutSec, Action<string>? log = null,
        string engine = "auto", string? targetUrl = null)
    {
        await closeCurrent();
        log?.Invoke("  opening sign-in window (it will save your session and close automatically after sign-in)...");
        Session headed = await LaunchAsync(profileDir, headed: true, trace: false, log, engine: engine);
        string destUrl = string.IsNullOrWhiteSpace(targetUrl) ? PortalSession.DashboardUrl : targetUrl;
        try
        {
            await headed.Page.GotoAsync(destUrl,
                new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        }
        catch (Exception ex)
        {
            log?.Invoke($"  assist navigation hiccup ({ex.Message}) — use the window if it shows the login.");
        }

        bool ok = await WaitForLoginAsync(headed.Page, timeoutSec,
            (n, left, url) => log?.Invoke($"  waiting for login... ({n}x, {left}s left, at {url[..Math.Min(url.Length, 90)]})"));
        if (!ok)
        {
            await headed.Close();
            throw new Core.DecoException(
                "Login still needed (assist window timed out).",
                "portal-login-needed",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        // Allow cookies/IndexedDB to flush, explicitly snapshot storage, then hide/close the headed window.
        await Task.Delay(2000);
        if (headed.FlushStorage is not null)
        {
            await headed.FlushStorage();
        }

        await headed.Close();
        log?.Invoke("  sign-in succeeded; session saved and login window closed. Resuming headless...");

        Session headless = await LaunchAsync(profileDir, headed: false, trace: true, log, engine: engine);
        try
        {
            await headless.Page.GotoAsync(destUrl,
                new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        }
        catch (Exception ex)
        {
            log?.Invoke($"  post-login navigation hiccup ({ex.Message}) — the login check decides.");
        }

        return (headless.Page, headless.Close);
    }

    /// <summary>
    /// Unified smart-auth gate for all portal commands: checks headless fast,
    /// pops headed sign-in window on login wall (unless --no-login-assist),
    /// saves session, closes login window, and returns the ready headless page.
    /// </summary>
    public static async Task<(IPage Page, Func<Task> Close)> EnsureAuthenticatedAsync(
        IPage page, Func<Task> close, string profileDir, bool headed, bool noLoginAssist,
        int loginTimeoutSec, string engine, string targetUrl, Action<string>? log = null)
    {
        try
        {
            await page.GotoAsync(targetUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        }
        catch
        {
        }

        bool ok = await WaitForLoginAsync(page, headed ? loginTimeoutSec : 45,
            (n, left, url) => log?.Invoke($"  checking session... ({n}x, {left}s left, at {url[..Math.Min(url.Length, 90)]})"),
            fastFailOnLoginWall: !headed);

        if (!ok && !headed && !noLoginAssist && Environment.UserInteractive)
        {
            (page, close) = await LoginAssistAsync(close, profileDir, loginTimeoutSec, log, engine, targetUrl);
            ok = await WaitForLoginAsync(page, 45, null, fastFailOnLoginWall: true);
        }

        if (!ok)
        {
            throw new Core.DecoException(
                "Login still needed (non-interactive run, or the assist window timed out).",
                "portal-login-needed",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        return (page, close);
    }

    public sealed class Progress
    {
        private readonly string _file;
        private readonly int _total;
        private int _step;
        private readonly DateTimeOffset _t0 = DateTimeOffset.UtcNow;

        public Progress(int total, string file)
        {
            _total = total;
            _file = file;
        }

        public string ProgressFile => _file;

        public void Step(string label)
        {
            _step++;
            Write(label, "start");
            Console.WriteLine($"[{_step}/{_total}] {label}");
        }

        public void SubStep(string label, string state = "item") => Write(label, state);

        public void Done() => Write(string.Empty, "done");

        private void Write(string label, string state)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file) ?? _file);
                File.AppendAllText(_file,
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        step = _step,
                        total = _total,
                        label,
                        state,
                        elapsedSec = (int)(DateTimeOffset.UtcNow - _t0).TotalSeconds,
                    }) + Environment.NewLine);
            }
            catch
            {
                // Progress is observability, never fatal.
            }
        }
    }
}
