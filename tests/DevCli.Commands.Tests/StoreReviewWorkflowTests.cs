using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;

namespace DevCli.Commands.Tests;

public sealed class StoreReviewWorkflowTests : IDisposable
{
    private readonly string _root;

    public StoreReviewWorkflowTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "deco-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
        }
    }

    [Fact]
    public void Build_WritesReviewAssetsFromLocalSources()
    {
        string candidate = Path.Combine(_root, "Releases", "Store", "1.2.3");
        string listingSource = Path.Combine(_root, "Store", "ListingSource");
        string msix = Path.Combine(_root, "Releases", "Msix");
        string store = Path.Combine(_root, "Store");
        string localeDir = Path.Combine(listingSource, "en-US");
        string notesDir = Path.Combine(listingSource, "release-notes", "1.2.3");
        string baselineDir = Path.Combine(store, "0.9.0");
        string unreadableBaselineDir = Path.Combine(store, "0.9.1");
        Directory.CreateDirectory(candidate);
        Directory.CreateDirectory(localeDir);
        Directory.CreateDirectory(notesDir);
        Directory.CreateDirectory(msix);
        Directory.CreateDirectory(baselineDir);
        Directory.CreateDirectory(unreadableBaselineDir);

        File.WriteAllText(Path.Combine(localeDir, "listing.json"),
            """{"description":"Localized product description","shortDescription":"Short summary","productFeatures":[{"text":"Feature one"}]}""");
        File.WriteAllText(Path.Combine(notesDir, "en-US.json"),
            """{"whatsNew":"Release notes for this version"}""");
        File.WriteAllText(Path.Combine(baselineDir, "screenshot-manifest.json"), """{"images":[]}""");
        File.WriteAllText(Path.Combine(unreadableBaselineDir, "screenshot-manifest.json"), "{");
        Directory.SetLastWriteTimeUtc(baselineDir, DateTime.UtcNow.AddDays(-2));
        Directory.SetLastWriteTimeUtc(unreadableBaselineDir, DateTime.UtcNow.AddDays(-1));
        File.WriteAllText(Path.Combine(msix, "release-manifest-1.2.3.json"),
            """{"version":"1.2.3","submission":"sample-submission","checks":{}}""");
        const string manifestJson =
            """{"locales":["en-US"],"images":[],"manifestSha256":"manifest-sha","gitDirty":false,"gitCommit":"commit","createdUtc":"2026-12-05T00:00:00Z"}""";
        File.WriteAllText(Path.Combine(candidate, "screenshot-manifest.json"), manifestJson);
        using var manifest = JsonDocument.Parse(manifestJson);
        var context = new ProjectContext(
            _root, "Example App", null, "1.2.3", "1.2.3", null, true,
            ["en-US"], msix, store, listingSource, null, null);

        var result = StoreReviewWorkflow.Build(context, "1.2.3", candidate, manifest.RootElement);

        Assert.Equal(Path.Combine(candidate, "review", "index.html"), result.Gallery);
        Assert.Equal(Path.Combine(candidate, "review", "index.json"), result.Summary);
        Assert.Equal("0.9.0", result.Baseline);
        string gallery = File.ReadAllText(result.Gallery);
        Assert.Contains("Localized product description", gallery);
        Assert.Contains("Release notes for this version", gallery);
        Assert.Contains("release-manifest-1.2.3.json", gallery);
        Assert.Contains("sample-submission", gallery);
        Assert.True(File.Exists(Path.Combine(candidate, "review", "en-US-contact-sheet.png")));
    }
}
