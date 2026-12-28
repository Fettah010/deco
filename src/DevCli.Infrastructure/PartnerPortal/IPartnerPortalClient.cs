using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Pure-HTTP Partner Center SPA internal API client contract (Phase 4 target,
/// populated from verified `reverse-api-engineer` HAR captures in Phase 2/3).
/// Kept isolated from <see cref="StoreApiClient"/> to respect AGENTS.md Rule 9.
/// </summary>
public interface IPartnerPortalClient
{
    Task<PartnerSubmissionOverview> GetSubmissionOverviewAsync(
        string storeId,
        string? submissionId = null,
        CancellationToken ct = default);

    Task<PartnerSubmissionOverview> CreateDraftSubmissionAsync(
        string storeId,
        CancellationToken ct = default);

    Task<PartnerPublishMode> GetPublishOptionsAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task SetPublishOptionsAsync(
        string storeId,
        string submissionId,
        PartnerPublishMode mode,
        CancellationToken ct = default);

    Task SubmitDraftAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task<PartnerValidationReport> ValidateSubmissionAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task<PartnerPriceTierCatalog> GetPriceTierCatalogAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task<PartnerPricingDraft> GetPricingAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task<PartnerPricingDraft> SetPricingDraftAsync(
        string storeId,
        string submissionId,
        PartnerPricingDraft draft,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, PartnerLocaleListingPatch>> GetListingsAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task UpdateLocaleListingAsync(
        string storeId,
        string submissionId,
        PartnerLocaleListingPatch patch,
        CancellationToken ct = default);

    Task<IReadOnlyList<PartnerRemoteAsset>> GetScreenshotsAsync(
        string storeId,
        string submissionId,
        string locale,
        CancellationToken ct = default);

    Task<PartnerRemoteAsset> UploadScreenshotAsync(
        string storeId,
        string submissionId,
        string locale,
        string filePath,
        int orderIndex,
        CancellationToken ct = default);

    Task ReorderScreenshotsAsync(
        string storeId,
        string submissionId,
        string locale,
        IReadOnlyList<string> orderedAssetIds,
        CancellationToken ct = default);

    Task DeleteScreenshotAsync(
        string storeId,
        string submissionId,
        string locale,
        string assetId,
        CancellationToken ct = default);

    Task<IReadOnlyList<PartnerPackageStatus>> GetPackageStatusAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default);

    Task DeleteStalePackageAsync(
        string storeId,
        string submissionId,
        string packageId,
        CancellationToken ct = default);

    Task UploadPackageAsync(
        string storeId,
        string submissionId,
        string msixUploadPath,
        CancellationToken ct = default);
}
