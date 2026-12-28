using System.Globalization;
using System.Text.RegularExpressions;
using DevCli.Core;

namespace DevCli.Commands;

/// <summary>
/// Pure currency and decimal tier matcher against a Partner Center
/// <see cref="PartnerPriceTierCatalog"/>. Enforces `--allow-free` safety so
/// paid products are never accidentally priced at 0.
/// </summary>
public static partial class PartnerPriceCatalogMatcher
{
    [GeneratedRegex(@"[^\d.,]")]
    private static partial Regex NonNumericAmountChars();

    public static bool TryParseAmount(string? raw, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string norm = PortalPriceMatch.Normalize(raw);
        if (string.Equals(norm, "free", StringComparison.OrdinalIgnoreCase))
        {
            amount = 0m;
            return true;
        }

        string numeric = NonNumericAmountChars().Replace(norm, string.Empty);
        if (string.IsNullOrEmpty(numeric))
        {
            return false;
        }

        // Handle European decimal comma ("2,99") vs thousands comma ("1,299.00").
        int lastComma = numeric.LastIndexOf(',');
        int lastDot = numeric.LastIndexOf('.');
        string canonical;
        if (lastComma > lastDot)
        {
            // Comma acts as decimal separator.
            canonical = numeric.Replace(".", string.Empty, StringComparison.Ordinal)
                .Replace(',', '.');
        }
        else
        {
            // Dot acts as decimal separator (or no decimal separator).
            canonical = numeric.Replace(",", string.Empty, StringComparison.Ordinal);
        }

        return decimal.TryParse(canonical, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
            && amount >= 0m;
    }

    public static PartnerPriceTier MatchTier(
        PartnerPriceTierCatalog catalog,
        string currencyOrLabel,
        string rawPrice,
        bool allowFree)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!TryParseAmount(rawPrice, out decimal wantedAmount))
        {
            throw new DecoException(
                $"Invalid price '{rawPrice}'. Expected a decimal amount (e.g. 2.99) or 'Free'.",
                "portal-pricing",
                ExitCodes.UsageOrAuthNeeded);
        }

        if (wantedAmount == 0m && !allowFree)
        {
            throw new DecoException(
                "Refusing to set Free (0.00) price without `--allow-free` (safety guard against accidental free release).",
                "portal-free-blocked",
                ExitCodes.UsageOrAuthNeeded);
        }

        string wantCurr = PortalPriceMatch.Normalize(currencyOrLabel);
        if (string.IsNullOrWhiteSpace(wantCurr))
        {
            throw new DecoException(
                "Currency code or label is required (e.g. USD or EUR - France).",
                "portal-pricing",
                ExitCodes.UsageOrAuthNeeded);
        }

        var currencyMatches = catalog.Tiers.Where(t =>
            string.Equals(PortalPriceMatch.Normalize(t.CurrencyCode), wantCurr, StringComparison.OrdinalIgnoreCase)
            || string.Equals(PortalPriceMatch.Normalize(t.CurrencyLabel), wantCurr, StringComparison.OrdinalIgnoreCase)
            || PortalPriceMatch.Normalize(t.CurrencyLabel).Contains(wantCurr, StringComparison.OrdinalIgnoreCase))
            .ToList();

        PartnerPriceTier? exact = currencyMatches.FirstOrDefault(t => t.Amount == wantedAmount);
        if (exact is not null)
        {
            return exact;
        }

        throw new DecoException(
            $"No Partner Center price tier matches currency '{currencyOrLabel}' and amount '{wantedAmount.ToString("0.##", CultureInfo.InvariantCulture)}'.",
            "partner-tier-not-found");
    }
}

