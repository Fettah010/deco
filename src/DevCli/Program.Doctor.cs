// Command handlers: doctor. Shared helpers, types, Main, and the command tree stay in Program.cs.
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;

static partial class Program
{
    private static async Task<int> RunDoctorAsync(
        string? project,
        string verbosity,
        string format,
        bool noAnsi,
        string vm,
        string user,
        string workflow,
        bool full,
        CancellationToken cancellationToken)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        workflow = string.IsNullOrWhiteSpace(workflow)
            ? full ? "all" : "basic"
            : workflow.Trim().ToLowerInvariant();
        if (!DoctorChecks.IsWorkflow(workflow))
        {
            Console.Error.WriteLine($"Error: Unknown workflow '{workflow}'. Choose: {string.Join(", ", DoctorChecks.Workflows)}.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (full && workflow is not ("store-portal" or "all"))
        {
            Console.Error.WriteLine("Error: --full requires --workflow store-portal or --workflow all.");
            return ExitCodes.UsageOrAuthNeeded;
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

        IProcessRunner runner = new ProcessRunner();
        List<DoctorChecks.Check> checks = await DoctorChecks.RunAllAsync(
            ctx, runner, vm, user, full,
            loginProbe: full
                ? async ct => await DoctorChecks.PortalLoginAsync(async token =>
                {
                    PortalSession.SessionResult result = await PortalSession.EnsureLoggedInAsync(
                        PortalSession.DefaultProfileDir(ctx.AppId),
                        headed: false, timeoutSec: 60, log: null, ct: token).ConfigureAwait(false);
                    return (result.LoggedIn, result.Engine);
                }, ct).ConfigureAwait(false)
                : null,
            cancellationToken: cancellationToken,
            workflow: workflow).ConfigureAwait(false);

        int fails = checks.Count(c => c.Status == DoctorChecks.Fail);
        int warns = checks.Count(c => c.Status == DoctorChecks.Warn);
        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "doctor",
                workflow,
                checks = checks.Select(c => new
                {
                    id = c.Id,
                    status = c.Status,
                    detail = c.Detail,
                    fix = c.Fix,
                }).ToList(),
            });
        }
        else
        {
            foreach (DoctorChecks.Check c in checks)
            {
                Console.WriteLine($"{c.Status.ToUpperInvariant(),-4} {c.Id} — {c.Detail}");
                if (!string.IsNullOrWhiteSpace(c.Fix))
                {
                    Console.WriteLine($"      fix: {c.Fix}");
                }
            }

            Console.WriteLine(fails > 0
                ? $"DOCTOR: {fails} failing check(s), {warns} warning(s)."
                : warns > 0
                    ? $"DOCTOR: clean with {warns} warning(s)."
                    : "DOCTOR: all green.");
        }

        return fails == 0 ? ExitCodes.Success : ExitCodes.Error;
    }
}
