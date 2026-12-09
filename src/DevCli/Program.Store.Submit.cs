// Command handlers: Store submit + certification watch. Shared helpers stay in Program.Store.cs.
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
    private static int RunStoreSubmit(string? project, string verbosity, string format, bool noAnsi,
        string msixUpload, string appId, string tenantId, string clientId, string clientSecret,
        string publishMode, string certNotes, bool wait, int pollTimeoutSec, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (publishMode != "Immediate" && publishMode != "Manual")
        {
            Console.Error.WriteLine($"Error: --publish-mode must be Immediate|Manual, got '{publishMode}'.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (pollTimeoutSec <= 0)
        {
            pollTimeoutSec = 1200;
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

        if (string.IsNullOrWhiteSpace(msixUpload))
        {
            string msixDir = ctx.MsixDir;
            if (Directory.Exists(msixDir))
            {
                msixUpload = Directory.GetFiles(msixDir, "*.msixupload", SearchOption.TopDirectoryOnly)
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault() ?? string.Empty;
            }
        }

        if (string.IsNullOrWhiteSpace(msixUpload) || !File.Exists(msixUpload))
        {
            Console.Error.WriteLine("Error: No .msixupload found. Build one first (deco build msix --store-upload) or pass --msixupload.");
            return ExitCodes.Error;
        }

        appId = StoreCred(appId, "DEVCLOUD_STORE_APP_ID", "DECO_STORE_APP_ID", "DEVTEM_STORE_APP_ID");
        if (string.IsNullOrWhiteSpace(appId))
        {
            appId = ctx.StoreAppId ?? string.Empty;
        }

        tenantId = StoreCred(tenantId, "DEVCLOUD_STORE_TENANT_ID", "DECO_STORE_TENANT_ID", "DEVTEM_STORE_TENANT_ID");
        clientId = StoreCred(clientId, "DEVCLOUD_STORE_CLIENT_ID", "DECO_STORE_CLIENT_ID", "DEVTEM_STORE_CLIENT_ID");
        clientSecret = StoreCred(clientSecret, "DEVCLOUD_STORE_CLIENT_SECRET", "DECO_STORE_CLIENT_SECRET", "DEVTEM_STORE_CLIENT_SECRET");
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(appId))
        {
            missing.Add("AppId (DECO_STORE_APP_ID)");
        }

        if (string.IsNullOrWhiteSpace(tenantId))
        {
            missing.Add("TenantId (DECO_STORE_TENANT_ID)");
        }

        if (string.IsNullOrWhiteSpace(clientId))
        {
            missing.Add("ClientId (DECO_STORE_CLIENT_ID)");
        }

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            missing.Add("ClientSecret (never logged)");
        }

        if (missing.Count > 0)
        {
            Console.Error.WriteLine("Error: Missing " + string.Join(", ", missing) + ". Pass as flags or env vars.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        string fileName = Path.GetFileName(msixUpload);
        if (dryRun)
        {
            Console.WriteLine($"[dry-run] would submit {fileName} to {appId}: auth -> create -> PUT packages -> blob upload -> commit ({publishMode}){(wait ? " -> poll" : string.Empty)}.");
            Console.WriteLine("Secrets never logged; certification itself takes days.");
            return ExitCodes.Success;
        }

        try
        {
            using var http = new HttpClient();
            var api = new StoreApiClient(http);
            Console.WriteLine("Authenticating tenant (secret never logged)...");
            string token = api.GetTokenAsync(tenantId, clientId, clientSecret).GetAwaiter().GetResult();
            Console.WriteLine($"Creating submission for {fileName}...");
            var created = api.CreateSubmissionAsync("1.2", appId, token).GetAwaiter().GetResult();
            string submissionId = StoreApiClient.Str(created, "id");
            Console.WriteLine($"Submission: {submissionId}");

            string update = string.IsNullOrWhiteSpace(certNotes)
                ? $"{{\"applicationPackages\":[{{\"fileName\":\"{fileName}\"}}]}}"
                : $"{{\"applicationPackages\":[{{\"fileName\":\"{fileName}\"}}],\"notesForCertification\":{System.Text.Json.JsonSerializer.Serialize(certNotes)}}}";
            Console.WriteLine("Registering package...");
            (_, string uploadUrl) = api.UpdateSubmissionAsync("1.2", appId, submissionId, token, update).GetAwaiter().GetResult();
            Console.WriteLine($"Uploading package ({fileName})...");
            api.UploadBlobAsync(uploadUrl, msixUpload).GetAwaiter().GetResult();
            Console.WriteLine($"Committing (publish mode: {publishMode})...");
            api.CommitAsync("1.2", appId, submissionId, token, publishMode).GetAwaiter().GetResult();
            Console.WriteLine($"Committed submission {submissionId}.");

            if (wait)
            {
                string final = api.WaitForPublishedAsync("1.2", appId, submissionId, token, pollTimeoutSec, Console.WriteLine).GetAwaiter().GetResult();
                Console.WriteLine($"Done: {final}.");
            }
            else
            {
                Console.WriteLine($"Track certification in Partner Center (submission {submissionId}).");
            }

            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "store submit",
                    dryRun = false,
                    appId,
                    submissionId,
                    package = fileName,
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

    private static int RunStoreCertWatch(string? project, string verbosity, string format, bool noAnsi,
        string appId, int timeoutMin, int intervalMin, bool once, bool notify,
        bool registerTask, bool unregisterTask, bool noCache, bool list, bool all, string notifyTopic = "")
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();

        // App-id memory: explicit flag wins and is remembered per project;
        // otherwise reuse the remembered id so bare commands just work.
        string repoKey = "global";
        try
        {
            var discovered = ProjectDiscovery.Discover(project);
            if (!string.IsNullOrWhiteSpace(discovered.RepoRoot))
            {
                repoKey = DevCli.Commands.StoreCertWatch.RepoKey(discovered.RepoRoot);
            }
        }
        catch
        {
        }

        if (list)
        {
            var remembered = DevCli.Commands.StoreCertWatch.ListRemembered();
            if (remembered.Count == 0)
            {
                Console.WriteLine("No apps remembered yet. Pass --app-id once per app; it is remembered afterwards.");
                return ExitCodes.Success;
            }

            DevCli.Commands.CliConsole.Rule("Remembered apps (last known state)", noAnsi);
            var rows = new List<string[]>();
            int n = 0;
            foreach (var app in remembered)
            {
                n++;
                string state = string.IsNullOrWhiteSpace(app.LastStatus)
                    ? "never checked"
                    : $"{app.LastStatus} ({DevCli.Commands.StoreCertWatch.AgeLabel(app.UpdatedUtc)})";
                rows.Add([n.ToString(), app.AppId,
                    DevCli.Commands.CliConsole.StateCell(state, noAnsi)]);
            }

            DevCli.Commands.CliConsole.Table(["#", "App", "State"], rows, noAnsi, new HashSet<int> { 2 });
            return ExitCodes.Success;
        }

        if (!string.IsNullOrWhiteSpace(appId))
        {
            appId = appId.Trim();
            DevCli.Commands.StoreCertWatch.SaveLastAppId(repoKey, appId);
            if (repoKey != "global")
            {
                DevCli.Commands.StoreCertWatch.SaveLastAppId("global", appId);
            }
        }
        else if (!all)
        {
            // Deterministic per-project memory only here; outside any known
            // project the multi-app picker below decides (never a silent
            // global guess when several apps are known).
            string? remembered = repoKey != "global"
                ? DevCli.Commands.StoreCertWatch.LoadLastAppId(repoKey)
                : null;
            if (!string.IsNullOrWhiteSpace(remembered))
            {
                appId = remembered;
                if (format != "json")
                {
                    DevCli.Commands.CliConsole.WriteLine(
                        $"Using remembered Store Product ID {DevCli.Commands.CliConsole.Cyan(appId, noAnsi)} (override with --app-id).",
                        $"Using remembered Store Product ID {appId} (override with --app-id).",
                        noAnsi);
                }
            }
        }

        var everyone = DevCli.Commands.StoreCertWatch.ListRemembered();

        if (string.IsNullOrWhiteSpace(appId))
        {
            if (everyone.Count == 1)
            {
                appId = everyone[0].AppId;
                if (format != "json")
                {
                    DevCli.Commands.CliConsole.WriteLine(
                        $"Using remembered Store Product ID {DevCli.Commands.CliConsole.Cyan(appId, noAnsi)} (override with --app-id).",
                        $"Using remembered Store Product ID {appId} (override with --app-id).",
                        noAnsi);
                }
            }
            else if (everyone.Count > 1 && !all)
            {
                if (Console.IsInputRedirected)
                {
                    Console.Error.WriteLine($"Error: {everyone.Count} apps remembered. Rerun with --app-id, --all, or --list (or use an interactive terminal to pick).");
                    return ExitCodes.UsageOrAuthNeeded;
                }

                Console.WriteLine("Multiple apps remembered — pick one:");
                int i = 0;
                foreach (var app in everyone)
                {
                    i++;
                    string state = string.IsNullOrWhiteSpace(app.LastStatus)
                        ? "never checked"
                        : $"{app.LastStatus} ({DevCli.Commands.StoreCertWatch.AgeLabel(app.UpdatedUtc)})";
                    DevCli.Commands.CliConsole.WriteLine(
                        $"  {i}. {DevCli.Commands.CliConsole.Cyan(app.AppId, noAnsi)} — {DevCli.Commands.CliConsole.StateCell(state, noAnsi)}",
                        $"  {i}. {app.AppId} — {state}",
                        noAnsi);
                }

                Console.Write("Select [1]: ");
                int? pick = DevCli.Commands.StoreCertWatch.ParseSelection(Console.ReadLine(), everyone.Count);
                if (pick is null)
                {
                    Console.Error.WriteLine($"Error: pick a number 1-{everyone.Count}.");
                    return ExitCodes.UsageOrAuthNeeded;
                }

                appId = everyone[pick.Value].AppId;
            }
        }

        if (string.IsNullOrWhiteSpace(appId) && !all)
        {
            Console.Error.WriteLine("Error: Missing --app-id (Store Product ID, e.g. 9ABCDEF12345). Pass it once; it is remembered per project afterwards.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (all && (registerTask || unregisterTask))
        {
            Console.Error.WriteLine("Error: --all cannot be combined with --register-task/--unregister-task (tasks are per-app).");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (timeoutMin <= 0)
        {
            timeoutMin = once ? 1 : 120;
        }

        if (intervalMin < 1)
        {
            intervalMin = 15;
        }

        bool detailed = verbosity.Trim().ToLowerInvariant() == "detailed";
        IProcessRunner runner = new ProcessRunner();

        try
        {
            if (unregisterTask)
            {
                DevCli.Commands.StoreCertWatch.UnregisterTaskAsync(runner, appId, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
                DevCli.Commands.CliConsole.Success($"Removed hourly task '{DevCli.Commands.StoreCertWatch.TaskName(appId)}'.", noAnsi);
                return ExitCodes.Success;
            }
            string msstore = MsstoreConfig.RequireCli(runner);

            if (all)
            {
                var targets = DevCli.Commands.StoreCertWatch.ListRemembered();
                if (targets.Count == 0)
                {
                    Console.Error.WriteLine("Error: no apps remembered yet. Pass --app-id once per app first.");
                    return ExitCodes.UsageOrAuthNeeded;
                }

                int failed = 0;
                foreach (var target in targets)
                {
                    string appStatus;
                    try
                    {
                        appStatus = DevCli.Commands.StoreCertWatch.PollOnceAsync(runner, msstore, target.AppId, TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
                    }
                    catch (DecoException ex)
                    {
                        Console.WriteLine($"{target.AppId}: poll failed ({ex.Message.Split('\n')[0]})");
                        failed++;
                        continue;
                    }

                    bool published = DevCli.Commands.StoreCertWatch.IsPublished(appStatus);
                    bool isFailed = DevCli.Commands.StoreCertWatch.IsFailed(appStatus);
                    DevCli.Commands.StoreCertWatch.SaveState(new DevCli.Commands.StoreCertWatch.WatchState(
                        target.AppId, appStatus, DateTimeOffset.UtcNow, published || isFailed, published, null));
                    Console.WriteLine($"{target.AppId}: {DevCli.Commands.CliConsole.StatusWord(appStatus, noAnsi)}");
                    if (isFailed)
                    {
                        failed++;
                    }
                }

                if (format == "json")
                {
                    EmitJson(new { tool = CliConstants.ToolName, version = CliConstants.Version, command = "store cert-watch", mode = "all", failed });
                }

                return failed == 0 ? ExitCodes.Success : ExitCodes.Error;
            }

            if (registerTask)
            {
                (string exe, List<string> pre) = DevCli.Commands.SelfLaunch.LaunchPrefix();
                DevCli.Commands.StoreCertWatch.RegisterTaskAsync(runner, exe, pre, appId, Math.Min(timeoutMin, 55), TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
                DevCli.Commands.CliConsole.Success($"Registered hourly task '{DevCli.Commands.StoreCertWatch.TaskName(appId)}' (one bounded pass per hour).", noAnsi);
                DevCli.Commands.CliConsole.Info($"State file: {DevCli.Commands.StoreCertWatch.StatePath(appId)}", noAnsi);
                DevCli.Commands.CliConsole.Info($"Remove with: deco store cert-watch --app-id {appId} --unregister-task", noAnsi);
                return ExitCodes.Success;
            }

            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(timeoutMin);
            string? lastSeen = DevCli.Commands.StoreCertWatch.LoadState(appId)?.LastStatus;
            if (!string.IsNullOrWhiteSpace(lastSeen) && !once)
            {
                DevCli.Commands.CliConsole.Info($"Resuming watch (last known state: {lastSeen}).", noAnsi);
            }

            // Instant answer for --once: show the cached state now, verify live below.
            bool showedCache = false;
            string? cachedStatus = null;
            if (once && !noCache && format != "json")
            {
                var cached = DevCli.Commands.StoreCertWatch.LoadState(appId);
                if (cached is not null && !string.IsNullOrWhiteSpace(cached.LastStatus))
                {
                    showedCache = true;
                    cachedStatus = cached.LastStatus;
                    string age = DevCli.Commands.StoreCertWatch.AgeLabel(cached.UpdatedUtc);
                    DevCli.Commands.CliConsole.WriteLine(
                        DevCli.Commands.StoreCertWatchLines.CachedMarkup(
                            age,
                            DevCli.Commands.CliConsole.Cyan(appId, noAnsi),
                            DevCli.Commands.CliConsole.StateCell(cached.LastStatus, noAnsi)),
                        $"Last checked {age}: {appId}: {cached.LastStatus} — checking live...",
                        noAnsi);
                }
            }

            string status = "Unknown";
            while (true)
            {
                try
                {
                    status = DevCli.Commands.StoreCertWatch.PollOnceAsync(runner, msstore, appId, TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
                }
                catch (DecoException ex)
                {
                    Console.Error.WriteLine($"Poll failed ({DateTimeOffset.UtcNow:HH:mm:ss}Z): {ex.Message.Split('\n')[0]}");
                    if (once)
                    {
                        if (showedCache)
                        {
                            Console.Error.WriteLine("Live poll failed; cached state above may be stale.");
                        }
                        return ExitCodes.Error;
                    }

                    Thread.Sleep(TimeSpan.FromMinutes(intervalMin));
                    continue;
                }

                bool changed = !string.Equals(status, lastSeen, StringComparison.OrdinalIgnoreCase);
                if (changed || detailed)
                {
                    string stamp = DateTimeOffset.UtcNow.ToString("HH:mm:ss") + "Z";
                    DevCli.Commands.CliConsole.WriteLine(
                        DevCli.Commands.StoreCertWatchLines.PollMarkup(
                            stamp,
                            DevCli.Commands.CliConsole.Cyan(appId, noAnsi),
                            DevCli.Commands.CliConsole.StatusWord(status, noAnsi)),
                        $"[{stamp}] {appId}: {status}",
                        noAnsi);
                }

                lastSeen = status;
                bool published = DevCli.Commands.StoreCertWatch.IsPublished(status);
                bool failed = DevCli.Commands.StoreCertWatch.IsFailed(status);
                DevCli.Commands.StoreCertWatch.SaveState(new DevCli.Commands.StoreCertWatch.WatchState(
                    appId, status, DateTimeOffset.UtcNow, published || failed, published, null));

                if (published)
                {
                    DevCli.Commands.CliConsole.Success($"PUBLISHED: {appId} is live in the Store.", noAnsi);
                    if (notify)
                    {
                        DevCli.Commands.CliConsole.Info($"[notify] certification complete (Published). State: {DevCli.Commands.StoreCertWatch.StatePath(appId)}", noAnsi);
                    }

                    TrySendCertNotify(notifyTopic, $"deco cert-watch: {appId} Published", $"Submission for {appId} is live in the Microsoft Store.", "high", "white_check_mark,rocket");

                    if (format == "json")
                    {
                        EmitJson(new { tool = CliConstants.ToolName, version = CliConstants.Version, command = "store cert-watch", appId, status, published = true });
                    }

                    return ExitCodes.Success;
                }

                if (failed)
                {
                    DevCli.Commands.CliConsole.Fail($"FAILED: submission {appId} ended as '{status}'. Check Partner Center for the certification report.", noAnsi);
                    TrySendCertNotify(notifyTopic, $"deco cert-watch: {appId} {status}", $"Submission {appId} ended with status '{status}'. Check Partner Center.", "urgent", "warning");
                    return ExitCodes.Error;
                }

                if (once)
                {
                    if (showedCache && string.Equals(status, cachedStatus, StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("Live check: unchanged.");
                    }

                    if (format == "json")
                    {
                        EmitJson(new { tool = CliConstants.ToolName, version = CliConstants.Version, command = "store cert-watch", appId, status, published = false });
                    }

                    return ExitCodes.Success;
                }

                if (DateTimeOffset.UtcNow >= deadline)
                {
                    DevCli.Commands.CliConsole.Warn($"Watch timed out after {timeoutMin} min at '{status}'. Re-run, or register unattended checks: deco store cert-watch --app-id {appId} --register-task", noAnsi);
                    return ExitCodes.UsageOrAuthNeeded;
                }

                Thread.Sleep(TimeSpan.FromMinutes(intervalMin));
            }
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

    private static void TrySendCertNotify(string notifyTopic, string title, string message, string priority, string tags)
    {
        string target = !string.IsNullOrWhiteSpace(notifyTopic)
            ? notifyTopic
            : Environment.GetEnvironmentVariable("DECO_NOTIFY_TOPIC")
              ?? Environment.GetEnvironmentVariable("DECO_NOTIFY_WEBHOOK")
              ?? string.Empty;
        if (string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        try
        {
            new NotifyClient().SendAsync(new NotifyMessage.Request(target, title, message, priority, tags))
                .GetAwaiter().GetResult();
        }
        catch
        {
            // Push notification failure must never mask certification status exit code.
        }
    }
}
