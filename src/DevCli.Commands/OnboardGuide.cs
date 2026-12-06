namespace DevCli.Commands;

public static class OnboardGuide
{
    public sealed record Stage(
        string Id,
        string Title,
        string Status,
        string Detail,
        string NextAction,
        string? Url);

    public sealed record Report(
        string RepoRoot,
        string AppId,
        Stage[] Stages,
        DoctorChecks.Check[] Checks);

    public static Report Create(Core.ProjectContext context, IReadOnlyList<DoctorChecks.Check> checks)
    {
        var byId = checks.ToDictionary(check => check.Id, StringComparer.Ordinal);
        DoctorChecks.Check manifest = byId["manifest"];

        return new Report(
            context.RepoRoot,
            context.AppId,
            [
                new Stage(
                    "install",
                    "Install deco",
                    "ready",
                    "The self-contained Windows x64 release does not require .NET; source installation and development do.",
                    "Run `deco --version` to confirm the installed version.",
                    "https://github.com/Fettah010/deco/releases"),
                new Stage(
                    "configure",
                    "Configure this repository",
                    manifest.Status == DoctorChecks.Pass ? "ready" : "needs-action",
                    manifest.Detail,
                    manifest.Status == DoctorChecks.Pass
                        ? "Review the resolved settings with `deco info`."
                        : "Run `deco init --interactive` or pass explicit values to `deco init`.",
                    null),
                new Stage(
                    "local-validation",
                        "Check local build prerequisites",
                        "not-checked",
                        "Requirements depend on the app and packaging workflow. This guide does not probe for the .NET SDK or Windows packaging tools.",
                    "Check the selected command's prerequisites with `deco doctor --workflow build`.",
                    null),
                new Stage(
                        "store-prerequisites",
                        "Check Store workflow prerequisites",
                        "not-checked",
                        "Portal and Store API workflows have different requirements. This guide does not inspect credentials or browser profiles.",
                        "Use `deco doctor --workflow store-portal` or `deco doctor --workflow store-api` as appropriate.",
                        null),
                new Stage(
                        "capture-prerequisites",
                        "Check optional capture backends",
                        "not-checked",
                        "Hyper-V and Windows Sandbox are optional and are only needed when using their respective capture backends.",
                        "Use `deco doctor --workflow hyperv` or `deco doctor --workflow sandbox` when needed.",
                        null),
                new Stage(
                    "store-portal",
                    "Prepare the first Store submission",
                    "owner-action",
                    "Create the app and complete its first publication through Partner Center. deco cannot reserve the name or answer policy, pricing, listing, or availability questions for you.",
                    "Review Microsoft's current submission requirements and make each Store decision as the app owner.",
                    "https://learn.microsoft.com/en-us/windows/apps/publish/get-started"),
                new Stage(
                    "portal-session",
                    "Optional local portal session",
                    "not-checked",
                    "A browser profile is used only by explicit browser-based Store workflows.",
                    "Run `deco doctor --workflow store-portal` for a read-only profile check; use `deco store portal-auth` only when you choose that workflow.",
                    null),
                new Stage(
                    "tester-distribution",
                    "Choose a tester distribution path",
                    "owner-action",
                    "For an unpublished app, consider a private audience. Package flights are for an app that has already been published. This report does not inspect or change the app's publication state.",
                    "Confirm the current Partner Center state and authorized audience with the app owner before changing visibility or submitting.",
                    "https://learn.microsoft.com/en-us/windows/apps/publish/beta-testing-and-targeted-distribution"),
                new Stage(
                    "certification",
                    "Wait for Microsoft certification",
                    "external",
                    "Certification and publication are Microsoft processes; local checks and successful uploads do not mean the app is certified or public.",
                    "Track the submission in Partner Center and respond to any certification actions there.",
                    "https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-certification-process"),
            ],
            checks.ToArray());
    }
}
