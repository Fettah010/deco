// Command handler + tool definitions: MCP stdio server.
using System.ComponentModel;
using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

static partial class Program
{
    private static async Task<int> RunMcpAsync(CancellationToken cancellationToken)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options =>
        {
            options.LogToStandardErrorThreshold = LogLevel.Trace;
        });

        builder.Services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = CliConstants.ToolName,
                    Version = CliConstants.Version,
                };
            })
            .WithStdioServerTransport()
            .WithTools<DecoMcpTools>();

        using IHost host = builder.Build();
        await host.RunAsync(cancellationToken).ConfigureAwait(false);
        return ExitCodes.Success;
    }
}

[McpServerToolType]
public sealed class DecoMcpTools
{
    private static readonly JsonSerializerOptions McpJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static string ToJson(object value) => JsonSerializer.Serialize(value, McpJsonOptions);

    [McpServerTool(Name = "deco_info")]
    [Description("Discover and return the resolved DevCli project context (.devcli.json, csproj, version, locales, paths).")]
    public static string GetProjectInfo(
        [Description("Optional repo folder or .csproj path (defaults to current directory).")] string? project = null)
    {
        ProjectContext ctx = ProjectDiscovery.Discover(project);
        return ToJson(new
        {
            tool = CliConstants.ToolName,
            toolVersion = CliConstants.Version,
            ctx.AppId,
            ctx.RepoRoot,
            ctx.CsprojPath,
            ctx.Version,
            ctx.InformationalVersion,
            ctx.StoreAppId,
            ctx.DevStudio,
            ctx.Locales,
            ctx.MsixDir,
            ctx.StoreDir,
            ctx.ListingSourceDir,
        });
    }

    [McpServerTool(Name = "deco_doctor")]
    [Description("Run deco doctor environment and readiness checks for a workflow (basic, build, store-portal, store-api, hyperv, sandbox, security, all).")]
    public static async Task<string> RunDoctor(
        [Description("Workflow: basic|build|store-portal|store-api|hyperv|sandbox|security|all (default: basic).")] string workflow = "basic",
        [Description("Optional repo folder or .csproj path.")] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ProjectContext ctx = ProjectDiscovery.Discover(project);
        IProcessRunner runner = new ProcessRunner();
        List<DoctorChecks.Check> checks = await DoctorChecks.RunAllAsync(
            ctx, runner, string.Empty, string.Empty, full: false,
            cancellationToken: cancellationToken,
            workflow: workflow).ConfigureAwait(false);

        if (workflow is "security" or "all")
        {
            var pkgs = SupplyChainAudit.DiscoverNuGetPackages(ctx.RepoRoot);
            if (pkgs.Count > 0)
            {
                var sc = new SupplyChainClient();
                var vulns = await sc.CheckVulnerabilitiesAsync(pkgs, cancellationToken).ConfigureAwait(false);
                var health = workflow == "security"
                    ? await sc.CheckPackageHealthAsync(pkgs, cancellationToken).ConfigureAwait(false)
                    : [];
                checks.AddRange(DoctorChecks.EvaluateSupplyChainChecks(pkgs.Count, vulns, health));
            }
        }

        return ToJson(new
        {
            workflow,
            passed = checks.All(c => c.Status != DoctorChecks.Fail),
            checks,
        });
    }

    [McpServerTool(Name = "deco_security_audit")]
    [Description("Scan NuGet dependencies in the repo via OSV.dev (free, no key) and optionally check NuGet v3 deprecation/latest versions.")]
    public static async Task<string> SecurityAudit(
        [Description("Optional repo folder or .csproj path.")] string? project = null,
        [Description("Also query NuGet v3 registration API for deprecation notices.")] bool includeHealth = true,
        CancellationToken cancellationToken = default)
    {
        ProjectContext ctx = ProjectDiscovery.Discover(project);
        var pkgs = SupplyChainAudit.DiscoverNuGetPackages(ctx.RepoRoot);
        var client = new SupplyChainClient();
        var vulns = await client.CheckVulnerabilitiesAsync(pkgs, cancellationToken).ConfigureAwait(false);
        var health = includeHealth
            ? await client.CheckPackageHealthAsync(pkgs, cancellationToken).ConfigureAwait(false)
            : [];
        return ToJson(new SupplyChainAudit.AuditReport(pkgs.Count, vulns, health));
    }

