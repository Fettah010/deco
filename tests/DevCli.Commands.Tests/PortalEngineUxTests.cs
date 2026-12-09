using DevCli.Commands;
using DevCli.Core;

namespace DevCli.Commands.Tests;

public sealed class PortalEngineUxTests : IDisposable
{
    private readonly string _tmp;

    public PortalEngineUxTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-portal-ux-" + Guid.NewGuid().ToString("N"));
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
    [InlineData("portal-login-needed", "portal-auth")]
    [InlineData("portal-not-interactive", "--auto-confirm")]
    [InlineData("portal-driver-missing", "portal-setup")]
    [InlineData("portal-shots-order", "01-")]
    [InlineData("portal-options", "store inspect")]
    [InlineData("msstore-missing", "winget install")]
    public void PortalRemediation_ProvidesActionableFix(string reason, string expectedSnippet)
    {
        string? fix = PortalRemediation.For(reason);
        Assert.NotNull(fix);
        Assert.Contains(expectedSnippet, fix, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DiscoverLanguageShots_SortsNumberedImagesNaturallyAcrossLanguages()
    {
        string en = Path.Combine(_tmp, "en-US");
        string fr = Path.Combine(_tmp, "fr-FR");
        string misc = Path.Combine(_tmp, "notes");
        Directory.CreateDirectory(en);
        Directory.CreateDirectory(fr);
        Directory.CreateDirectory(misc);

        File.WriteAllBytes(Path.Combine(en, "10-export.png"), [1]);
        File.WriteAllBytes(Path.Combine(en, "2-edit.png"), [1]);
        File.WriteAllBytes(Path.Combine(en, "1-home.png"), [1]);
        File.WriteAllBytes(Path.Combine(fr, "02-edition.png"), [1]);
        File.WriteAllBytes(Path.Combine(fr, "01-accueil.png"), [1]);

        var warnings = new List<string>();
        var shots = PortalContent.DiscoverLanguageShots(_tmp, warn: warnings.Add);

        Assert.Equal(2, shots.Count);
        Assert.Equal(["1-home.png", "2-edit.png", "10-export.png"], shots["en-US"].Select(Path.GetFileName).ToList());
        Assert.Equal(["01-accueil.png", "02-edition.png"], shots["fr-FR"].Select(Path.GetFileName).ToList());
        Assert.Contains(warnings, w => w.Contains("notes", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DiscoverLanguageShots_SupportsSingleLanguageFolderAndLocaleFilter()
    {
        string en = Path.Combine(_tmp, "en-US");
        string es = Path.Combine(_tmp, "es-ES");
        Directory.CreateDirectory(en);
        Directory.CreateDirectory(es);
        File.WriteAllBytes(Path.Combine(en, "01-home.png"), [1]);
        File.WriteAllBytes(Path.Combine(es, "01-inicio.png"), [1]);

        var single = PortalContent.DiscoverLanguageShots(en);
        Assert.Single(single);
        Assert.True(single.ContainsKey("en-US"));

        var filtered = PortalContent.DiscoverLanguageShots(_tmp, targetLocales: ["es-ES"]);
        Assert.Single(filtered);
        Assert.True(filtered.ContainsKey("es-ES"));
    }

    [Fact]
    public void DiscoverLanguageShots_RejectsUnnumberedImages()
    {
        string en = Path.Combine(_tmp, "en-US");
        Directory.CreateDirectory(en);
        File.WriteAllBytes(Path.Combine(en, "home.png"), [1]);

        var ex = Assert.Throws<DecoException>(() => PortalContent.DiscoverLanguageShots(_tmp));
        Assert.Equal("portal-shots-order", ex.Reason);
    }

    [Fact]
    public void HelpColorizer_ColorsExamplesAndTipsHeaders()
    {
        const string sample = "Examples:\n  deco store price\nTips:\n  Pass --dry-run first";
        string plain = HelpColorizer.ColorizeCore(sample, ansiOn: false);
        Assert.Equal(sample, plain);

        string ansi = HelpColorizer.ColorizeCore(sample, ansiOn: true);
        Assert.Contains("\u001b[33mExamples:\u001b[0m", ansi);
        Assert.Contains("\u001b[36m  deco store price\u001b[0m", ansi);
        Assert.Contains("\u001b[33mTips:\u001b[0m", ansi);
    }
}