/// <summary>
/// Pure deterministic screenshot reconciliation: diffs numbered local images
/// against remote draft assets by filename and optional SHA-256 hash so HTTP
/// uploads touch only added, changed, removed, or reordered files.
/// </summary>
public static class PartnerShotPlanner
{
    public static PartnerShotPlan BuildPlan(
        IReadOnlyList<string> localOrderedPaths,
        IReadOnlyList<PartnerRemoteAsset> remoteAssets,
        IReadOnlyDictionary<string, string>? localSha256ByPath = null)
    {
        ArgumentNullException.ThrowIfNull(localOrderedPaths);
        ArgumentNullException.ThrowIfNull(remoteAssets);

        var remoteByName = new Dictionary<string, PartnerRemoteAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (PartnerRemoteAsset asset in remoteAssets)
        {
            remoteByName.TryAdd(asset.FileName, asset);
        }

        var desiredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<PartnerShotPlanItem>();
        bool requiresReorder = false;

        for (int i = 0; i < localOrderedPaths.Count; i++)
        {
            string localPath = localOrderedPaths[i];
            string fileName = Path.GetFileName(localPath);
            desiredNames.Add(fileName);

            if (remoteByName.TryGetValue(fileName, out PartnerRemoteAsset? remote))
            {
                bool hashesAvailable = localSha256ByPath is not null
                    && localSha256ByPath.TryGetValue(localPath, out string? localHash)
                    && !string.IsNullOrWhiteSpace(localHash)
                    && !string.IsNullOrWhiteSpace(remote.ContentHash);

                bool contentChanged = hashesAvailable
                    && !string.Equals(
                        localSha256ByPath![localPath],
                        remote.ContentHash,
                        StringComparison.OrdinalIgnoreCase);

                if (contentChanged)
                {
                    items.Add(new PartnerShotPlanItem(PartnerShotDiffAction.Delete, fileName, null, remote.AssetId, i));
                    items.Add(new PartnerShotPlanItem(PartnerShotDiffAction.Upload, fileName, localPath, null, i));
                    requiresReorder = true;
                }
                else
                {
                    if (remote.OrderIndex != i)
                    {
                        requiresReorder = true;
                    }

                    items.Add(new PartnerShotPlanItem(PartnerShotDiffAction.Keep, fileName, localPath, remote.AssetId, i));
                }
            }
            else
            {
                items.Add(new PartnerShotPlanItem(PartnerShotDiffAction.Upload, fileName, localPath, null, i));
                if (i < remoteAssets.Count)
                {
                    requiresReorder = true;
                }
            }
        }

        foreach (PartnerRemoteAsset remote in remoteAssets)
        {
            if (!desiredNames.Contains(remote.FileName))
            {
                items.Add(new PartnerShotPlanItem(PartnerShotDiffAction.Delete, remote.FileName, null, remote.AssetId, -1));
                requiresReorder = true;
            }
        }

        return new PartnerShotPlan(items, requiresReorder);
    }
}

/// <summary>Single field mismatch detected when diffing local vs remote Store listings.</summary>
public sealed record PartnerListingFieldChange(string FieldName, string RemoteSummary, string LocalSummary);

/// <summary>
/// Pure per-locale listing diff & match verifier ensuring `Description`,
/// `ShortDescription`, `ReleaseNotes`, `Features[]`, and `DevStudio` are
/// compared accurately before skipping or patching locales over HTTP.
/// </summary>
public static class PartnerListingPlanner
{
    public static bool LocalesMatch(
        PartnerLocaleListingPatch remote,
        PortalContent.LocaleContent local,
        string expectedDevStudio)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(local);

        var desired = new PartnerLocaleListingPatch(
            local.Tag,
            local.Description,
            local.Short,
            local.Notes,
            local.Features,
            expectedDevStudio);

        return ComputeFieldChanges(remote, desired).Count == 0;
    }

    public static IReadOnlyList<PartnerListingFieldChange> ComputeFieldChanges(
        PartnerLocaleListingPatch? remote,
        PartnerLocaleListingPatch desired)
    {
        ArgumentNullException.ThrowIfNull(desired);
        if (remote is null)
        {
            return
            [
                new PartnerListingFieldChange("locale", "(missing)", desired.Locale),
            ];
        }

        var changes = new List<PartnerListingFieldChange>();
        CompareText(changes, "description", remote.Description, desired.Description);
        CompareText(changes, "shortDescription", remote.ShortDescription, desired.ShortDescription);
        CompareText(changes, "releaseNotes", remote.ReleaseNotes, desired.ReleaseNotes);
        CompareText(changes, "devStudio", remote.DevStudio, desired.DevStudio);

        string[] remoteFeatures = [.. remote.Features.Select(NormalizeText).Where(s => s.Length > 0)];
        string[] desiredFeatures = [.. desired.Features.Select(NormalizeText).Where(s => s.Length > 0)];
        if (!remoteFeatures.SequenceEqual(desiredFeatures, StringComparer.Ordinal))
        {
            changes.Add(new PartnerListingFieldChange(
                "features",
                $"{remoteFeatures.Length} item(s)",
                $"{desiredFeatures.Length} item(s)"));
        }

        if (!string.IsNullOrWhiteSpace(desired.ProductName)
            && !string.Equals(NormalizeText(remote.ProductName), NormalizeText(desired.ProductName), StringComparison.Ordinal))
        {
            changes.Add(new PartnerListingFieldChange(
                "productName",
                remote.ProductName ?? string.Empty,
                desired.ProductName));
        }

        return changes;
    }

    private static void CompareText(
        List<PartnerListingFieldChange> changes,
        string fieldName,
        string? remoteValue,
        string? desiredValue)
    {
        string r = NormalizeText(remoteValue);
        string d = NormalizeText(desiredValue);
        if (!string.Equals(r, d, StringComparison.Ordinal))
        {
            changes.Add(new PartnerListingFieldChange(
                fieldName,
                $"{r.Length} chars",
                $"{d.Length} chars"));
        }
    }

    private static string NormalizeText(string? value) =>
        (value ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
}
