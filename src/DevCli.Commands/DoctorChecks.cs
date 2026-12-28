namespace DevCli.Commands;

/// <summary>
/// Release-readiness checks for `deco doctor`. Every external probe goes
/// through <c>IProcessRunner</c> and every environment read through an
/// injectable lookup, so the whole matrix is unit-testable with zero
/// process-global mutation. Statuses: pass | warn | fail | skip.
/// Warnings and skips never fail the command; anything fail does.
/// </summary>
public static class DoctorChecks
{
    public const string Pass = "pass";
    public const string Warn = "warn";
    public const string Fail = "fail";
    public const string Skip = "skip";
    public static readonly string[] Workflows =
        ["basic", "build", "store-portal", "store-api", "hyperv", "sandbox", "security", "all"];

    public static List<Check> EvaluateSupplyChainChecks(
        int scannedPackages,
        IReadOnlyList<Core.SupplyChainAudit.VulnerabilityFinding> vulns,
        IReadOnlyList<Core.SupplyChainAudit.PackageHealthFinding> health)
    {
        var checks = new List<Check>(2);
        if (vulns.Count == 0)
        {
            checks.Add(new Check(
                "osv-vulnerabilities",
                Pass,
                $"{scannedPackages} NuGet package(s) scanned via OSV.dev: 0 known vulnerabilities.",
                string.Empty));
        }
        else
        {
            string top = string.Join("; ", vulns.Take(5).Select(v =>
                $"{v.PackageName}@{v.InstalledVersion} ({v.Id}{(v.FixedVersion is not null ? $" -> fix {v.FixedVersion}" : "")})"));
            checks.Add(new Check(
                "osv-vulnerabilities",
                Fail,
                $"{vulns.Count} known vulnerability(ies): {top}",
                "Update the affected NuGet package(s) to their fixed version(s)."));
        }

        var deprecated = health.Where(h => h.Deprecated).ToList();
        if (deprecated.Count == 0)
        {
            checks.Add(new Check(
                "nuget-deprecation",
                Pass,
                $"{health.Count} package(s) checked via NuGet v3: 0 deprecated.",
                string.Empty));
        }
        else
        {
            string topDep = string.Join("; ", deprecated.Take(5).Select(d =>
                $"{d.PackageName}@{d.InstalledVersion} ({d.DeprecationMessage})"));
            checks.Add(new Check(
                "nuget-deprecation",
                Warn,
                $"{deprecated.Count} deprecated package(s): {topDep}",
                "Consider migrating off deprecated NuGet packages."));
        }

        return checks;
    }

    public sealed record Check(string Id, string Status, string Detail, string Fix);

    public static bool IsWorkflow(string workflow) =>
        Workflows.Contains(workflow, StringComparer.OrdinalIgnoreCase);

