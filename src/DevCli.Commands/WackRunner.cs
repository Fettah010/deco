using System.Xml;
using System.Xml.Linq;

namespace DevCli.Commands;

/// <summary>
/// Pure port of Scripts/invoke-wack.ps1 gating logic: appcert discovery
/// (PATH + App Certification Kit roots), wack.xml verdict parsing
/// (OVERALL_RESULT + per-TEST CDATA FAIL blocks), and the ps1→deco exit map
/// (ps1 0→0, 2 missing kit→2, 3 not elevated→2, 4 non-PASS→1).
/// Elevation relaunch + the appcert run stay in the handler.
/// </summary>
public static class WackRunner
{
    public sealed record Failure(string Test, bool? Optional, string[] Messages);

    public sealed record Verdict(
        string Overall,
        int TotalTests,
        int PassedTests,
        int FailedTests,
        int UnknownTests,
        int RequiredTests,
        int OptionalTests,
        int UnclassifiedTests,
        List<Failure> Failures);

    public enum FailurePolicy
    {
        Strict,
        RequiredOnly,
        ReportOnly,
    }

    public static string ResolvePackagePath(string package, string? projectRoot, string? currentDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(package))
        {
            throw new Core.DecoException(
                "A package path is required.",
                "wack-package-missing",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        try
        {
            if (Path.IsPathRooted(package))
            {
                return Path.GetFullPath(package);
            }

            string workingDirectory = Path.GetFullPath(currentDirectory ?? Directory.GetCurrentDirectory());
            string workingPath = Path.GetFullPath(Path.Combine(workingDirectory, package));
            if (File.Exists(workingPath) || string.IsNullOrWhiteSpace(projectRoot))
            {
                return workingPath;
            }

            string projectPath = Path.GetFullPath(Path.Combine(projectRoot, package));
            return projectPath;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new Core.DecoException(
                $"Cannot resolve WACK package path '{package}': {ex.Message}",
                "wack-package-path-invalid",
                Core.ExitCodes.UsageOrAuthNeeded);
        }
    }

    public static string? FindAppCert() =>
        Infrastructure.SdkTools.Find("appcert") ?? FindInCertKit();

    internal static string? FindInCertKit()
    {
        foreach (string pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 })
        {
            if (string.IsNullOrWhiteSpace(pf))
            {
                continue;
            }

            string candidate = Path.Combine(pf, "Windows Kits", "10", "App Certification Kit", "appcert.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static void ValidatePackage(string package)
    {
        if (string.IsNullOrWhiteSpace(package) || !File.Exists(package))
        {
            throw new Core.DecoException(
                $"Package not found at resolved path '{package}' (working directory: '{Directory.GetCurrentDirectory()}').",
                "wack-package-missing",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        string ext = Path.GetExtension(package);
        if (string.Equals(ext, ".msixupload", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new Core.DecoException(
                $"WACK needs a package or bundle (.msix/.msixbundle), not an upload archive: {package}.",
                "wack-bad-extension",
                Core.ExitCodes.UsageOrAuthNeeded);
        }
    }

    public static string DefaultReportPath(string package) =>
        Path.Combine(Path.GetTempPath(), "wack-" + Path.GetFileNameWithoutExtension(package) + ".xml");

    public static List<string> AppCertArgs(string package, string reportPath) =>
        ["test", "-appxpackagepath", package, "-reportoutputpath", reportPath];

    public static Verdict ParseReport(string reportText)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(reportText);
        }
        catch (XmlException ex)
        {
            throw new Core.DecoException(
                $"WACK report is not valid XML: {ex.Message}",
                "wack-report-invalid",
                Core.ExitCodes.Error);
        }

        XElement? root = document.Root;
        string overall = root?.Attributes()
            .FirstOrDefault(a => string.Equals(a.Name.LocalName, "OVERALL_RESULT", StringComparison.OrdinalIgnoreCase))
            ?.Value ?? "UNKNOWN";
        int passed = 0;
        int failed = 0;
        int unknown = 0;
        int required = 0;
        int optional = 0;
        int unclassified = 0;
        var failures = new List<Failure>();
        foreach (XElement test in document.Descendants()
                     .Where(e => string.Equals(e.Name.LocalName, "TEST", StringComparison.OrdinalIgnoreCase)))
        {
            string? optionalAttribute = test.Attributes()
                .FirstOrDefault(a => string.Equals(a.Name.LocalName, "OPTIONAL", StringComparison.OrdinalIgnoreCase))
                ?.Value;
            bool? isOptional = bool.TryParse(optionalAttribute, out bool parsedOptional)
                ? parsedOptional
                : null;
            if (isOptional == true)
            {
                optional++;
            }
            else if (isOptional == false)
            {
                required++;
            }
            else
            {
                unclassified++;
            }

            string? result = test.Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "RESULT", StringComparison.OrdinalIgnoreCase))
                ?.Value.Trim();
            if (string.Equals(result, "PASS", StringComparison.OrdinalIgnoreCase))
            {
                passed++;
                continue;
            }

            if (!string.Equals(result, "FAIL", StringComparison.OrdinalIgnoreCase))
            {
                unknown++;
                continue;
            }

            failed++;
            string name = test.Attributes()
                .FirstOrDefault(a => string.Equals(a.Name.LocalName, "NAME", StringComparison.OrdinalIgnoreCase))
                ?.Value ?? "?";
            var messages = test.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, "MESSAGE", StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Attributes()
                    .FirstOrDefault(a => string.Equals(a.Name.LocalName, "TEXT", StringComparison.OrdinalIgnoreCase))
                    ?.Value)
                .Where(value => value is not null)
                .Select(value => value!)
                .Select(m => m.Length > 170 ? m[..170] : m)
                .Take(5)
                .ToArray();
            failures.Add(new Failure(name, isOptional, messages));
        }

        return new Verdict(
            overall,
            passed + failed + unknown,
            passed,
            failed,
            unknown,
            required,
            optional,
            unclassified,
            failures);
    }

    public static FailurePolicy ParseFailurePolicy(string policy) =>
        policy.Trim().ToLowerInvariant() switch
        {
            "strict" => FailurePolicy.Strict,
            "required-only" => FailurePolicy.RequiredOnly,
            "report-only" => FailurePolicy.ReportOnly,
            _ => throw new Core.DecoException(
                $"Unknown WACK failure policy '{policy}'. Choose strict, required-only, or report-only.",
                "wack-policy-invalid",
                Core.ExitCodes.UsageOrAuthNeeded),
        };

    public static bool GatePassed(Verdict verdict, FailurePolicy policy) =>
        policy switch
        {
            FailurePolicy.Strict =>
                string.Equals(verdict.Overall, "PASS", StringComparison.OrdinalIgnoreCase)
                && verdict.FailedTests == 0
                && verdict.UnknownTests == 0,
            FailurePolicy.RequiredOnly =>
                string.Equals(verdict.Overall, "PASS", StringComparison.OrdinalIgnoreCase),
            FailurePolicy.ReportOnly => true,
            _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown WACK failure policy."),
        };
}