    [McpServerTool(Name = "deco_store_inspect")]
    [Description("Inspect the remote Partner Center submission draft via msstore and diff against local ListingSource and screenshots.")]
    public static async Task<string> StoreInspectDraft(
        [Description("Store Product ID (defaults to manifest storeAppId).")] string? storeId = null,
        [Description("Optional repo folder or .csproj path.")] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ProjectContext ctx = ProjectDiscovery.Discover(project);
        string appId = !string.IsNullOrWhiteSpace(storeId) ? storeId.Trim() : (ctx.StoreAppId ?? string.Empty);
        if (string.IsNullOrWhiteSpace(appId))
        {
            throw new DecoException("Store Product ID missing. Pass storeId or set storeAppId in .devcli.json.", "store-inspect-failed");
        }

        IProcessRunner runner = new ProcessRunner();
        string msstore = MsstoreConfig.RequireCli(runner, "deco_store_inspect requires msstore");
        ProcessResult subRes = await runner.RunAsync(msstore, ["submission", "get", appId, "--output-stream", "stderr"],
            timeout: TimeSpan.FromSeconds(120), cancellationToken: cancellationToken).ConfigureAwait(false);
        if (subRes.ExitCode != 0)
        {
            throw new DecoException($"msstore submission get failed (exit {subRes.ExitCode}).", "store-inspect-failed");
        }

        string subJson = StoreInspect.ExtractFirstJsonObject(subRes.StdOut + "\n" + subRes.StdErr);
        string? appsJson = null;
        ProcessResult appsRes = await runner.RunAsync(msstore, ["apps", "get", appId, "--output-stream", "stderr"],
            timeout: TimeSpan.FromSeconds(120), cancellationToken: cancellationToken).ConfigureAwait(false);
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

        string ver = ctx.InformationalVersion ?? string.Empty;
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings = null;
        IReadOnlyDictionary<string, List<string>>? localShots = null;
        if (!string.IsNullOrWhiteSpace(ver) && Directory.Exists(ctx.ListingSourceDir))
        {
            try
            {
                localListings = PortalContent.ResolveLocaleContent(
                    ctx.ListingSourceDir, ver, ctx.Locales, string.Empty, string.Empty, certifiedConfirmed: true);
            }
            catch
            {
            }
        }

        string shotsDir = Path.Combine(ctx.StoreDir, ver, "screenshots");
        if (Directory.Exists(shotsDir))
        {
            try
            {
                localShots = PortalContent.DiscoverShots(shotsDir, ctx.Locales, null);
            }
            catch
            {
            }
        }

        StoreInspect.DraftSummary summary = StoreInspect.Parse(subJson, appsJson, localListings, localShots, ctx.DevStudio);
        return ToJson(summary);
    }

    [McpServerTool(Name = "deco_store_shots_validate")]
    [Description("Validate language-named screenshot folders and natural numeric image ordering (e.g. <folder>/en-US/01-home.png).")]
    public static string ValidateLanguageShots(
        [Description("Path to screenshots folder containing language subfolders or a single language folder.")] string folder,
        [Description("Optional comma-separated locale filter (e.g. en-US,fr-FR).")] string? localesCsv = null)
    {
        string[]? targetLocales = string.IsNullOrWhiteSpace(localesCsv)
            ? null
            : localesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var warnings = new List<string>();
        var shots = PortalContent.DiscoverLanguageShots(folder, targetLocales, warnings.Add);
        return ToJson(new
        {
            valid = true,
            localeCount = shots.Count,
            warnings,
            locales = shots.ToDictionary(
                kv => kv.Key,
                kv => kv.Value.Select(Path.GetFileName).ToList()),
        });
    }

