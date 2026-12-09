using System.Text.RegularExpressions;

namespace DevCli.Tui.Diagnostics;

/// <summary>
/// Removes secret-looking values before anything is written to history or logs.
/// Secrets must never be persisted, so redaction happens on the way in, not only
/// on the way out.
/// </summary>
public static partial class TuiRedaction
{
    [GeneratedRegex(
        @"(?i)(--(?:cert-password|password|passwd|token|secret|api-key|client-secret|pat)(?:=|\s+))(""[^""]*""|\S+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretOption();

    [GeneratedRegex(
        @"(?i)\b([A-Z0-9_]*(?:TOKEN|SECRET|PASSWORD|PASSWD|API_KEY|APIKEY|PAT)[A-Z0-9_]*)\s*=\s*(""[^""]*""|\S+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretEnvironment();

    [GeneratedRegex(
        @"(?i)\b(ghp_[A-Za-z0-9]{10,}|github_pat_[A-Za-z0-9_]{10,}|sk-[A-Za-z0-9]{10,})",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretToken();

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string redacted = SecretOption().Replace(text, "$1***");
        redacted = SecretEnvironment().Replace(redacted, "$1=***");
        return SecretToken().Replace(redacted, "***");
    }
}
