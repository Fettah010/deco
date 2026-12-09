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
/// <summary>Recursive global options shared by every command-tree builder.</summary>
private sealed record GlobalOptions(
    Option<string> Project,
    Option<string> Verbosity,
    Option<string> Format,
    Option<bool> NoAnsi);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // Shared option factories for the portal command family: identical options
    // were re-declared per command with drifting descriptions.
    private static Option<string> StoreIdOption(string description = "Store Product ID (default: manifest storeAppId).") =>
        new("--store-id") { Description = description };

    private static Option<string> SubmissionIdOption(string description = "Pending submission ID (default: auto-discovered via msstore).") =>
        new("--submission-id") { Description = description };

    private static Option<string> EngineOption() =>
        new("--engine") { Description = "Browser engine: auto|cloak|edge (default: auto)." };

    private static Option<bool> HeadedOption(string description = "Force a visible window (debugging).") =>
        new("--headed") { Description = description };

    private static Option<bool> NoLoginAssistOption(string description = "Never pop the login window (exit 2 instead; CI).") =>
        new("--no-login-assist") { Description = description };

    static async Task<int> Main(string[] args)
    {
        var projectOption = new Option<string>("--project")
        {
            Description = "Target repo folder or .csproj file (default: current directory, walk-up discovery).",
            Recursive = true,
        };
        var verbosityOption = new Option<string>("--verbosity")
        {
            Description = "Output detail: quiet|minimal|normal|detailed (default: normal).",
            Recursive = true,
        };
        var formatOption = new Option<string>("--format")
        {
            Description = "Output shape: table|json (default: table).",
            Recursive = true,
        };
        var noAnsiOption = new Option<bool>("--no-ansi")
        {
            Description = "Disable ANSI styling (plain text, for CI logs; NO_COLOR is honored too).",
            Recursive = true,
        };

        var globals = new GlobalOptions(projectOption, verbosityOption, formatOption, noAnsiOption);

        var root = new RootCommand($"{CliConstants.ToolTitle} ({CliConstants.ToolName}) — build, release, Store and VM workflows for any DevEcosystem app.");
        root.Options.Add(projectOption);
        root.Options.Add(verbosityOption);
        root.Options.Add(formatOption);
        root.Options.Add(noAnsiOption);

        var info = new Command("info", "Show the resolved project context (.devcli.json + csproj versions).");
        root.Subcommands.Add(info);
        info.SetAction((ParseResult pr) => RunInfo(
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption)));

        var doctor = new Command("doctor", "Check prerequisites for one workflow (read-only). Default: basic.");
        var dVm = new Option<string>("--vm") { Description = "Check a specific capture VM (default: manifest or legacy)." };
        var dUser = new Option<string>("--user") { Description = "Guest user for the VM check (default: manifest or legacy)." };
        var dWorkflow = new Option<string>("--workflow") { Description = "Workflow: basic|build|store-portal|store-api|hyperv|sandbox|all (default: basic)." };
        var dFull = new Option<bool>("--full") { Description = "For store-portal or all, include the live portal-login check (starts a headless browser)." };
        doctor.Options.Add(dVm);
        doctor.Options.Add(dUser);
        doctor.Options.Add(dWorkflow);
        doctor.Options.Add(dFull);
        root.Subcommands.Add(doctor);
        doctor.SetAction((ParseResult pr, CancellationToken cancellationToken) => RunDoctorAsync(
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption),
            pr.GetValue(dVm) ?? string.Empty,
            pr.GetValue(dUser) ?? string.Empty,
            pr.GetValue(dWorkflow) ?? string.Empty,
            pr.GetValue(dFull),
            cancellationToken));

        var init = new Command("init", "Initialize a repo for deco (writes .devcli.json + Scripts/dev.ps1). E.g. deco init --app-id MyApp --locales en-US,fr-FR");
        var iAppId = new Option<string>("--app-id") { Description = "App ID (default: manifest, csproj, or folder name)." };
        var iStoreId = StoreIdOption("Store Product ID (optional).");
        var iCsproj = new Option<string>("--csproj") { Description = "Main .csproj path (default: auto-detected)." };
        var iLocales = new Option<string>("--locales") { Description = "Comma-separated BCP-47 locales (default: en-US)." };
        var iVmName = new Option<string>("--vm-name") { Description = "Capture VM name (optional)." };
        var iVmUser = new Option<string>("--vm-user") { Description = "Capture VM user (optional)." };
        var iInteractive = new Option<bool>("--interactive") { Description = "Guide configuration, preview files, and confirm before writing." };
        var iForce = new Option<bool>("--force") { Description = "Overwrite existing .devcli.json / dev.ps1." };
        var iDryRun = new Option<bool>("--dry-run") { Description = "Print the plan, write nothing." };
        init.Options.Add(iAppId);
        init.Options.Add(iStoreId);
        init.Options.Add(iCsproj);
        init.Options.Add(iLocales);
        init.Options.Add(iVmName);
        init.Options.Add(iVmUser);
        init.Options.Add(iInteractive);
        init.Options.Add(iForce);
        init.Options.Add(iDryRun);
        root.Subcommands.Add(init);
        init.SetAction((ParseResult pr) => RunInit(
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption),
            pr.GetValue(iAppId) ?? string.Empty,
            pr.GetValue(iStoreId) ?? string.Empty,
            pr.GetValue(iCsproj) ?? string.Empty,
            pr.GetValue(iLocales) ?? string.Empty,
            pr.GetValue(iVmName) ?? string.Empty,
            pr.GetValue(iVmUser) ?? string.Empty,
            pr.GetValue(iInteractive),
            pr.GetValue(iForce),
            pr.GetValue(iDryRun)));

        var onboard = new Command("onboard", "Show the read-only app-to-Store onboarding path, prerequisites, and owner-controlled steps.");
        root.Subcommands.Add(onboard);
        onboard.SetAction((ParseResult pr) => RunOnboard(
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption)));

        AddScaffoldAndVersionCommands(root, globals);
        AddBuildAndReleaseCommands(root, globals);
        AddStoreCommands(root, globals);
        var wack = new Command("wack", "Run the Windows App Certification Kit and report subtest failures. E.g. deco wack --package App.msix --elevate");
        root.Subcommands.Add(wack);
        var wPackage = new Option<string>("--package") { Description = "Package or bundle path (.msix/.msixbundle; not .msixupload)." };
        var wReport = new Option<string>("--report") { Description = "Report XML path (default: temp wack-<name>.xml)." };
        var wElevate = new Option<bool>("--elevate") { Description = "Re-launch elevated on UAC (one click) when not admin." };
        var wParseOnly = new Option<bool>("--parse-only") { Description = "Gate on an existing report; skip the appcert run." };
        var wTimeout = new Option<int>("--timeout-sec") { Description = "appcert timeout in seconds (default: 1500)." };
        var wFailurePolicy = new Option<string>("--failure-policy")
        {
            Description = "strict=any failed/unknown subtest; required-only=overall result; report-only=never gate (default: required-only).",
            DefaultValueFactory = _ => "required-only",
        };
        var wDryRun = new Option<bool>("--dry-run") { Description = "Validate inputs + probe appcert, run nothing." };
        wack.Options.Add(wPackage);
        wack.Options.Add(wReport);
        wack.Options.Add(wElevate);
        wack.Options.Add(wParseOnly);
        wack.Options.Add(wTimeout);
        wack.Options.Add(wFailurePolicy);
        wack.Options.Add(wDryRun);
        wack.SetAction((ParseResult pr) => RunWack(
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption),
            pr.GetValue(wPackage) ?? string.Empty,
            pr.GetValue(wReport) ?? string.Empty,
            pr.GetValue(wElevate),
            pr.GetValue(wParseOnly),
            pr.GetValue(wTimeout),
            pr.GetValue(wDryRun),
            pr.GetValue(wFailurePolicy) ?? "required-only"));

        var msstore = new Command("msstore", "Microsoft Store Developer CLI workflows.");
        root.Subcommands.Add(msstore);
        var configure = new Command("configure", "Configure msstore from flags or env (lengths echoed, secrets never shown). E.g. deco msstore configure --dry-run");
        var cTenant = new Option<string>("--tenant-id") { Description = "Partner Center tenant ID." };
        var cSeller = new Option<string>("--seller-id") { Description = "Partner Center seller ID." };
        var cClient = new Option<string>("--client-id") { Description = "Entra app client ID." };
        var cSecret = new Option<string>("--client-secret") { Description = "Entra app secret (never logged)." };
        var cThumb = new Option<string>("--cert-thumbprint") { Description = "Auth certificate thumbprint (alternative to secret)." };
        var cCertFile = new Option<string>("--cert-file") { Description = "Auth certificate .pfx path (alternative to secret)." };
        var cCertPass = new Option<string>("--cert-password") { Description = "Auth certificate password (never logged)." };
        var cVerify = new Option<bool>("--verify") { Description = "Run `msstore apps list` afterwards." };
        var cDryRun = new Option<bool>("--dry-run") { Description = "Resolve + preview (names only, never values), run nothing." };
        configure.Options.Add(cTenant);
        configure.Options.Add(cSeller);
        configure.Options.Add(cClient);
        configure.Options.Add(cSecret);
        configure.Options.Add(cThumb);
        configure.Options.Add(cCertFile);
        configure.Options.Add(cCertPass);
        configure.Options.Add(cVerify);
        configure.Options.Add(cDryRun);
        msstore.Subcommands.Add(configure);
        configure.SetAction((ParseResult pr) => RunMsstoreConfigure(
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption),
            pr.GetValue(cTenant) ?? string.Empty,
            pr.GetValue(cSeller) ?? string.Empty,
            pr.GetValue(cClient) ?? string.Empty,
            pr.GetValue(cSecret) ?? string.Empty,
            pr.GetValue(cThumb) ?? string.Empty,
            pr.GetValue(cCertFile) ?? string.Empty,
            pr.GetValue(cCertPass) ?? string.Empty,
            pr.GetValue(cVerify),
            pr.GetValue(cDryRun)));

        var publish = new Command("publish", "One-command Store publish via the msstore CLI. E.g. deco msstore publish --dry-run");
        var pubMsix = new Option<string>("--msixupload") { Description = "Package path (default: newest Releases/Msix/*.msixupload|*.msix)." };
        var pubAppId = new Option<string>("--app-id") { Description = "Store Product ID (required)." };
        var pubFlight = new Option<string>("--flight-id") { Description = "Flight ID (optional)." };
        var pubRollout = new Option<int>("--rollout") { Description = "Package rollout 0-100 (default: unset)." };
        var pubPrice = new Option<string>("--price-id") { Description = "Base price tier, owner-confirmed (e.g. Tier3). Never guessed, never Free-by-default." };
        var pubAllowMigration = new Option<bool>("--allow-pricing-migration") { Description = "REQUIRED to migrate advanced/per-market pricing to a single tier (explicit owner decision)." };
        var pubUploadTimeout = new Option<int>("--upload-timeout-sec") { Description = "Upload timeout (default: 1200)." };
        var pubNoCommit = new Option<bool>("--no-commit") { Description = "Draft only (inspect in Partner Center)." };
        var pubWait = new Option<bool>("--wait") { Description = "Poll certification after commit." };
        var pubStatusOnly = new Option<bool>("--status-only") { Description = "Print submission status and exit." };
        var pubDeleteDraft = new Option<bool>("--delete-draft") { Description = "Delete the pending draft and exit." };
        var pubDryRun = new Option<bool>("--dry-run") { Description = "Validate + preview, run nothing." };
        publish.Options.Add(pubMsix);
        publish.Options.Add(pubAppId);
        publish.Options.Add(pubFlight);
        publish.Options.Add(pubRollout);
        publish.Options.Add(pubPrice);
        publish.Options.Add(pubAllowMigration);
        publish.Options.Add(pubUploadTimeout);
        publish.Options.Add(pubNoCommit);
        publish.Options.Add(pubWait);
        publish.Options.Add(pubStatusOnly);
        publish.Options.Add(pubDeleteDraft);
        publish.Options.Add(pubDryRun);
        msstore.Subcommands.Add(publish);
        publish.SetAction((ParseResult pr) => RunMsstorePublish(
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(formatOption) ?? "table",
            pr.GetValue(noAnsiOption),
            pr.GetValue(pubMsix) ?? string.Empty,
            pr.GetValue(pubAppId) ?? string.Empty,
            pr.GetValue(pubFlight) ?? string.Empty,
            pr.GetValue(pubRollout),
            pr.GetValue(pubPrice) ?? string.Empty,
            pr.GetValue(pubAllowMigration),
            pr.GetValue(pubUploadTimeout),
            pr.GetValue(pubNoCommit),
            pr.GetValue(pubWait),
            pr.GetValue(pubStatusOnly),
            pr.GetValue(pubDeleteDraft),
            pr.GetValue(pubDryRun)));

        AddVmCommands(root, globals);
        AddSandboxCommands(root, globals);
        var completions = new Command("completions", "Print a shell-completion script (powershell|bash|zsh). E.g. deco completions --shell powershell");
        var cmShell = new Option<string>("--shell") { Description = "Target shell (powershell|bash|zsh)." };
        completions.Options.Add(cmShell);
        root.Subcommands.Add(completions);
        completions.SetAction((ParseResult pr) => RunCompletions(root, pr.GetValue(cmShell) ?? "powershell"));

        var mcp = new Command("mcp", "Run deco as a Model Context Protocol (MCP) stdio server for AI agents. E.g. deco mcp");
        root.Subcommands.Add(mcp);
        mcp.SetAction((ParseResult _, CancellationToken cancellationToken) => RunMcpAsync(cancellationToken));

        var ui = new Command("ui", "Open the interactive full-screen TUI (command browser, live output, history).");
        root.Subcommands.Add(ui);
        ui.SetAction((ParseResult pr) => RunUi(
            root,
            pr.GetValue(projectOption),
            pr.GetValue(verbosityOption) ?? "normal",
            pr.GetValue(noAnsiOption)));

        // Colorized --help at every level (single choke point: root's
        // HelpOption action covers subcommands too). Layout stays 100%
        // System.CommandLine; only the tinting is ours (gray explanations,
        // cyan names/usage, yellow headers; byte-identical when plain).
        foreach (var helpOpt in root.Options.OfType<System.CommandLine.Help.HelpOption>())
        {
            helpOpt.Action = new ColorHelpAction(noAnsiOption);
        }

        return await root.Parse(args).InvokeAsync();
    }

    /// <summary>Renders default help, then tints it. Never changes layout or exit codes.</summary>
    private sealed class ColorHelpAction : System.CommandLine.Invocation.SynchronousCommandLineAction
    {
        private static readonly bool DefaultClearsParseErrors = new System.CommandLine.Help.HelpAction().ClearsParseErrors;

        private readonly Option<bool> _noAnsi;

        public ColorHelpAction(Option<bool> noAnsi) => _noAnsi = noAnsi;

        public override bool ClearsParseErrors => DefaultClearsParseErrors;

        public override int Invoke(ParseResult pr)
        {
            bool noAnsi;
            try
            {
                noAnsi = pr.GetValue(_noAnsi);
            }
            catch
            {
                noAnsi = true;
            }

            var capture = new StringWriter();
            TextWriter saved = Console.Out;
            int code;
            try
            {
                Console.SetOut(capture);
                code = new System.CommandLine.Help.HelpAction().Invoke(pr);
            }
            finally
            {
                Console.SetOut(saved);
            }

            Console.Write(DevCli.Commands.HelpColorizer.Colorize(capture.ToString(), noAnsi));
            return code;
        }
    }

    private static bool ValidateGlobals(string verbosity, string format, out string error)
    {
        if (!CliConstants.ValidVerbosity.Contains(verbosity.Trim().ToLowerInvariant()))
        {
            error = $"Invalid --verbosity '{verbosity}'. Valid: {string.Join("|", CliConstants.ValidVerbosity)}.";
            return false;
        }

        if (!CliConstants.ValidFormats.Contains(format.Trim().ToLowerInvariant()))
        {
            error = $"Invalid --format '{format}'. Valid: {string.Join("|", CliConstants.ValidFormats)}.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Handler guard replacing the repeated ValidateGlobals block: prints the
    /// error and returns the usage exit code when globals are invalid, else null.
    /// </summary>
    private static int? InvalidGlobalsExit(string verbosity, string format)
    {
        if (ValidateGlobals(verbosity, format, out string error))
        {
            return null;
        }

        Console.Error.WriteLine(error);
        return ExitCodes.UsageOrAuthNeeded;
    }

    private static void EmitJson(object payload) =>
        Console.WriteLine(JsonSerializer.Serialize(payload, JsonOptions));

    private static int RunCompletions(Command root, string shell)
    {
        try
        {
            var entries = DevCli.Commands.CompletionsService.BuildEntries(root);
            Console.Write(DevCli.Commands.CompletionsService.Emit(shell, CliConstants.ToolName, entries));
            return ExitCodes.Success;
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }
    }

    private static int RunInfo(string? project, string verbosity, string format, bool noAnsi)
    {
        if (InvalidGlobalsExit(verbosity, format) is int exit) return exit;

        verbosity = verbosity.Trim().ToLowerInvariant();
        format = format.Trim().ToLowerInvariant();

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

        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "info",
                repoRoot = ctx.RepoRoot,
                appId = ctx.AppId,
                csproj = ctx.CsprojPath,
                versionCsproj = ctx.Version,
                informationalVersion = ctx.InformationalVersion,
                storeAppId = ctx.StoreAppId,
                manifestFound = ctx.IsManifestFound,
            });
            return ExitCodes.Success;
        }

        if (verbosity == "quiet")
        {
            Console.WriteLine(ctx.AppId);
            return ExitCodes.Success;
        }

        if (noAnsi)
        {
            Console.WriteLine($"Tool: {CliConstants.ToolName} {CliConstants.Version}");
            Console.WriteLine($"Repo: {ctx.RepoRoot}");
            Console.WriteLine($"App:  {ctx.AppId}");
            Console.WriteLine($"Csproj: {ctx.CsprojPath ?? "(none)"}");
            Console.WriteLine($"Version: {ctx.Version ?? "(none)"}  Informational: {ctx.InformationalVersion ?? "(none)"}");
            Console.WriteLine($"StoreAppId: {ctx.StoreAppId ?? "(none)"}  Manifest: {(ctx.IsManifestFound ? "found" : "not found (defaults used)")}");
            return ExitCodes.Success;
        }

        DevCli.Commands.CliConsole.KeyValues(
            [("Tool", $"{CliConstants.ToolName} {CliConstants.Version}"),
                ("Repo", ctx.RepoRoot),
                ("App", ctx.AppId),
                ("Csproj", ctx.CsprojPath ?? "(none)"),
                ("Version", ctx.Version ?? "(none)"),
                ("Informational", ctx.InformationalVersion ?? "(none)"),
                ("StoreAppId", ctx.StoreAppId ?? "(none)"),
                ("Manifest", ctx.IsManifestFound ? "found" : "not found (defaults used)")],
            noAnsi);

        if (verbosity == "detailed")
        {
            DevCli.Commands.CliConsole.Info(
                "Discovery: --project flag > .devcli.json walk-up > .git root > *.csproj heuristic.", noAnsi);
        }

        return ExitCodes.Success;
    }

    private static ProcessResult RunTool(
        IProcessRunner runner, string exe, List<string> args, string? workDir, TimeSpan timeout, string what)
    {
        ProcessResult r;
        try
        {
            r = runner.RunAsync(exe, args, workDir, timeout).GetAwaiter().GetResult();
        }
        catch (DecoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DecoException($"{what} failed to start ({exe}): {ex.Message}", "tool-start-failed");
        }

        if (r.ExitCode != 0)
        {
            string tail = (r.StdErr + "\n" + r.StdOut).Trim();
            if (tail.Length > 2000)
            {
                tail = tail[^2000..];
            }

            throw new DecoException($"{what} failed (exit {r.ExitCode}).\n{tail}", "tool-failed");
        }

        return r;
    }

    private static bool IsCurrentUserAdmin()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return IsWindowsAdmin();
    }

    [SupportedOSPlatform("windows")]
    private static bool IsWindowsAdmin()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(id)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    private sealed record ShotProvenance(StoreShots.Provenance Provenance, string PlanSha, StoreShots.ShotPlan Plan);

    private static string StoreCred(string flag, params string[] envNames)
    {
        if (!string.IsNullOrWhiteSpace(flag))
        {
            return flag;
        }

        foreach (string n in envNames)
        {
            string? v = Environment.GetEnvironmentVariable(n);
            if (!string.IsNullOrWhiteSpace(v))
            {
                return v;
            }
        }

        return string.Empty;
    }

    private static readonly string[] ReleaseStageNames = ReleaseStages.All;

    /// <summary>Runs this same CLI as a child with live-streamed output + log file. Returns the exit code.</summary>
    private static int RunDecoChild(string[] childArgs, string workDir, TimeSpan timeout, string? logPath)
    {
        (string fileName, List<string> preArgs) = DevCli.Commands.SelfLaunch.LaunchPrefix();
        if (string.IsNullOrWhiteSpace(fileName))
        {
            Console.Error.WriteLine("Error: Cannot determine own executable for stage delegation.");
            return ExitCodes.Error;
        }

        var argList = preArgs.Concat(childArgs).ToList();

        static string Q(string s) => "\"" + s + "\"";
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = workDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        foreach (string a in argList)
        {
            proc.StartInfo.ArgumentList.Add(a);
        }

        StreamWriter? log = null;
        try
        {
            if (logPath is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                log = new StreamWriter(logPath, append: false, Encoding.UTF8);
            }

            proc.Start();
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    return;
                }

                Console.WriteLine(e.Data);
                log?.WriteLine(e.Data);
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    return;
                }

                Console.Error.WriteLine(e.Data);
                log?.WriteLine(e.Data);
            };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            bool exited = proc.WaitForExit((int)timeout.TotalMilliseconds);
            if (!exited)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                Console.Error.WriteLine($"Stage timed out after {timeout.TotalSeconds}s: {Q(string.Join(" ", childArgs))}");
                return ExitCodes.Error;
            }

            return proc.ExitCode;
        }
        finally
        {
            log?.Dispose();
        }
    }

    private const string GuestProbePs =
        "$q = (quser 2>&1 | Out-String).Trim() -replace \"\\s+\", \" \"\n"
        + "$m = [regex]::Match($q, \"$env:DECO_VM_USER\\s+(console|rdp-tcp#\\d+)\\s+(\\d+)\\s+(\\w+)\")\n"
        + "$sid = $null; $sname = ''; $sstate = ''\n"
        + "if ($m.Success) { $sname = $m.Groups[1].Value; $sid = [int]$m.Groups[2].Value; $sstate = $m.Groups[3].Value }\n"
        + "$locked = $false; $explorer = $false\n"
        + "if ($null -ne $sid) {\n"
        + "  $locked = ($null -ne (Get-Process -Name logonui -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $sid }))\n"
        + "  $explorer = ($null -ne (Get-Process -Name explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $sid }))\n"
        + "}\n"
        + "$b = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime().ToString('o')\n"
        + "$free = [math]::Round((Get-PSDrive C).Free / 1GB, 1)\n"
        + "$ddot = Join-Path $env:LOCALAPPDATA 'Microsoft\\dotnet\\dotnet.exe'\n"
        + "[pscustomobject]@{ Q = $q; Boot = $b; Sid = $sid; SName = $sname; State = $sstate; Locked = $locked; Explorer = $explorer; FreeGB = $free; HasDotnet = (Test-Path -LiteralPath $ddot) } | ConvertTo-Json -Compress";

    private sealed record GuestProbeResult(
        string Q, string Boot, int? Sid, string SessionName, string State,
        bool Locked, bool Explorer, double FreeGB, bool HasDotnet);

    private sealed record VmPreflight(string BootUtc, int SessionId, string Size);

    /// <summary>RDP session id + deco's viewer PID (0 when no viewer tracked).</summary>
    private sealed record VmSession(int Sid, int ViewerPid);

}

