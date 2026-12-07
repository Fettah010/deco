using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class StoreShotsProvenanceTests
{
    [Theory]
    [InlineData("docs/V1.0.2-RELEASE-HANDOFF.md", false)]
    [InlineData("docs/sub/notes.md", false)]
    [InlineData("docs", false)]
    [InlineData("README.md", false)]
    [InlineData("CHANGELOG.md", false)]
    [InlineData(".\\docs\\handoff.md", false)]
    [InlineData("Store/ListingSource/en-US/listing.json", true)]
    [InlineData("Store/Listing/description.txt", true)]
    [InlineData("Tests/UI/StoreShotsTests.cs", true)]
    [InlineData("Pages/MainPage.xaml.cs", true)]
    [InlineData("Formixa.csproj", true)]
    [InlineData("Assets/Square150x150Logo.png", true)]
    [InlineData(".devcli.json", true)]
    public void IsProvenanceRelevantPath_ExcludesNonBuildDocsOnly(string path, bool expected)
    {
        Assert.Equal(expected, StoreShots.IsProvenanceRelevantPath(path));
    }

    [Theory]
    [InlineData("?? docs/V1.0.2-RELEASE-HANDOFF.md", "docs/V1.0.2-RELEASE-HANDOFF.md")]
    [InlineData(" M src/App.xaml.cs", "src/App.xaml.cs")]
    [InlineData("R  old/path.md -> docs/new-path.md", "docs/new-path.md")]
    [InlineData("?? \"docs/My Notes.md\"", "docs/My Notes.md")]
    [InlineData("", "")]
    public void ExtractPorcelainPath_ParsesGitStatusLines(string line, string expected)
    {
        Assert.Equal(expected, StoreShots.ExtractPorcelainPath(line));
    }
}