    public static async Task<List<Check>> RunAllAsync(
        Core.ProjectContext ctx,
        Core.IProcessRunner runner,
        string vmFlag,
        string userFlag,
        bool full,
        Func<string, string?>? envLookup = null,
        Func<string[]>? pathDirs = null,
        Func<CancellationToken, Task<Check>>? loginProbe = null,
        CancellationToken cancellationToken = default,
        string workflow = "all")
    {
        workflow = workflow.Trim().ToLowerInvariant();
        if (!IsWorkflow(workflow))
        {
            throw new Core.DecoException(
                $"Unknown doctor workflow '{workflow}'. Choose: {string.Join(", ", Workflows)}.",
                "doctor-workflow",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        if (full && workflow is not ("store-portal" or "all"))
        {
            throw new Core.DecoException(
                "--full requires the store-portal or all workflow.",
                "doctor-full-workflow",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        if (full && loginProbe is null)
        {
            throw new ArgumentNullException(nameof(loginProbe), "Full doctor checks require a portal-login probe.");
        }

        envLookup ??= Environment.GetEnvironmentVariable;
        pathDirs ??= () => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var checks = new List<Check>();
        switch (workflow)
        {
            case "basic":
                checks.Add(Manifest(ctx));
                break;
            case "build":
                checks.Add(Manifest(ctx));
                checks.Add(await DotnetSdkAsync(runner, cancellationToken).ConfigureAwait(false));
                checks.Add(await DotnetRuntimeAsync(runner, cancellationToken).ConfigureAwait(false));
                break;
            case "store-portal":
                checks.Add(Manifest(ctx));
                checks.Add(PortalProfile(ctx));
                break;
            case "store-api":
                checks.Add(Manifest(ctx));
                checks.Add(await MsstoreCliAsync(runner, pathDirs(), cancellationToken).ConfigureAwait(false));
                checks.Add(EntraEnv(envLookup));
                break;
            case "hyperv":
                checks.Add(Manifest(ctx));
                checks.Add(CaptureVm(ctx, vmFlag, userFlag));
                Check hyper = await HyperVAsync(runner, cancellationToken).ConfigureAwait(false);
                checks.Add(hyper);
                checks.Add(await VmExistsAsync(ctx, runner, vmFlag, hyper.Status == Pass, cancellationToken)
                    .ConfigureAwait(false));
                break;
            case "sandbox":
                checks.Add(Manifest(ctx));
                checks.Add(await SandboxAsync(runner, cancellationToken: cancellationToken).ConfigureAwait(false));
                break;
            case "all":
                checks.Add(await DotnetSdkAsync(runner, cancellationToken).ConfigureAwait(false));
                checks.Add(await DotnetRuntimeAsync(runner, cancellationToken).ConfigureAwait(false));
                checks.Add(await MsstoreCliAsync(runner, pathDirs(), cancellationToken).ConfigureAwait(false));
                checks.Add(EntraEnv(envLookup));
                checks.Add(Manifest(ctx));
                checks.Add(CaptureVm(ctx, vmFlag, userFlag));
                checks.Add(PortalProfile(ctx));
                Check allHyper = await HyperVAsync(runner, cancellationToken).ConfigureAwait(false);
                checks.Add(allHyper);
                checks.Add(await SandboxAsync(runner, cancellationToken: cancellationToken).ConfigureAwait(false));
                checks.Add(await VmExistsAsync(ctx, runner, vmFlag, allHyper.Status == Pass, cancellationToken)
                    .ConfigureAwait(false));
                break;
        }

        if (full)
        {
            checks.Add(await loginProbe!(cancellationToken).ConfigureAwait(false));
        }

        string[] requiredChecks = workflow switch
        {
            "build" => ["dotnet-sdk", "dotnet-runtime"],
            "store-api" => ["msstore-cli", "entra-env"],
            "hyperv" => ["hyperv"],
            "sandbox" => ["sandbox"],
            _ => [],
        };
        for (int i = 0; i < checks.Count; i++)
        {
            if (checks[i].Status == Warn && requiredChecks.Contains(checks[i].Id, StringComparer.Ordinal))
            {
                checks[i] = checks[i] with { Status = Fail };
            }
        }

        return checks;
    }

    public static async Task<Check> DotnetSdkAsync(
        Core.IProcessRunner runner, CancellationToken cancellationToken = default)
    {
        Core.ProcessResult r;
        try
        {
            r = await runner.RunAsync("dotnet", ["--list-sdks"], timeout: TimeSpan.FromSeconds(60),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Check("dotnet-sdk", Fail, "dotnet not runnable: " + OneLine(ex.Message),
                "Install the .NET 11 SDK (winget install Microsoft.DotNet.SDK.11).");
        }

        string hit = r.StdOut.Split('\n').Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("11.", StringComparison.Ordinal) || l.StartsWith("10.", StringComparison.Ordinal)) ?? string.Empty;
        return r.ExitCode == 0 && hit.Length > 0
            ? new Check("dotnet-sdk", Pass, "SDK " + hit, string.Empty)
            : new Check("dotnet-sdk", Fail, "No .NET 11 (or 10) SDK in `dotnet --list-sdks`.",
                "Install the .NET 11 SDK (winget install Microsoft.DotNet.SDK.11).");
    }

    public static async Task<Check> DotnetRuntimeAsync(
        Core.IProcessRunner runner, CancellationToken cancellationToken = default)
    {
        Core.ProcessResult r;
        try
        {
            r = await runner.RunAsync("dotnet", ["--list-runtimes"], timeout: TimeSpan.FromSeconds(60),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Check("dotnet-runtime", Fail, "dotnet not runnable: " + OneLine(ex.Message),
                "Install the .NET 11 runtime (winget install Microsoft.DotNet.Runtime.11).");
        }

        string hit = r.StdOut.Split('\n').Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("Microsoft.NETCore.App 11.", StringComparison.Ordinal)
                || l.StartsWith("Microsoft.NETCore.App 10.", StringComparison.Ordinal)) ?? string.Empty;
        return r.ExitCode == 0 && hit.Length > 0
            ? new Check("dotnet-runtime", Pass, hit, string.Empty)
            : new Check("dotnet-runtime", Fail, "No .NET 11 (or 10) runtime in `dotnet --list-runtimes`.",
                "Install the .NET 11 runtime (winget install Microsoft.DotNet.Runtime.11).");
    }

    public static async Task<Check> MsstoreCliAsync(
        Core.IProcessRunner runner, string[] pathDirs, CancellationToken cancellationToken = default)
    {
        string? cli = null;
        try
        {
            cli = await MsstoreConfig.FindCliAsync(runner, pathDirs, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
        }

        return cli is null
            ? new Check("msstore-cli", Warn, "MSStore CLI not found on PATH.",
                "winget install \"Microsoft Store Developer CLI\". Needed for API flows; portal flows work without it.")
            : new Check("msstore-cli", Pass, cli, string.Empty);
    }

    public static Check EntraEnv(Func<string, string?> lookup)
    {
        var c = MsstoreConfig.Resolve(string.Empty, string.Empty, string.Empty,
            string.Empty, string.Empty, string.Empty, string.Empty, lookup);
        var missing = MsstoreConfig.MissingIdentity(c);
        if (missing.Count == 0)
        {
            return new Check("entra-env", Pass, "tenant + client + secret resolvable (names only, never values).", string.Empty);
        }

        return new Check("entra-env", Warn,
            "Missing " + string.Join(", ", missing) + ".",
            "Set DECO_STORE_TENANT_ID / DECO_STORE_SELLER_ID / DECO_STORE_CLIENT_ID / DECO_STORE_CLIENT_SECRET. Needed for API flows; portal flows work without them.");
    }

    public static Check Manifest(Core.ProjectContext ctx)
    {
        if (!ctx.IsManifestFound)
        {
            return new Check("manifest", Warn, $"No .devcli.json (appId '{ctx.AppId}' guessed).",
                "Run `deco init` to pin appId, locales, capture lab and paths.");
        }

        string vm = string.IsNullOrWhiteSpace(ctx.VmName) ? "unpinned" : ctx.VmName;
        return new Check("manifest", Pass,
            $"appId {ctx.AppId}, locales [{string.Join(", ", ctx.Locales)}], vm {vm}.", string.Empty);
    }

    public static Check CaptureVm(Core.ProjectContext ctx, string vmFlag, string userFlag)
    {
        string vm = VmConfig.ResolveName(vmFlag, ctx.VmName);
        string user = VmConfig.ResolveUser(userFlag, ctx.VmUser);
        if (VmConfig.UsedLegacyFallback(vmFlag, ctx.VmName))
        {
            return new Check("capture-vm", Warn, $"Using legacy defaults ({user}@{vm}).",
                "Set capture.vmName/vmUser in .devcli.json or pass --vm/--user.");
        }

        return new Check("capture-vm", Pass, $"{user}@{vm}.", string.Empty);
    }

    public static Check PortalProfile(Core.ProjectContext ctx)
    {
        string dir = Core.CliPaths.DefaultPortalProfileDir(ctx.AppId);
        string apiCache = Core.CliPaths.DefaultPartnerAuthCachePath(ctx.AppId);
        bool profileReady = false;
        bool apiReady = false;
        try
        {
            profileReady = Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0;
        }
        catch
        {
        }

        try
        {
            apiReady = File.Exists(apiCache) && new FileInfo(apiCache).Length > 0;
        }
        catch
        {
        }

        if (apiReady && profileReady)
        {
            return new Check("portal-profile", Pass, $"DPAPI API cache + browser profile ({dir})", string.Empty);
        }

        if (apiReady)
        {
            return new Check("portal-profile", Pass, $"DPAPI API auth cache ({apiCache})", string.Empty);
        }

        return profileReady
            ? new Check("portal-profile", Pass, dir, string.Empty)
            : new Check("portal-profile", Warn, "No portal login session.",
                "Run `deco store portal-auth` once (or `deco store portal-auth --status` to inspect).");
    }

    public static async Task<Check> HyperVAsync(
        Core.IProcessRunner runner, CancellationToken cancellationToken = default)
    {
        const string fix = "Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All (elevated). Only needed for the vm backend.";
        Check dism = await WindowsFeatureAsync(
            runner, "hyperv", "Microsoft-Hyper-V-All", fix, cancellationToken).ConfigureAwait(false);
        if (dism.Status == Pass || !dism.Detail.Contains("needs elevation", StringComparison.OrdinalIgnoreCase))
        {
            return dism;
        }

        // Non-elevated fallback: a running hypervisor proves the platform.
        try
        {
            Core.ProcessResult r = await runner.RunAsync("sc.exe", ["query", "vmcompute"],
                timeout: TimeSpan.FromSeconds(30), cancellationToken: cancellationToken).ConfigureAwait(false);
            if ((r.StdOut + "\n" + r.StdErr).Contains("RUNNING", StringComparison.OrdinalIgnoreCase))
            {
                return new Check("hyperv", Pass, "hypervisor active (feature state unverified without elevation).", string.Empty);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
        }

        return dism;
    }

    public static async Task<Check> SandboxAsync(
        Core.IProcessRunner runner,
        Func<string, bool>? fileExists = null,
        CancellationToken cancellationToken = default)
    {
        const string fix = "Enable the Windows Sandbox feature (Pro/Enterprise/Education) if you want the sandbox backend.";
        Check dism = await WindowsFeatureAsync(
            runner, "sandbox", "Containers-DisposableClientVM", fix, cancellationToken).ConfigureAwait(false);
        if (dism.Status == Pass || !dism.Detail.Contains("needs elevation", StringComparison.OrdinalIgnoreCase))
        {
            return dism;
        }

        // Non-elevated fallback: the installed launcher proves the feature.
        fileExists ??= File.Exists;
        try
        {
            if (fileExists(Core.CliPaths.WindowsSandboxExe))
            {
                return new Check("sandbox", Pass, "installed (first boot activates; state unverified without elevation).", string.Empty);
            }
        }
        catch
        {
        }

        return dism;
    }

    public static async Task<Check> WindowsFeatureAsync(
        Core.IProcessRunner runner,
        string id,
        string feature,
        string fix,
        CancellationToken cancellationToken = default)
    {
        Core.ProcessResult r;
        try
        {
            r = await runner.RunAsync("powershell.exe",
                ["-NoProfile", "-Command",
                    $"Get-WindowsOptionalFeature -Online -FeatureName {feature} | Select-Object -ExpandProperty State"],
                timeout: TimeSpan.FromSeconds(60), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Check(id, Warn, "Probe failed: " + OneLine(ex.Message), fix);
        }

        string state = (r.StdOut + "\n" + r.StdErr).Trim();
        if (state.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
        {
            return new Check(id, Pass, $"{feature} Enabled.", string.Empty);
        }

        // DISM queries need elevation; without it the blob is useless — say so.
        if (state.Contains("requires elevation", StringComparison.OrdinalIgnoreCase))
        {
            return new Check(id, Warn, $"{feature} state: query needs elevation.",
                "Re-run `deco doctor` elevated for a definitive answer. " + fix);
        }

        return new Check(id, Warn, $"{feature} state: {OneLine(state)}.", fix);
    }

    public static async Task<Check> VmExistsAsync(
        Core.ProjectContext ctx,
        Core.IProcessRunner runner,
        string vmFlag,
        bool hyperVOn,
        CancellationToken cancellationToken = default)
    {
        if (!hyperVOn)
        {
            return new Check("vm-exists", Skip, "Hyper-V off.", string.Empty);
        }

        string vm = VmConfig.ResolveName(vmFlag, ctx.VmName);
        string esc = vm.Replace("'", "''", StringComparison.Ordinal);
        Core.ProcessResult r;
        try
        {
            r = await runner.RunAsync("powershell.exe",
                ["-NoProfile", "-Command",
                    $"Get-VM -Name '{esc}' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name"],
                timeout: TimeSpan.FromSeconds(60), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Check("vm-exists", Warn, "Probe failed: " + OneLine(ex.Message),
                "Run elevated once to confirm visibility.");
        }

        return string.Equals(r.StdOut.Trim(), vm, StringComparison.OrdinalIgnoreCase)
            ? new Check("vm-exists", Pass, vm, string.Empty)
            : new Check("vm-exists", Warn, $"VM '{vm}' not found.",
                "Build it (`deco vm new --dry-run`, elevated) or pin another name.");
    }

    public static async Task<Check> PortalLoginAsync(
        Func<CancellationToken, Task<(bool LoggedIn, string Engine)>> probe,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await probe(cancellationToken).ConfigureAwait(false);
            return result.LoggedIn
                ? new Check("portal-login", Pass, $"engine {result.Engine}.", string.Empty)
                : new Check("portal-login", Warn, "Headless session is not logged in.",
                    "Run `deco store portal-auth` once (headed sign-in, session is reused).");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Check("portal-login", Warn, "Check failed: " + OneLine(ex.Message),
                "Run `deco store portal-auth` once (headed sign-in, session is reused).");
        }
    }

    internal static string OneLine(string s)
    {
        string line = (s ?? string.Empty).Split('\n')[0].Trim();
        return line.Length <= 160 ? line : line[..160];
    }
}
