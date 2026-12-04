// Command handlers: Wack. Shared helpers, types, Main, and the command tree stay in Program.cs.
using System.CommandLine;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;
using Spectre.Console;

static partial class Program
{
    private static int RelaunchElevatedWack(
        string package, string report, int timeout, string? project, string failurePolicy)
    {
        string self = Environment.ProcessPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(self))
        {
            Console.Error.WriteLine("Error: Cannot determine own executable for elevation.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        static string Q(string s) => "\"" + s.Replace("\"", "", StringComparison.Ordinal) + "\"";
        string wackArgs =
            $"wack --package {Q(package)} --report {Q(report)} --timeout-sec {timeout} --failure-policy {failurePolicy}";
        if (!string.IsNullOrWhiteSpace(project))
        {
            wackArgs += $" --project {Q(project)}";
        }

        string fileName = self;
        string arguments = wackArgs;
        if (self.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            fileName = "dotnet";
            arguments = $"{Q(self)} {wackArgs}";
        }

        Console.WriteLine("Re-launching elevated for the WACK run (UAC prompt)...");
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    Verb = "runas",
                    UseShellExecute = true,
                },
            };
            proc.Start();
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Elevation was declined or failed: {ex.Message}");
            return ExitCodes.UsageOrAuthNeeded;
        }
    }

    private static int RunWack(string? project, string verbosity, string format, bool noAnsi,
        string package, string report, bool elevate, bool parseOnly, int timeoutSec, bool dryRun, string failurePolicy)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        if (timeoutSec <= 0)
        {
            timeoutSec = 1500;
        }

        WackRunner.FailurePolicy policy;
        try
        {
            policy = WackRunner.ParseFailurePolicy(failurePolicy);
            ProjectContext context = ProjectDiscovery.Discover(project);
            package = WackRunner.ResolvePackagePath(package, context.RepoRoot);
            WackRunner.ValidatePackage(package);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        if (string.IsNullOrWhiteSpace(report))
        {
            report = WackRunner.DefaultReportPath(package);
        }
        else
        {
            try
            {
                report = Path.GetFullPath(report);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Console.Error.WriteLine($"Error: Cannot resolve WACK report path '{report}': {ex.Message}");
                return ExitCodes.UsageOrAuthNeeded;
            }
        }

        string workingDirectory = Directory.GetCurrentDirectory();
        Console.WriteLine($"Working directory: {workingDirectory}");
        Console.WriteLine($"Package: {package}");

        string? appcert = WackRunner.FindAppCert();
        if (appcert is null)
        {
            if (dryRun)
            {
                Console.WriteLine("[dry-run] inputs valid; WACK kit not found on this machine (exit 2 at runtime).");
                return ExitCodes.Success;
            }

            Console.Error.WriteLine("Error: WACK kit (appcert.exe) not found. Install the Windows App Certification Kit.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (dryRun)
        {
            if (format == "json")
            {
                EmitJson(new
                {
                    tool = CliConstants.ToolName,
                    version = CliConstants.Version,
                    command = "wack",
                    dryRun = true,
                    package,
                    report,
                    appcert,
                    failurePolicy = failurePolicy.Trim().ToLowerInvariant(),
                    workingDirectory,
                });
                return ExitCodes.Success;
            }

            Console.WriteLine($"[dry-run] would run appcert on {package} -> {report} (kit: {appcert}, policy: {failurePolicy}).");
            return ExitCodes.Success;
        }

        if (!IsCurrentUserAdmin() && !parseOnly)
        {
            if (!elevate)
            {
                Console.Error.WriteLine("Error: WACK needs an elevated shell. Re-run with --elevate (one UAC click) or from an admin shell.");
                return ExitCodes.UsageOrAuthNeeded;
            }

            return RelaunchElevatedWack(package, report, timeoutSec, project, failurePolicy);
        }

        IProcessRunner runner = new ProcessRunner();
        if (parseOnly && File.Exists(report))
        {
            Console.WriteLine("Parse-only: skipping the appcert run, gating on the existing report.");
        }
        else
        {
            Console.WriteLine("Running WACK (can take 10-20 minutes)...");
            try
            {
                RunTool(runner, appcert, WackRunner.AppCertArgs(package, report),
                    null, TimeSpan.FromSeconds(timeoutSec), "appcert");
            }
            catch (DecoException ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return ex.ExitCode;
            }
        }

        if (!File.Exists(report))
        {
            Console.Error.WriteLine($"Error: WACK produced no report at {report}.");
            return ExitCodes.Error;
        }

        Console.WriteLine($"Report: {report}");
        WackRunner.Verdict verdict;
        try
        {
            verdict = WackRunner.ParseReport(File.ReadAllText(report, Encoding.UTF8));
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        Console.WriteLine($"OVERALL_RESULT: {verdict.Overall}");
        Console.WriteLine(
            $"Subtests: {verdict.TotalTests} total; {verdict.RequiredTests} required, {verdict.OptionalTests} optional, {verdict.UnclassifiedTests} unclassified; {verdict.PassedTests} passed, {verdict.FailedTests} failed, {verdict.UnknownTests} unknown.");
        foreach (WackRunner.Failure f in verdict.Failures)
        {
            string classification = f.Optional switch
            {
                true => "optional",
                false => "required",
                null => "unclassified",
            };
            Console.WriteLine($"FAIL ({classification}): {f.Test}");
            foreach (string m in f.Messages)
            {
                Console.WriteLine("  " + m);
            }
        }

        int requiredFailures = verdict.Failures.Count(f => f.Optional == false);
        int optionalFailures = verdict.Failures.Count(f => f.Optional == true);
        int unclassifiedFailures = verdict.Failures.Count(f => f.Optional is null);
        if (format == "json")
        {
            EmitJson(new
            {
                tool = CliConstants.ToolName,
                version = CliConstants.Version,
                command = "wack",
                dryRun = false,
                package,
                workingDirectory,
                overall = verdict.Overall,
                failurePolicy = failurePolicy.Trim().ToLowerInvariant(),
                gatePassed = WackRunner.GatePassed(verdict, policy),
                testCounts = new
                {
                    total = verdict.TotalTests,
                    passed = verdict.PassedTests,
                    failed = verdict.FailedTests,
                    unknown = verdict.UnknownTests,
                    required = verdict.RequiredTests,
                    optional = verdict.OptionalTests,
                    unclassified = verdict.UnclassifiedTests,
                    requiredFailures,
                    optionalFailures,
                    unclassifiedFailures,
                },
                failures = verdict.Failures.Select(f => new
                {
                    test = f.Test,
                    optional = f.Optional,
                    messages = f.Messages,
                }).ToArray(),
                report,
            });
        }

        if (WackRunner.GatePassed(verdict, policy))
        {
            string subtestNote = policy switch
            {
                WackRunner.FailurePolicy.RequiredOnly => "the overall result is the only gate",
                WackRunner.FailurePolicy.ReportOnly => "report-only policy does not block on subtests",
                _ => "no failed or unknown subtests block this policy",
            };
            Console.WriteLine(
                $"WACK completed: overall {verdict.Overall}; {requiredFailures} required, {optionalFailures} optional, and {unclassifiedFailures} unclassified subtest(s) failed; {subtestNote}.");
            return ExitCodes.Success;
        }

        Console.Error.WriteLine(
            $"WACK completed but failed policy '{failurePolicy}': overall {verdict.Overall}, {requiredFailures} required, {optionalFailures} optional, and {unclassifiedFailures} unclassified subtest(s) failed; {verdict.UnknownTests} unknown.");
        return ExitCodes.Error;
    }

}
