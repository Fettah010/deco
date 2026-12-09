namespace DevCli.Tui.Commands;

/// <summary>
/// The TUI's command knowledge: a curated layer (friendly names, risk, dry-run,
/// interactive-only) over the live System.CommandLine snapshot. New CLI commands
/// still appear in the browser (conservatively treated as mutating) so the UI can
/// never go stale or hide capability.
/// </summary>
public sealed class TuiCommandCatalog
{
    public const string CategoryProject = "Project";
    public const string CategoryHealth = "Health";
    public const string CategoryBuild = "Build";
    public const string CategoryLab = "VM & Sandbox";
    public const string CategoryStore = "Store";
    public const string CategoryRelease = "Release";
    public const string CategoryGeneral = "General";

    public static readonly string[] Categories =
    [
        CategoryProject, CategoryHealth, CategoryBuild, CategoryLab, CategoryStore, CategoryRelease, CategoryGeneral,
    ];

    private static readonly TuiCommandDescriptor[] CuratedCommands =
    [
        new("info", CategoryHealth, "Project info", "Show the resolved project context (.devcli.json + csproj versions).", CommandRisk.ReadOnly),
        new("doctor", CategoryHealth, "Doctor", "Check prerequisites for one workflow. Read-only, scoped per workflow.", CommandRisk.ReadOnly, Example: "doctor --workflow basic"),
        new("onboard", CategoryHealth, "Onboarding path", "Show the read-only app-to-Store onboarding path and owner steps.", CommandRisk.ReadOnly),

        new("build msix", CategoryBuild, "MSIX package", "Pack an MSIX (+ .appinstaller / .msixupload).", CommandRisk.LocalMutating, SupportsDryRun: true, Example: "build msix --validate"),
        new("build velopack", CategoryBuild, "Velopack release", "Publish + vpk pack (+ upload) a Velopack release.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("smoke", CategoryBuild, "Velopack smoke test", "Local Velopack smoke test without GitHub (1.0.0 + update).", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("test pipeline", CategoryBuild, "Quality gate", "Build with zero warnings + run tests. Never publishes or packs.", CommandRisk.LocalMutating),
        new("test parity", CategoryBuild, "Template parity", "App-vs-template mirror check.", CommandRisk.ReadOnly),
        new("wack", CategoryBuild, "WACK validation", "Run the Windows App Certification Kit and report subtest failures.", CommandRisk.LocalMutating),

        new("init", CategoryProject, "Initialize project", "Write .devcli.json + Scripts/dev.ps1 for this repo.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("scaffold listing", CategoryProject, "Store listing draft", "Draft Partner Center listing files from README.md.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("scaffold protocol", CategoryProject, "Deep-link protocol", "Register the app deep-link URI scheme (HKCU, per-user).", CommandRisk.SystemMutating, SupportsDryRun: true),
        new("scaffold icon", CategoryProject, "App icons", "Regenerate app.ico + Logo PNGs from one square PNG.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("scaffold shortcut", CategoryProject, "Desktop shortcuts", "Create desktop shortcuts (launch + dev loop).", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("scaffold splash", CategoryProject, "Setup splash", "Render the Velopack Setup.exe splash (640x400).", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("version bump", CategoryProject, "Bump version", "Bump csproj + CITATION.cff + CHANGELOG.md together.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("version weight", CategoryProject, "Payload weight", "Publish win-x64 Release to temp and compare size vs baseline.", CommandRisk.LocalMutating),
        new("update", CategoryProject, "Self-update", "Check for a stable release and offer to install it.", CommandRisk.SystemMutating, SupportsDryRun: true, InteractiveOnly: true, Example: "update --check"),

        new("vm capture", CategoryLab, "VM screenshots", "Host-driven screenshot capture in the capture VM.", CommandRisk.SystemMutating),
        new("vm provision", CategoryLab, "VM provision", "Run the guest provisioning script inside the VM.", CommandRisk.SystemMutating, SupportsDryRun: true),
        new("vm protect", CategoryLab, "VM hardening", "Harden the guest (WU, sleep, lock, timezone, autologon).", CommandRisk.SystemMutating, SupportsDryRun: true),
        new("vm new", CategoryLab, "Create capture VM", "One-time build of the capture VM (needs elevation).", CommandRisk.SystemMutating, SupportsDryRun: true),
        new("vm credential", CategoryLab, "VM credential", "Verify the guest password, then store it DPAPI-encrypted.", CommandRisk.SystemMutating, InteractiveOnly: true),
        new("vm reset-password", CategoryLab, "VM password reset", "Rotate guest + autologon password and store it.", CommandRisk.SystemMutating, InteractiveOnly: true),
        new("vm rdp-trust", CategoryLab, "RDP trust", "One-time silent-RDP trust (needs elevation).", CommandRisk.SystemMutating, SupportsDryRun: true),
        new("vm resolution", CategoryLab, "VM resolution", "Set the guest console resolution (needs a console desktop).", CommandRisk.SystemMutating),
        new("vm wait-unlocked", CategoryLab, "Wait for unlock", "Poll until the guest session is usable or the timeout hits.", CommandRisk.ReadOnly),
        new("sandbox capture", CategoryLab, "Sandbox screenshots", "Capture screenshots in a disposable Windows Sandbox.", CommandRisk.SystemMutating),
        new("sandbox provision", CategoryLab, "Sandbox provision", "Fetch the Sandbox guest dependencies (FlaUI stack).", CommandRisk.SystemMutating),
        new("sandbox status", CategoryLab, "Sandbox status", "Report a capture run (sentinels + progress tail + shots).", CommandRisk.ReadOnly),
        new("sandbox diagnose", CategoryLab, "Sandbox diagnose", "Probe a Sandbox boot (env, resolution, windows, UI tree).", CommandRisk.SystemMutating),
        new("sandbox kill", CategoryLab, "Close sandbox", "Close any running Sandbox (frees the single-session slot).", CommandRisk.SystemMutating),

        new("store pricing", CategoryStore, "Submission pricing", "Read per-market pricing; --set writes overrides. Read before you change.", CommandRisk.RemoteMutating, LongRunning: true),
        new("store price", CategoryStore, "Base price", "Set Partner Center base currency + retail price (interactive).", CommandRisk.RemoteMutating, InteractiveOnly: true),
        new("store inspect", CategoryStore, "Inspect submission", "Inspect the remote submission draft and diff it with local source.", CommandRisk.RemoteRead),
        new("store listings", CategoryStore, "Validate listings", "Validate Store/ListingSource (words, translations, approval).", CommandRisk.ReadOnly),
        new("store plan", CategoryStore, "Submission plan", "Build the offline submission contract (payload + ZIP + plan JSON).", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("store review", CategoryStore, "Review gallery", "Build the read-only review gallery (index.html + index.json).", CommandRisk.LocalMutating),
        new("store evidence", CategoryStore, "Evidence bundle", "Assemble the release-evidence bundle.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("store shots", CategoryStore, "Screenshot manifest", "Validate (or create) the screenshot manifest.", CommandRisk.LocalMutating, SupportsDryRun: true),
        new("store cert-watch", CategoryStore, "Certification watch", "Watch Partner Center certification. Long-running: prefer your own terminal.", CommandRisk.RemoteRead, LongRunning: true),
        new("store portal", CategoryStore, "Portal submission", "Checkpointed Partner Center submission driver (headless-first).", CommandRisk.RemoteMutating, LongRunning: true),
        new("store portal-auth", CategoryStore, "Portal sign-in", "Partner Center login session (persistent profile, headed browser).", CommandRisk.RemoteRead, InteractiveOnly: true),
        new("store portal-price", CategoryStore, "Portal price driver", "Partner Center base-price driver with step screenshots.", CommandRisk.RemoteMutating, LongRunning: true),
        new("store portal-setup", CategoryStore, "Portal prerequisites", "Install or verify CloakBrowser and Playwright browsers.", CommandRisk.SystemMutating),
        new("store submit", CategoryStore, "Submit package", "Submit a .msixupload via the Partner Center API (commit + poll).", CommandRisk.RemoteMutating),
        new("store upload-shots", CategoryStore, "Upload screenshots", "Upload ordered screenshots from language-named folders.", CommandRisk.RemoteMutating),
        new("store fill-listing", CategoryStore, "Fill listing", "Fill Partner Center listing fields from the local listing source.", CommandRisk.RemoteMutating),
        new("store approve", CategoryStore, "Approval receipt", "Record a human approval receipt for the submission.", CommandRisk.LocalMutating),
        new("msstore configure", CategoryStore, "msstore configure", "Configure msstore from flags or env. Secrets never echoed.", CommandRisk.LocalMutating, InteractiveOnly: true),
        new("msstore publish", CategoryStore, "msstore publish", "One-command Store publish via the msstore CLI.", CommandRisk.RemoteMutating, SupportsDryRun: true),

        new("release store", CategoryRelease, "Store release pipeline", "Green tree to committed Partner Center submission (7 stages).", CommandRisk.RemoteMutating, SupportsDryRun: true),
        new("github upload", CategoryRelease, "GitHub release upload", "Ship an already-packed Releases/ folder to GitHub Releases.", CommandRisk.RemoteMutating, SupportsDryRun: true),

        new("ui", CategoryGeneral, "Interactive TUI", "Open the full-screen TUI. You are already in it — run `deco ui` in a terminal instead.", CommandRisk.ReadOnly, InteractiveOnly: true),
        new("completions", CategoryGeneral, "Shell completions", "Print a completion script (powershell|bash|zsh).", CommandRisk.ReadOnly, Example: "completions --shell powershell"),
        new("mcp", CategoryGeneral, "MCP server", "Run deco as an MCP stdio server for AI agents (blocks the terminal).", CommandRisk.ReadOnly, InteractiveOnly: true),
    ];

    private readonly List<TuiCommandInfo> _leaves;
    private readonly Dictionary<string, TuiCommandInfo> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TuiCommandDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);

    public TuiCommandCatalog(IReadOnlyList<TuiCommandInfo> liveCommands)
    {
        ArgumentNullException.ThrowIfNull(liveCommands);

        foreach (TuiCommandInfo info in liveCommands)
        {
            _byPath[info.Path] = info;
        }

        foreach (TuiCommandDescriptor descriptor in CuratedCommands)
        {
            _descriptors[descriptor.Path] = descriptor;
        }

        // Leaf commands only: parents like "build" just print help when run.
        _leaves = liveCommands
            .Where(c => !liveCommands.Any(other =>
                other.Path.Length > c.Path.Length &&
                other.Path.StartsWith(c.Path + " ", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<TuiCommandDescriptor> Curated => CuratedCommands;

    public TuiCommandDescriptor Describe(string path)
    {
        if (_descriptors.TryGetValue(path, out TuiCommandDescriptor? curated))
        {
            return curated;
        }

        string[] segments = path.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string name = segments.Length == 0 ? path : segments[^1];
        string description = _byPath.TryGetValue(path, out TuiCommandInfo? info) && !string.IsNullOrWhiteSpace(info.Description)
            ? info.Description
            : "No description in the current command tree.";
        return new TuiCommandDescriptor(path, CategoryGeneral, name, description, InferRisk(path), SupportsDryRun: SupportsDryRunFromTree(path));
    }

    public IReadOnlyList<TuiCommandDescriptor> ForCategory(string category) =>
        Curated.Where(d => string.Equals(d.Category, category, StringComparison.OrdinalIgnoreCase) && Exists(d.Path))
            .ToList();

    public bool Exists(string path) => _byPath.ContainsKey(path);

    public IReadOnlyList<string> QuickActions =>
    [
        "info", "doctor --workflow basic", "build msix --validate", "store listings", "store pricing", "release store --dry-run",
    ];

    /// <summary>Returns live option names for the longest command path prefix of the tokens.</summary>
    public IReadOnlyList<string> OptionsFor(string path) =>
        _byPath.TryGetValue(path, out TuiCommandInfo? info) ? info.Options : [];

    public bool TryResolve(string commandLine, out CommandInvocation? invocation, out string error)
    {
        invocation = null;
        if (!CommandLineTokenizer.TryTokenize(commandLine, out IReadOnlyList<string> tokens, out error))
        {
            return false;
        }

        if (tokens.Count == 0)
        {
            error = "Type a command, e.g. doctor --workflow basic.";
            return false;
        }

        for (int take = tokens.Count; take >= 1; take--)
        {
            string candidate = string.Join(' ', tokens.Take(take));
            if (!_byPath.ContainsKey(candidate))
            {
                continue;
            }

            List<string> args = tokens.Skip(take).ToList();
            TuiCommandDescriptor descriptor = Describe(candidate);
            bool hasDryRun = args.Any(a =>
                string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith("--dry-run=", StringComparison.OrdinalIgnoreCase));
            invocation = new CommandInvocation(
                candidate,
                args,
                descriptor.Risk,
                descriptor.SupportsDryRun || SupportsDryRunFromTree(candidate),
                hasDryRun,
                descriptor.InteractiveOnly);
            error = string.Empty;
            return true;
        }

        error = $"Unknown command '{tokens[0]}'. Press Ctrl+K for the command palette.";
        return false;
    }

    public IReadOnlyList<TuiSuggestion> Suggest(string text, int limit = 14)
    {
        if (!CommandLineTokenizer.TryTokenize(text ?? string.Empty, out IReadOnlyList<string> tokens, out _))
        {
            return [];
        }

        if (tokens.Count == 0)
        {
            return _leaves
                .Where(c => _descriptors.ContainsKey(c.Path))
                .OrderBy(c => Array.IndexOf(Categories, _descriptors[c.Path].Category))
                .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .Select(c => ToSuggestion(Describe(c.Path)))
                .ToList();
        }

        string last = tokens[^1];
        if (last.StartsWith('-', StringComparison.Ordinal))
        {
            string? path = LongestPath(tokens.Take(tokens.Count - 1).ToList())
                ?? LongestPath(tokens);
            if (path is not null)
            {
                return OptionsFor(path)
                    .Where(o => o.StartsWith(last, StringComparison.OrdinalIgnoreCase))
                    .Take(limit)
                    .Select(o => new TuiSuggestion(o, o, Describe(path).Name, "option", true))
                    .ToList();
            }
        }

        string[] words = tokens.Where(t => !t.StartsWith('-', StringComparison.Ordinal)).ToArray();
        if (words.Length == 0)
        {
            return [];
        }

        string joined = string.Join(' ', words);
        return _leaves
            .Where(c => Matches(c, words))
            .OrderBy(c => c.Path.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(c => ToSuggestion(Describe(c.Path)))
            .ToList();
    }

    private static bool Matches(TuiCommandInfo info, IReadOnlyList<string> words)
    {
        string haystack = info.Path + " " + info.Description;
        return words.All(w => haystack.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private string? LongestPath(IReadOnlyList<string> tokens)
    {
        for (int take = tokens.Count; take >= 1; take--)
        {
            string candidate = string.Join(' ', tokens.Take(take));
            if (_byPath.ContainsKey(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private TuiSuggestion ToSuggestion(TuiCommandDescriptor d) =>
        new(d.Path, d.Path, d.Description, d.Risk.Badge(), false);

    private bool SupportsDryRunFromTree(string path) =>
        _byPath.TryGetValue(path, out TuiCommandInfo? info) &&
        info.Options.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);

    private static CommandRisk InferRisk(string path)
    {
        string p = path.ToLowerInvariant();
        string[] readOnly = [" status", " info", "inspect", "plan", "evidence", "review", "listings", "validate", "shots", "onboard", "completions", "wait-unlocked", "diagnose"];
        if (readOnly.Any(p.Contains))
        {
            return CommandRisk.ReadOnly;
        }

        string[] remote = ["submit", "publish", "upload", "pricing", "price", "release", "fill-listing", "portal"];
        if (remote.Any(p.Contains))
        {
            return CommandRisk.RemoteMutating;
        }

        string[] system = ["vm ", "sandbox", "protocol", "update", "setup", "kill"];
        if (system.Any(p.Contains))
        {
            return CommandRisk.SystemMutating;
        }

        return CommandRisk.LocalMutating;
    }
}
