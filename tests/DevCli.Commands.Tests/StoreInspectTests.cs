using DevCli.Commands;
using DevCli.Core;

namespace DevCli.Commands.Tests;

public sealed class StoreInspectTests
{
    private const string SampleSubmissionJson = """
        {
          "id": "1152921505702629214",
          "status": "PendingCommit",
          "targetPublishMode": "Immediate",
          "applicationPackages": [
            {
              "fileName": "Formixa_1.0.2.0_multi.msixupload",
              "version": "1.0.2.0",
              "architecture": "x64",
              "fileStatus": "Uploaded"
            }
          ],
          "listings": {
            "en-us": {
              "baseListing": {
                "description": "Local PDF tool",
                "shortDescription": "PDF tool",
                "releaseNotes": "1.0.2 fixes\n- Faster OCR",
                "devStudio": "fettah",
                "features": ["Offline", "Fast"],
                "images": [
                  { "fileName": "01-home.png" },
                  { "fileName": "02-edit.png" }
                ]
              }
            }
          }
        }
        """;

    private const string SampleAppsJson = """
        {
          "id": "9P6W3CDKNPMH",
          "lastPublishedApplicationSubmission": {
            "id": "1152921505702000001"
          }
        }
        """;

    [Fact]
    public void ExtractFirstJsonObject_StripsCliBannerAndRejectsEmpty()
    {
        string raw = "Info: authenticating...\n" + SampleAppsJson + "\nDone.";
        string extracted = StoreInspect.ExtractFirstJsonObject(raw);
        Assert.StartsWith("{", extracted);
        Assert.EndsWith("}", extracted);

        Assert.Throws<DecoException>(() => StoreInspect.ExtractFirstJsonObject("no json here"));
        Assert.Throws<DecoException>(() => StoreInspect.ExtractFirstJsonObject(string.Empty));
    }

    [Fact]
    public void Parse_ExtractsSummaryAndMatchesLocalCleanly()
    {
        var localListings = new Dictionary<string, PortalContent.LocaleContent>(StringComparer.OrdinalIgnoreCase)
        {
            ["en-US"] = new("en-US", "Local PDF tool", "1.0.2 fixes\n- Faster OCR", "PDF tool", ["Offline", "Fast"]),
        };
        var localShots = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en-US"] = [@"C:\shots\en-US\01-home.png", @"C:\shots\en-US\02-edit.png"],
        };

        StoreInspect.DraftSummary summary = StoreInspect.Parse(
            SampleSubmissionJson, SampleAppsJson, localListings, localShots, expectedDevStudio: "fettah");

        Assert.Equal("1152921505702629214", summary.PendingSubmissionId);
        Assert.Equal("PendingCommit", summary.Status);
        Assert.Equal("Immediate", summary.TargetPublishMode);
        Assert.Equal("1152921505702000001", summary.LastPublishedId);
        Assert.Single(summary.Packages);
        Assert.Equal("Formixa_1.0.2.0_multi.msixupload", summary.Packages[0].FileName);
        Assert.True(summary.Locales.ContainsKey("en-us"));
        Assert.Equal("fettah", summary.Locales["en-us"].DevStudio);
        Assert.Equal(["01-home.png", "02-edit.png"], summary.Locales["en-us"].Images);
        Assert.Empty(summary.DiffAgainstLocal);
    }

    [Fact]
    public void Parse_FlagsDevStudioDescriptionImageAndMissingLocaleMismatches()
    {
        var localListings = new Dictionary<string, PortalContent.LocaleContent>(StringComparer.OrdinalIgnoreCase)
        {
            ["en-US"] = new("en-US", "Different description", "1.0.2 fixes\n- Faster OCR", "PDF tool", []),
            ["fr-FR"] = new("fr-FR", "Outil PDF", "Notes", "PDF", []),
        };
        var localShots = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en-US"] = [@"C:\shots\en-US\02-edit.png", @"C:\shots\en-US\01-home.png"],
        };

        StoreInspect.DraftSummary summary = StoreInspect.Parse(
            SampleSubmissionJson, SampleAppsJson, localListings, localShots, expectedDevStudio: "OtherStudio");

        Assert.Contains(summary.DiffAgainstLocal, d => d.Contains("description differs"));
        Assert.Contains(summary.DiffAgainstLocal, d => d.Contains("devStudio 'fettah' != 'OtherStudio'"));
        Assert.Contains(summary.DiffAgainstLocal, d => d.Contains("images differ"));
        Assert.Contains(summary.DiffAgainstLocal, d => d.Contains("fr-FR: missing from remote submission listings"));
    }
}
