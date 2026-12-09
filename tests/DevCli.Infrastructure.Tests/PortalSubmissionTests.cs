using DevCli.Core;
using DevCli.Infrastructure;

namespace DevCli.Infrastructure.Tests;

public sealed class PortalSubmissionTests : IDisposable
{
    private readonly string _tmp;

    public PortalSubmissionTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-portal-sub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tmp, recursive: true);
        }
        catch
        {
        }
    }

    [Theory]
    [InlineData(null, PortalSession.BrowserEngine.Auto)]
    [InlineData("", PortalSession.BrowserEngine.Auto)]
    [InlineData("auto", PortalSession.BrowserEngine.Auto)]
    [InlineData("cloak", PortalSession.BrowserEngine.Cloak)]
    [InlineData("edge", PortalSession.BrowserEngine.Edge)]
    [InlineData("MSEDGE", PortalSession.BrowserEngine.Edge)]
    public void ParseEngine_AcceptsValidEngines(string? raw, PortalSession.BrowserEngine expected)
    {
        Assert.Equal(expected, PortalSession.ParseEngine(raw));
    }

    [Fact]
    public void ParseEngine_RejectsUnknownEngine()
    {
        var ex = Assert.Throws<DecoException>(() => PortalSession.ParseEngine("firefox"));
        Assert.Equal("portal-engine", ex.Reason);
        Assert.Equal(ExitCodes.UsageOrAuthNeeded, ex.ExitCode);
    }

    [Fact]
    public void Checkpoint_AutoConfirmPassesFinalReviewWithoutInteractiveConsole()
    {
        var ex = Record.Exception(() =>
            PortalDriver.Checkpoint("FINAL REVIEW", "details", autoConfirm: true, final: true));
        Assert.Null(ex);
    }

    [Fact]
    public void Progress_SubStepWritesWithoutIncrementingStepCounter()
    {
        string progressPath = Path.Combine(_tmp, "progress.jsonl");
        var progress = new PortalDriver.Progress(11, progressPath);
        progress.Step("store listings");
        progress.SubStep("listing:en-US", "saved");
        progress.Done();

        string[] lines = File.ReadAllLines(progressPath);
        Assert.Equal(3, lines.Length);
        Assert.Contains("\"step\":1", lines[0]);
        Assert.Contains("\"step\":1", lines[1]);
        Assert.Contains("\"label\":\"listing:en-US\"", lines[1]);
        Assert.Contains("\"state\":\"saved\"", lines[1]);
    }

    [Fact]
    public void ApiListingDetailsEntry_ParsesDevStudioAndImageFiles()
    {
        const string json = """
            {
              "listings": {
                "en-US": {
                  "baseListing": {
                    "description": "Desc",
                    "releaseNotes": "Notes",
                    "shortDescription": "Short",
                    "devStudio": "fettah",
                    "images": [
                      { "fileName": "01.png" },
                      { "fileName": "02.png" }
                    ]
                  }
                }
              }
            }
            """;

        var parsed = PortalSubmission.ApiListingDetailsEntry(json);
        Assert.True(parsed.ContainsKey("en-US"));
        var en = parsed["en-US"];
        Assert.Equal("Desc", en.Desc);
        Assert.Equal("Notes", en.Notes);
        Assert.Equal("Short", en.Short);
        Assert.Equal(2, en.Images);
        Assert.Equal("fettah", en.DevStudio);
        Assert.Equal(["01.png", "02.png"], en.ImageFiles);
    }

    [Fact]
    public void ShouldSkipMatchingLocale_MatchesOnlyWhenTextDevStudioAndShotsAlign()
    {
        var baseline = new PortalSubmission.ApiListingDetails(
            "Desc", "Notes", "Short", 2, "fettah", ["01.png", "02.png"]);
        var local = new PortalSubmission.LocaleText("en-US", "Desc", "Notes");
        var shots = new[] { @"C:\shots\01.png", @"C:\shots\02.png" };

        Assert.True(PortalSubmission.ShouldSkipMatchingLocale(baseline, local, "fettah", shots, checkShots: true));
        Assert.False(PortalSubmission.ShouldSkipMatchingLocale(baseline, local, "WrongStudio", shots, checkShots: true));
        Assert.False(PortalSubmission.ShouldSkipMatchingLocale(baseline, local, "fettah", [@"C:\shots\02.png", @"C:\shots\01.png"], checkShots: true));
        Assert.True(PortalSubmission.ShouldSkipMatchingLocale(baseline, local, "fettah", [@"C:\shots\02.png", @"C:\shots\01.png"], checkShots: false));
        Assert.False(PortalSubmission.ShouldSkipMatchingLocale(null, local, "fettah", shots, checkShots: true));
    }

    [Theory]
    [InlineData("Executable doesn't exist at C:\\ms-playwright\\chromium", true)]
    [InlineData("Please run playwright install", true)]
    [InlineData("Driver not found in bin", true)]
    [InlineData("Timeout waiting for selector", false)]
    [InlineData("", false)]
    public void IsMissingBrowserError_Classifies(string msg, bool expected)
    {
        Assert.Equal(expected, PortalDriver.IsMissingBrowserError(msg));
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/common/oauth2", "Sign in", true)]
    [InlineData("https://account.microsoft.com/auth", "Microsoft", true)]
    [InlineData("https://partner.microsoft.com/en-us/dashboard", "Sign in to your account", true)]
    [InlineData("https://partner.microsoft.com/en-us/dashboard/products/9P6W", "Partner Center", false)]
    public void IsLoginWall_Classifies(string url, string title, bool expected)
    {
        Assert.Equal(expected, PortalDriver.IsLoginWall(url, title));
    }

    [Fact]
    public void ExtractPendingSubmissionId_ParsesId()
    {
        Assert.Equal("1152921505702629214", PortalSubmission.ExtractPendingSubmissionId("{\"id\":\"1152921505702629214\"}"));
        Assert.Equal("999", PortalSubmission.ExtractPendingSubmissionId("{\"Id\":\"999\"}"));
        Assert.Null(PortalSubmission.ExtractPendingSubmissionId("{}"));
        Assert.Null(PortalSubmission.ExtractPendingSubmissionId(""));
    }
}
