namespace DevCli.Commands;

/// <summary>
/// Maps portal and Store failure codes to concrete, actionable next steps
/// so agents and humans get a clear solution instead of a dead-end error.
/// </summary>
public static class PortalRemediation
{
    public static string? For(string? reason, string? detail = null)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        return reason.Trim().ToLowerInvariant() switch
        {
            "portal-login-needed" =>
                "Sign-in required: run `deco store portal-auth` (or re-run without `--no-login-assist` in an interactive terminal); the login window will save your session and close automatically.",
            "portal-not-interactive" =>
                "Non-interactive terminal: pass `--auto-confirm` (pair with `--stop-before-submit` to review before submitting).",
            "portal-engine" =>
                "Use `--engine auto` (default), `--engine cloak`, or `--engine edge`.",
            "portal-driver-missing" =>
                "Browser driver missing: run `deco store portal-setup` (or `deco doctor --workflow store`) to install/repair CloakBrowser and Playwright Edge drivers.",
            "portal-options" =>
                "Verify the submission is in `PendingCommit` state with `deco store inspect`, or pass `--submission-id <id>` explicitly.",
            "portal-packages" =>
                "No staged package found in the draft: drop `--skip-packages` or build/upload a `.msixupload` first.",
            "portal-pricing" =>
                "Check base price & currency in Partner Center with `deco store portal-price` (diagnose mode) or `deco store price --currency <CODE> --price <AMOUNT>`.",
            "portal-listings" =>
                "Verify the active submission ID with `deco store inspect` and retry with `--engine edge` if Partner Center's Angular editor failed to load.",
            "portal-shots" =>
                "Ensure screenshot folders are named by language (e.g. `en-US`, `fr-FR`) and images are numbered (`01-home.png`, `02-edit.png`).",
            "portal-shots-order" =>
                "Prefix every screenshot filename with its display order (e.g. `01-home.png`, `02-editor.png`) inside language-named folders (`en-US/`, `es-ES/`, `fr-FR/`).",
            "portal-control-missing" =>
                "Partner Center UI may have shifted or timed out: retry with `--engine edge --headed` and inspect the saved screenshot/DOM artifact in %TEMP%\\deco-portal-fail.",
            "store-inspect-failed" or "portal-api-baseline" =>
                "Check `msstore` authentication with `deco msstore configure --verify` and ensure `--store-id` (or `.devcli.json` `storeAppId`) is set.",
            "msstore-missing" =>
                "Install the Microsoft Store Developer CLI: `winget install \"Microsoft Store Developer CLI\"`.",
            _ => string.IsNullOrWhiteSpace(detail) ? null : $"Check diagnostics and retry ({detail}).",
        };
    }
}
