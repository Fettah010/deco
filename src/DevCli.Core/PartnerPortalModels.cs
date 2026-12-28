using System.Text.RegularExpressions;

namespace DevCli.Core;

/// <summary>
/// Identifies which backend owns a Store submission mutation so Portal SPA
/// drafts and Public DevCenter API payloads are never mixed (split-brain guard).
/// </summary>
public enum PartnerApiSurface
{
    PortalInternalDraft,
    PublicDevCenterApi,
}

/// <summary>Authentication mechanism backing silent Partner Center API calls.</summary>
public enum PartnerAuthMethod
{
    None,
    MsalSilent,
    SessionCookies,
    Hybrid,
}

/// <summary>Target publication trigger for a Store submission commit.</summary>
public enum PartnerPublishMode
{
    Immediate,
    Manual,
}

/// <summary>
/// Guards against the Partner Center split-brain hazard documented in AGENTS.md Rule 9:
/// portal-edited drafts cannot be PUT/committed through the public DevCenter API without
/// overwriting portal-only selections (pricing tiers, options).
/// </summary>
public static class PortalVsApiBoundary
{
    public static void EnsureNotSplitBrain(PartnerApiSurface draftSurface, PartnerApiSurface requestedOperation)
    {
        if (draftSurface == PartnerApiSurface.PortalInternalDraft
            && requestedOperation == PartnerApiSurface.PublicDevCenterApi)
        {
            throw new DecoException(
                "Refusing public DevCenter API write against a portal-managed draft (split-brain guard). "
                + "Continue via Partner Center internal draft API (`--engine api`) or submit via the portal.",
                "portal-api-split-brain");
        }
    }
}

/// <summary>
/// Non-secret metadata describing the currently cached headless Partner Center auth session.
/// Secrets and tokens are never stored on this model.
/// </summary>
public sealed record PartnerAuthState(
    bool IsAuthenticated,
    PartnerAuthMethod Method,
    string AccountLabel,
    string TenantId,
    DateTimeOffset? ExpiresAtUtc,
    string CachePath)
{
    private static readonly TimeSpan ExpirySafetySkew = TimeSpan.FromMinutes(2);

    public bool IsExpired(DateTimeOffset now) =>
        ExpiresAtUtc is DateTimeOffset exp && exp - ExpirySafetySkew <= now;

    public bool IsUsable(DateTimeOffset now) =>
        IsAuthenticated && !IsExpired(now);
}

/// <summary>Single pricing tier entry from the Partner Center currency/tier catalog.</summary>
public sealed record PartnerPriceTier(
    string TierId,
    string CurrencyCode,
    string CurrencyLabel,
    decimal Amount,
    string DisplayPrice);

/// <summary>Catalog of available pricing tiers returned by Partner Center.</summary>
public sealed record PartnerPriceTierCatalog(IReadOnlyList<PartnerPriceTier> Tiers);

/// <summary>Per-market pricing tier override entry.</summary>
public sealed record PartnerMarketOverride(string MarketCode, string TierId);

/// <summary>Snapshot of draft pricing configuration on a Partner Center submission.</summary>
public sealed record PartnerPricingDraft(
    string BaseTierId,
    string CurrencyCode,
    decimal? BaseAmount,
    bool IsAdvancedModel,
    IReadOnlyList<PartnerMarketOverride> MarketOverrides);

/// <summary>Listing payload patch for one locale, explicitly preserving DevStudio.</summary>
public sealed record PartnerLocaleListingPatch(
    string Locale,
    string Description,
    string ShortDescription,
    string ReleaseNotes,
    IReadOnlyList<string> Features,
    string DevStudio,
    string? ProductName = null);

/// <summary>Existing screenshot or media asset stored remotely on a draft listing.</summary>
public sealed record PartnerRemoteAsset(
    string AssetId,
    string FileName,
    long SizeBytes,
    string? ContentHash,
    int OrderIndex);

/// <summary>Planned action for reconciling a single screenshot asset.</summary>
public enum PartnerShotDiffAction
{
    Keep,
    Upload,
    Delete,
    Reorder,
}

/// <summary>Single screenshot reconciliation operation.</summary>
public sealed record PartnerShotPlanItem(
    PartnerShotDiffAction Action,
    string FileName,
    string? LocalPath,
    string? RemoteAssetId,
    int TargetOrder);

/// <summary>Deterministic screenshot diff and ordering plan.</summary>
public sealed record PartnerShotPlan(
    IReadOnlyList<PartnerShotPlanItem> Items,
    bool RequiresReorder);

/// <summary>High-level draft & certification status summary from Partner Center.</summary>
public sealed record PartnerSubmissionOverview(
    string StoreId,
    string SubmissionId,
    string State,
    string SubStage,
    PartnerPublishMode? PublishMode,
    bool IsDraftWritable);

/// <summary>Package row state reported by the Partner Center Packages endpoint.</summary>
public sealed record PartnerPackageStatus(
    string PackageId,
    string FileName,
    string State,
    IReadOnlyList<string> ValidationErrors);

/// <summary>Single validation message produced by the pre-submit validation scan.</summary>
public sealed record PartnerValidationItem(
    string Resource,
    string Severity,
    int ErrorCode,
    string Message);

/// <summary>Result of the Partner Center pre-submit validation scan (`/validate`).</summary>
public sealed record PartnerValidationReport(
    string SubmissionId,
    string Status,
    bool HasValidationErrors,
    bool HasModuleFailures,
    string? FailedReason,
    IReadOnlyList<PartnerValidationItem> Items)
{
    public bool IsComplete =>
        !string.Equals(Status, "Running", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(Status, "Pending", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(Status, "Queued", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<PartnerValidationItem> Errors =>
        Items.Where(i => string.Equals(i.Severity, "Error", StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.Severity, "Critical", StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.Severity, "Blocking", StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <summary>
/// Scrubs bearer tokens, cookies, JSON secrets, and Azure Blob SAS query parameters
/// so `--dry-run`, console logs, and error messages never expose credentials.
/// </summary>
public static partial class PartnerSecretRedactor
{
    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?im)^((?:set-)?cookie\s*:\s*).+$")]
    private static partial Regex CookieHeaderRegex();

    [GeneratedRegex(@"(?i)([?&](?:sig|sv|se|sp|sr|st|spr|si)=)[^&\s""']+")]
    private static partial Regex SasQueryParamRegex();

    [GeneratedRegex(@"(?i)(""(?:access_token|refresh_token|id_token|client_secret|csrfToken|cookie)""\s*:\s*"")[^""]*("")")]
    private static partial Regex JsonSecretRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string scrubbed = BearerRegex().Replace(input, "$1***REDACTED***");
        scrubbed = CookieHeaderRegex().Replace(scrubbed, "$1***REDACTED***");
        scrubbed = SasQueryParamRegex().Replace(scrubbed, "$1***REDACTED***");
        scrubbed = JsonSecretRegex().Replace(scrubbed, "$1***REDACTED***$2");
        return scrubbed;
    }
}
