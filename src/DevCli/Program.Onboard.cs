using DevCli.Commands;
using DevCli.Core;

static partial class Program
{
    private static int RunOnboard(
        string? project,
        string verbosity,
        string format,
        bool noAnsi)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        ProjectContext context;
        try
        {
            context = ProjectDiscovery.Discover(project);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        DoctorChecks.Check[] checks = [DoctorChecks.Manifest(context)];
        OnboardGuide.Report report = OnboardGuide.Create(context, checks);

        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "onboard",
                readOnly = true,
                portalLoginAttempted = false,
                systemProbesRun = false,
                report,
            });
        }
        else
        {
            Console.WriteLine($"Onboarding: {report.AppId} ({report.RepoRoot})");
            Console.WriteLine("Read-only project-configuration check only; no system probes, browser, sign-in, or Partner Center request was made.");
            foreach (OnboardGuide.Stage stage in report.Stages)
            {
                Console.WriteLine($"{stage.Status.ToUpperInvariant(),-18} {stage.Title}: {stage.Detail}");
                Console.WriteLine($"  next: {stage.NextAction}");
                if (!string.IsNullOrWhiteSpace(stage.Url))
                {
                    Console.WriteLine($"  guide: {stage.Url}");
                }
            }

            Console.WriteLine("Local prerequisite checks:");
            foreach (DoctorChecks.Check check in report.Checks)
            {
                Console.WriteLine($"  {check.Status.ToUpperInvariant(),-4} {check.Id} — {check.Detail}");
                if (!string.IsNullOrWhiteSpace(check.Fix))
                {
                    Console.WriteLine($"       next: {check.Fix}");
                }
            }
        }

        return ExitCodes.Success;
    }
}
