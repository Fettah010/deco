using System.Text.Json;
using DevCli.Core;

namespace DevCli.Commands;

/// <summary>
/// Pure parser and diff-checker for `deco store inspect`: turns raw
/// `msstore apps get` + `msstore submission get` JSON into a compact,
/// deterministic summary and compares it against local ListingSource and
/// approved screenshots.
/// </summary>
public static class StoreInspect
{
    public sealed record PackageInfo(
        string FileName,
        string Version,
        string Architecture,
        string FileStatus);

    public sealed record LocaleSummary(
        string Tag,
        int DescLen,
        int ShortLen,
        int FeaturesCount,
        string ReleaseNotesPrefix,
        string DevStudio,
        List<string> Images);

    public sealed record DraftSummary(
        string? PendingSubmissionId,
        string Status,
        string TargetPublishMode,
        string? LastPublishedId,
        List<PackageInfo> Packages,
        Dictionary<string, LocaleSummary> Locales,
        List<string> DiffAgainstLocal);

    public static string ExtractFirstJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new Core.DecoException("Empty msstore output; expected JSON.", "store-inspect-json");
        }

        int openAt = raw.IndexOf('{');
        int closeAt = raw.LastIndexOf('}');
        if (openAt < 0 || closeAt <= openAt)
        {
            throw new Core.DecoException("Could not locate JSON object in msstore output.", "store-inspect-json");
        }

        return raw.Substring(openAt, closeAt - openAt + 1);
    }

    public static DraftSummary Parse(
        string submissionJson,
        string? appsJson = null,
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings = null,
        IReadOnlyDictionary<string, List<string>>? localShots = null,
        string? expectedDevStudio = null)
    {
        using var subDoc = JsonDocument.Parse(submissionJson);
        JsonElement subRoot = subDoc.RootElement;

        string? pendingId = NullIfBlank(Str(subRoot, "id", "Id"));
        string status = Str(subRoot, "status", "Status");
        string publishMode = Str(subRoot, "targetPublishMode", "TargetPublishMode");
        string? lastPublishedId = null;

        if (!string.IsNullOrWhiteSpace(appsJson))
        {
            using var appsDoc = JsonDocument.Parse(appsJson);
            JsonElement appsRoot = appsDoc.RootElement;
            if (TryProp(appsRoot, out var lastPub, "lastPublishedApplicationSubmission", "LastPublishedApplicationSubmission")
                && lastPub.ValueKind == JsonValueKind.Object)
            {
                lastPublishedId = NullIfBlank(Str(lastPub, "id", "Id"));
            }
        }

        var packages = new List<PackageInfo>();
        if (TryProp(subRoot, out var pkgArr, "applicationPackages", "ApplicationPackages")
            && pkgArr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement pkg in pkgArr.EnumerateArray())
            {
                packages.Add(new PackageInfo(
                    Str(pkg, "fileName", "FileName"),
                    Str(pkg, "version", "Version"),
                    Str(pkg, "architecture", "Architecture"),
                    Str(pkg, "fileStatus", "FileStatus")));
            }
        }

        var locales = new Dictionary<string, LocaleSummary>(StringComparer.OrdinalIgnoreCase);
        var diffs = new List<string>();

        if (TryProp(subRoot, out var listings, "listings", "Listings")
            && listings.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in listings.EnumerateObject())
            {
                if (!TryProp(prop.Value, out var baseListing, "baseListing", "BaseListing")
                    || baseListing.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string desc = Str(baseListing, "description", "Description");
                string shrt = Str(baseListing, "shortDescription", "ShortDescription");
                string notes = Str(baseListing, "releaseNotes", "ReleaseNotes");
                string devStudio = Str(baseListing, "devStudio", "DevStudio");

                int featuresCount = 0;
                if (TryProp(baseListing, out var feats, "features", "Features")
                    && feats.ValueKind == JsonValueKind.Array)
                {
                    featuresCount = feats.GetArrayLength();
                }

                var images = new List<string>();
                if (TryProp(baseListing, out var imgs, "images", "Images")
                    && imgs.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement img in imgs.EnumerateArray())
                    {
                        string file = Path.GetFileName(Str(img, "fileName", "FileName"));
                        if (!string.IsNullOrWhiteSpace(file))
                        {
                            images.Add(file);
                        }
                    }
                }

                locales[prop.Name] = BuildLocaleSummary(
                    prop.Name,
                    desc,
                    shrt,
                    notes,
                    featuresCount,
                    devStudio,
                    images,
                    localListings,
                    localShots,
                    expectedDevStudio,
                    diffs);
            }
        }

        AddMissingLocaleDiffs(locales, localListings, diffs);

        return new DraftSummary(
            pendingId,
            status,
            publishMode,
            lastPublishedId,
            packages,
            locales,
            diffs);
    }

    /// <summary>
    /// Builds the same <see cref="DraftSummary"/> from headless Partner Center portal
    /// API reads (submission overview, listings, screenshots, package status).
    /// </summary>
    public static DraftSummary FromPartnerApi(
        PartnerSubmissionOverview overview,
        IReadOnlyDictionary<string, PartnerLocaleListingPatch> listings,
        IReadOnlyDictionary<string, IReadOnlyList<PartnerRemoteAsset>> screenshotsByLocale,
        IReadOnlyList<PartnerPackageStatus> packages,
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings = null,
        IReadOnlyDictionary<string, List<string>>? localShots = null,
        string? expectedDevStudio = null)
    {
        ArgumentNullException.ThrowIfNull(overview);
        ArgumentNullException.ThrowIfNull(listings);
        ArgumentNullException.ThrowIfNull(screenshotsByLocale);
        ArgumentNullException.ThrowIfNull(packages);

        var locales = new Dictionary<string, LocaleSummary>(StringComparer.OrdinalIgnoreCase);
        var diffs = new List<string>();

        foreach (KeyValuePair<string, PartnerLocaleListingPatch> kv in listings
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            PartnerLocaleListingPatch patch = kv.Value;
            var images = screenshotsByLocale.TryGetValue(kv.Key, out IReadOnlyList<PartnerRemoteAsset>? shots)
                ? shots
                    .OrderBy(a => a.OrderIndex)
                    .Select(a => Path.GetFileName(a.FileName))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .ToList()
                : [];
            locales[kv.Key] = BuildLocaleSummary(
                kv.Key,
                patch.Description,
                patch.ShortDescription,
                patch.ReleaseNotes,
                patch.Features.Count,
                patch.DevStudio,
                images,
                localListings,
                localShots,
                expectedDevStudio,
                diffs);
        }

        AddMissingLocaleDiffs(locales, localListings, diffs);

        var packageInfos = packages
            .Select(p => new PackageInfo(p.FileName, string.Empty, string.Empty, p.State))
            .ToList();

        return new DraftSummary(
            NullIfBlank(overview.SubmissionId),
            overview.State,
            overview.PublishMode?.ToString() ?? string.Empty,
            null,
            packageInfos,
            locales,
            diffs);
    }

    private static LocaleSummary BuildLocaleSummary(
        string tag,
        string description,
        string shortDescription,
        string releaseNotes,
        int featuresCount,
        string devStudio,
        List<string> images,
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings,
        IReadOnlyDictionary<string, List<string>>? localShots,
        string? expectedDevStudio,
        List<string> diffs)
    {
        string notesFirstLine = releaseNotes.Replace("\r", string.Empty).Split('\n')[0].Trim();
        string notesPrefix = notesFirstLine.Length > 80
            ? notesFirstLine[..80] + "..."
            : notesFirstLine;

        var summary = new LocaleSummary(
            tag,
            description.Length,
            shortDescription.Length,
            featuresCount,
            notesPrefix,
            devStudio,
            images);

        if (localListings is not null && localListings.TryGetValue(tag, out PortalContent.LocaleContent? local))
        {
            if (!string.Equals(description.Trim(), local.Description.Trim(), StringComparison.Ordinal))
            {
                diffs.Add($"{tag}: description differs (remote {description.Length} chars vs local {local.Description.Length} chars)");
            }

            if (!string.Equals(releaseNotes.Trim(), local.Notes.Trim(), StringComparison.Ordinal))
            {
                diffs.Add($"{tag}: releaseNotes differs");
            }

            if (!string.IsNullOrWhiteSpace(expectedDevStudio)
                && !string.Equals(devStudio.Trim(), expectedDevStudio.Trim(), StringComparison.Ordinal))
            {
                diffs.Add($"{tag}: devStudio '{devStudio}' != '{expectedDevStudio.Trim()}'");
            }
        }

        if (localShots is not null && localShots.TryGetValue(tag, out List<string>? expectedShots) && expectedShots.Count > 0)
        {
            var expectedNames = expectedShots.Select(Path.GetFileName).ToList();
            if (!images.SequenceEqual(expectedNames, StringComparer.OrdinalIgnoreCase))
            {
                diffs.Add($"{tag}: images differ (remote {images.Count} vs local {expectedNames.Count})");
            }
        }

        return summary;
    }

    private static void AddMissingLocaleDiffs(
        Dictionary<string, LocaleSummary> locales,
        IReadOnlyDictionary<string, PortalContent.LocaleContent>? localListings,
        List<string> diffs)
    {
        if (localListings is null)
        {
            return;
        }

        foreach (string tag in localListings.Keys)
        {
            if (!locales.ContainsKey(tag))
            {
                diffs.Add($"{tag}: missing from remote submission listings");
            }
        }
    }

    private static bool TryProp(JsonElement obj, out JsonElement value, params string[] names)
    {
        foreach (string name in names)
        {
            if (obj.TryGetProperty(name, out value))
            {
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string Str(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static string? NullIfBlank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
