using System.Text.Json;
using DevCli.Core;

namespace DevCli.Commands;

public static class StoreReviewWorkflow
{
    public static (string Gallery, string Summary, string? Baseline) Build(
        ProjectContext context, string version, string candidateDir, JsonElement manifest)
    {
        var locales = manifest.GetProperty("locales").EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty).ToList();

        var listingText = new List<(string Locale, string Description, string Short, List<string> Features, string Notes, List<string> Missing)>();
        foreach (string locale in locales)
        {
            var missing = new List<string>();
            string description = string.Empty, shortDescription = string.Empty, notes = string.Empty;
            var features = new List<string>();
            string listingPath = Path.Combine(context.ListingSourceDir, locale, "listing.json");
            if (File.Exists(listingPath))
            {
                using var listingDoc = StoreJson.Load(listingPath, "Listing");
                description = StoreJson.ReadString(listingDoc.RootElement, "description") ?? string.Empty;
                shortDescription = StoreJson.ReadString(listingDoc.RootElement, "shortDescription") ?? string.Empty;
                if (listingDoc.RootElement.TryGetProperty("productFeatures", out var productFeatures))
                {
                    features.AddRange(productFeatures.EnumerateArray()
                        .Select(feature => StoreJson.ReadString(feature, "text") ?? string.Empty));
                }
            }
            else
            {
                missing.Add("listing.json");
            }

            string notesPath = Path.Combine(context.ListingSourceDir, "release-notes", version, locale + ".json");
            if (File.Exists(notesPath))
            {
                using var notesDoc = StoreJson.Load(notesPath, "Release notes");
                notes = StoreJson.ReadString(notesDoc.RootElement, "whatsNew") ?? string.Empty;
            }
            else
            {
                missing.Add("release-notes");
            }

            listingText.Add((locale, description, shortDescription, features, notes, missing));
        }

        StoreReview.Baseline? baseline = null;
        if (Directory.Exists(context.StoreDir))
        {
            foreach (string directory in Directory.GetDirectories(context.StoreDir)
                .Where(directory => Path.GetFileName(directory) != version)
                .OrderByDescending(Directory.GetLastWriteTimeUtc))
            {
                string manifestPath = Path.Combine(directory, "screenshot-manifest.json");
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        using var baselineDoc = StoreJson.Load(manifestPath, "Baseline manifest");
                        baseline = new StoreReview.Baseline(Path.GetFileName(directory), baselineDoc.RootElement.Clone());
                        break;
                    }
                    catch
                    {
                        // Skip unreadable baselines.
                    }
                }
            }
        }

        JsonElement? pipeline = null;
        string? pipelineName = null;
        if (Directory.Exists(context.MsixDir))
        {
            foreach (string path in Directory.GetFiles(context.MsixDir, "release-manifest-*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    using var pipelineDoc = StoreJson.Load(path, "Pipeline manifest");
                    string pipelineVersion = StoreJson.ReadString(pipelineDoc.RootElement, "version") ?? string.Empty;
                    if (pipelineVersion == version)
                    {
                        pipeline = pipelineDoc.RootElement.Clone();
                        pipelineName = Path.GetFileName(path);
                        break;
                    }
                }
                catch
                {
                    // Skip unreadable manifests.
                }
            }
        }

        StoreShots.WriteReviewAssets(candidateDir, manifest, locales);
        StoreReview.Build(context.AppId, version, candidateDir, context.RepoRoot,
            listingText, baseline, pipeline, pipelineName);

        return (Path.Combine(candidateDir, "review", "index.html"),
            Path.Combine(candidateDir, "review", "index.json"),
            baseline?.Version);
    }
}
