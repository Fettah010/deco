using DevCli.Commands;
using DevCli.Core;

namespace DevCli.Commands.Tests;

public sealed class PartnerPortalPlanningTests
{
    private static readonly PartnerPriceTierCatalog SampleCatalog = new(
    [
        new("tier-free", "USD", "USD - United States", 0m, "Free"),
        new("tier-usd-299", "USD", "USD - United States", 2.99m, "$2.99"),
        new("tier-eur-299", "EUR", "EUR - France", 2.99m, "€ 2,99"),
        new("tier-eur-1999", "EUR", "EUR - France", 19.99m, "€ 19,99"),
    ]);

    [Theory]
    [InlineData("USD", "2.99", "tier-usd-299")]
    [InlineData("USD - United States", "$2.99", "tier-usd-299")]
    [InlineData("EUR", "€ 2,99", "tier-eur-299")]
    [InlineData("France", "2,99", "tier-eur-299")]
    [InlineData("EUR - France", "19.99", "tier-eur-1999")]
    public void MatchTier_ResolvesCurrencyAndLocaleDecimalAmounts(string currency, string price, string expectedTierId)
    {
        PartnerPriceTier match = PartnerPriceCatalogMatcher.MatchTier(SampleCatalog, currency, price, allowFree: false);
        Assert.Equal(expectedTierId, match.TierId);
    }

    [Fact]
    public void MatchTier_BlocksFreeUnlessAllowFreePassed()
    {
        var blocked = Assert.Throws<DecoException>(() =>
            PartnerPriceCatalogMatcher.MatchTier(SampleCatalog, "USD", "Free", allowFree: false));
        Assert.Equal("portal-free-blocked", blocked.Reason);

        PartnerPriceTier free = PartnerPriceCatalogMatcher.MatchTier(SampleCatalog, "USD", "0", allowFree: true);
        Assert.Equal("tier-free", free.TierId);
    }

    [Fact]
    public void MatchTier_ThrowsClearErrorWhenTierMissing()
    {
        var ex = Assert.Throws<DecoException>(() =>
            PartnerPriceCatalogMatcher.MatchTier(SampleCatalog, "GBP", "4.99", allowFree: false));
        Assert.Equal("partner-tier-not-found", ex.Reason);
    }

    [Fact]
    public void BuildShotPlan_KeepsUnchangedUploadsNewAndDeletesStale()
    {
        string[] local = [@"C:\shots\01-home.png", @"C:\shots\02-editor.png", @"C:\shots\03-export.png"];
        PartnerRemoteAsset[] remote =
        [
            new("a1", "01-home.png", 100, "HASH_HOME", 0),
            new("a2", "02-editor.png", 120, "HASH_OLD", 1),
            new("a9", "99-legacy.png", 90, "HASH_LEGACY", 2),
        ];
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [local[0]] = "HASH_HOME",
            [local[1]] = "HASH_NEW",
            [local[2]] = "HASH_EXPORT",
        };

        PartnerShotPlan plan = PartnerShotPlanner.BuildPlan(local, remote, hashes);

        Assert.True(plan.RequiresReorder);
        Assert.Contains(plan.Items, i => i.Action == PartnerShotDiffAction.Keep && i.FileName == "01-home.png" && i.RemoteAssetId == "a1");
        Assert.Contains(plan.Items, i => i.Action == PartnerShotDiffAction.Delete && i.FileName == "02-editor.png" && i.RemoteAssetId == "a2");
        Assert.Contains(plan.Items, i => i.Action == PartnerShotDiffAction.Upload && i.FileName == "02-editor.png" && i.TargetOrder == 1);
        Assert.Contains(plan.Items, i => i.Action == PartnerShotDiffAction.Upload && i.FileName == "03-export.png" && i.TargetOrder == 2);
        Assert.Contains(plan.Items, i => i.Action == PartnerShotDiffAction.Delete && i.FileName == "99-legacy.png" && i.RemoteAssetId == "a9");
    }

    [Theory]
    [InlineData("partner-auth-expired", "portal-auth")]
    [InlineData("partner-auth-interactive-blocked", "--allow-interactive-auth")]
    [InlineData("partner-api-drift", "--engine edge")]
    [InlineData("portal-api-split-brain", "--engine api")]
    [InlineData("partner-tier-not-found", "portal-price")]
    [InlineData("partner-rate-limited", "429")]
    public void PortalRemediation_CoversHeadlessApiErrorCodes(string reason, string expectedSnippet)
    {
        string? fix = PortalRemediation.For(reason);
        Assert.NotNull(fix);
        Assert.Contains(expectedSnippet, fix, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ListingPlanner_DetectsDevStudioFeaturesAndLineEndingMatches()
    {
        var remote = new PartnerLocaleListingPatch(
            "en-US",
            "Line 1\r\nLine 2",
            "Short",
            "Notes",
            ["Fast", "Clean"],
            "WrongStudio");
        var local = new PortalContent.LocaleContent(
            "en-US",
            "Line 1\nLine 2",
            "Notes",
            "Short",
            ["Fast", "Clean"]);

        Assert.False(PartnerListingPlanner.LocalesMatch(remote, local, "Formixa Studio"));
        var same = remote with { DevStudio = "Formixa Studio" };
        Assert.True(PartnerListingPlanner.LocalesMatch(same, local, "Formixa Studio"));
    }
}
