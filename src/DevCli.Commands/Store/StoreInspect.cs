using System.Text.Json;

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

                string notesFirstLine = notes.Replace("\r", string.Empty).Split('\n')[0].Trim();
                string notesPrefix = notesFirstLine.Length > 80
                    ? notesFirstLine[..80] + "..."
                    : notesFirstLine;

                locales[prop.Name] = new LocaleSummary(
                    prop.Name,
                    desc.Length,
                    shrt.Length,
                    featuresCount,
                    notesPrefix,
                    devStudio,
                    images);

                if (localListings is not null && localListings.TryGetValue(prop.Name, out var local))
                {
                    if (!string.Equals(desc.Trim(), local.Description.Trim(), StringComparison.Ordinal))
                    {
                        diffs.Add($"{prop.Name}: description differs (remote {desc.Length} chars vs local {local.Description.Length} chars)");
                    }

                    if (!string.Equals(notes.Trim(), local.Notes.Trim(), StringComparison.Ordinal))
                    {
                        diffs.Add($"{prop.Name}: releaseNotes differs");
                    }

                    if (!string.IsNullOrWhiteSpace(expectedDevStudio)
                        && !string.Equals(devStudio.Trim(), expectedDevStudio.Trim(), StringComparison.Ordinal))
                    {
                        diffs.Add($"{prop.Name}: devStudio '{devStudio}' != '{expectedDevStudio.Trim()}'");
                    }
                }

                if (localShots is not null && localShots.TryGetValue(prop.Name, out var expectedShots) && expectedShots.Count > 0)
                {
                    var expectedNames = expectedShots.Select(Path.GetFileName).ToList();
                    if (!images.SequenceEqual(expectedNames, StringComparer.OrdinalIgnoreCase))
                    {
                        diffs.Add($"{prop.Name}: images differ (remote {images.Count} vs local {expectedNames.Count})");
                    }
                }
            }
        }

        if (localListings is not null)
        {
            foreach (string tag in localListings.Keys)
            {
                if (!locales.ContainsKey(tag))
                {
                    diffs.Add($"{tag}: missing from remote submission listings");
                }
            }
        }

        return new DraftSummary(
            pendingId,
            status,
            publishMode,
            lastPublishedId,
            packages,
            locales,
            diffs);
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