    [McpServerTool(Name = "deco_store_listings_check")]
    [Description("Validate Store/ListingSource approval status and optionally run LanguageTool grammar/spellcheck.")]
    public static async Task<string> CheckListings(
        [Description("Optional repo folder or .csproj path.")] string? project = null,
        [Description("Listing version (defaults to csproj InformationalVersion).")] string? version = null,
        [Description("Run free LanguageTool public API grammar check.")] bool grammarCheck = false,
        CancellationToken cancellationToken = default)
    {
        ProjectContext ctx = ProjectDiscovery.Discover(project);
        string ver = string.IsNullOrWhiteSpace(version) ? (ctx.InformationalVersion ?? string.Empty) : version.Trim();
        var bundle = StoreListingBundle.Load(ctx.ListingSourceDir, ver, ctx.RepoRoot, ctx.Locales, allowDraft: true);

        var grammarIssues = new List<ListingGrammarCheck.GrammarIssue>();
        if (grammarCheck)
        {
            var lt = new LanguageToolClient();
            foreach (var entry in bundle.Locales)
            {
                string desc = entry.Listing.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                string shrt = entry.Listing.TryGetProperty("shortDescription", out var s) ? s.GetString() ?? string.Empty : string.Empty;
                string wn = entry.ReleaseNotes.TryGetProperty("whatsNew", out var w) ? w.GetString() ?? string.Empty : string.Empty;
                grammarIssues.AddRange(await lt.CheckTextAsync(desc, entry.Locale, "description", cancellationToken).ConfigureAwait(false));
                grammarIssues.AddRange(await lt.CheckTextAsync(shrt, entry.Locale, "shortDescription", cancellationToken).ConfigureAwait(false));
                grammarIssues.AddRange(await lt.CheckTextAsync(wn, entry.Locale, "whatsNew", cancellationToken).ConfigureAwait(false));
            }
        }

        return ToJson(new
        {
            version = ver,
            approved = bundle.IsApproved,
            issues = bundle.ReviewIssues,
            embeddedReleaseNotes = StoreListingBundle.FindEmbeddedReleaseNotes(bundle.Locales),
            grammarIssues = grammarCheck ? grammarIssues : null,
        });
    }

    [McpServerTool(Name = "deco_wack_parse")]
    [Description("Parse a Windows App Certification Kit (WACK) XML report under a failure policy (strict, required-only, report-only).")]
    public static string ParseWackReport(
        [Description("Path to the WACK XML report file.")] string reportPath,
        [Description("Policy: strict|required-only|report-only (default: strict).")] string policy = "strict")
    {
        WackRunner.FailurePolicy parsedPolicy = WackRunner.ParseFailurePolicy(policy);
        string xml = File.ReadAllText(reportPath);
        WackRunner.Verdict verdict = WackRunner.ParseReport(xml);
        bool passed = WackRunner.GatePassed(verdict, parsedPolicy);
        return ToJson(new { passed, policy = parsedPolicy.ToString(), verdict });
    }

    [McpServerTool(Name = "deco_portal_remediation")]
    [Description("Look up an actionable fix / next step for any deco portal or Store error reason code.")]
    public static string GetRemediation(
        [Description("Error reason code (e.g. portal-login-needed, portal-shots-order, portal-options).")] string reason,
        [Description("Optional error message detail.")] string? detail = null)
    {
        return ToJson(new
        {
            reason,
            remediation = PortalRemediation.For(reason, detail),
        });
    }

    [McpServerTool(Name = "deco_notify")]
    [Description("Send a push notification via ntfy.sh or webhook URL (free, no API key).")]
    public static async Task<string> SendNotification(
        [Description("ntfy.sh topic name or webhook URL.")] string target,
        [Description("Notification title.")] string title,
        [Description("Notification body message.")] string message,
        [Description("Priority: min|low|default|high|urgent.")] string priority = "default",
        CancellationToken cancellationToken = default)
    {
        await new NotifyClient().SendAsync(
            new NotifyMessage.Request(target, title, message, priority),
            cancellationToken).ConfigureAwait(false);
        return ToJson(new
        {
            sent = true,
            target = NotifyMessage.RedactTarget(target),
            title,
        });
    }
}
