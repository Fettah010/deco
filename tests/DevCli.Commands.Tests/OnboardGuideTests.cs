using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class OnboardGuideTests
{
    [Fact]
    public void Create_SeparatesLocalReadinessFromOwnerAndMicrosoftActions()
    {
        var context = new Core.ProjectContext(
            @"C:\apps\SampleApp", "SampleApp", null, null, null, null, false,
            ["en-US"], @"C:\apps\SampleApp\Msix", @"C:\apps\SampleApp\Store",
            @"C:\apps\SampleApp\Listing", null, null);
        var checks = new[]
        {
            new DoctorChecks.Check("manifest", DoctorChecks.Warn, "No manifest.", "Run init."),
        };

        OnboardGuide.Report report = OnboardGuide.Create(context, checks);

        Assert.Equal("needs-action", report.Stages.Single(stage => stage.Id == "configure").Status);
        Assert.Equal("not-checked", report.Stages.Single(stage => stage.Id == "local-validation").Status);
        Assert.Equal("not-checked", report.Stages.Single(stage => stage.Id == "store-prerequisites").Status);
        Assert.Equal("owner-action", report.Stages.Single(stage => stage.Id == "tester-distribution").Status);
        Assert.Contains("Package flights", report.Stages.Single(stage => stage.Id == "tester-distribution").Detail);
        string json = System.Text.Json.JsonSerializer.Serialize(report);
        Assert.Contains("doctor --workflow store-api", json);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
    }
}
