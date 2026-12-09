using DevCli.Commands;
using DevCli.Core;

namespace DevCli.Commands.Tests;

public sealed class SupplyChainAuditTests : IDisposable
{
    private readonly string _tmp;

    public SupplyChainAuditTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-supply-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void DiscoverNuGetPackages_ReadsLockfileAndCsprojSkippingBinObj()
    {
        Directory.CreateDirectory(Path.Combine(_tmp, "src", "App", "bin", "Release"));
        File.WriteAllText(Path.Combine(_tmp, "src", "App", "bin", "Release", "App.csproj"),
            "<Project><ItemGroup><PackageReference Include=\"IgnoredPkg\" Version=\"1.0.0\" /></ItemGroup></Project>");

        File.WriteAllText(Path.Combine(_tmp, "src", "App", "App.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Spectre.Console" Version="0.57.2" />
                <PackageReference Include="VarPkg" Version="$(SomeVar)" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(_tmp, "src", "App", "packages.lock.json"), """
            {
              "version": 1,
              "dependencies": {
                "net11.0": {
                  "Newtonsoft.Json": { "resolved": "13.0.1" },
                  "Spectre.Console": { "resolved": "0.57.2" }
                }
              }
            }
            """);

        List<SupplyChainAudit.PackageRef> pkgs = SupplyChainAudit.DiscoverNuGetPackages(_tmp);

        Assert.Equal(2, pkgs.Count);
        Assert.Contains(pkgs, p => p.Name == "Newtonsoft.Json" && p.Version == "13.0.1");
        Assert.Contains(pkgs, p => p.Name == "Spectre.Console" && p.Version == "0.57.2");
        Assert.DoesNotContain(pkgs, p => p.Name == "IgnoredPkg" || p.Name == "VarPkg");
    }

    [Fact]
    public void BuildAndParseOsvBatchAndVulnerability_ExtractsFixAndSeverity()
    {
        var pkgs = new List<SupplyChainAudit.PackageRef>
        {
            new("Newtonsoft.Json", "12.0.1", "App.csproj"),
            new("Spectre.Console", "0.57.2", "App.csproj"),
        };

        string req = SupplyChainAudit.BuildOsvBatchRequestJson(pkgs);
        Assert.Contains("\"ecosystem\":\"NuGet\"", req);
        Assert.Contains("Newtonsoft.Json", req);

        const string batchResp = """
            {
              "results": [
                { "vulns": [ { "id": "GHSA-5crp-9r3c-p9vr" } ] },
                {}
              ]
            }
            """;

        var matches = SupplyChainAudit.ParseOsvBatchResponse(batchResp, pkgs);
        Assert.Single(matches);
        Assert.Equal("GHSA-5crp-9r3c-p9vr", matches[0].VulnerabilityId);
        Assert.Equal("Newtonsoft.Json", matches[0].Package.Name);

        const string vulnDetail = """
            {
              "id": "GHSA-5crp-9r3c-p9vr",
              "summary": "Improper Handling of Exceptional Conditions in Newtonsoft.Json",
              "database_specific": { "severity": "HIGH" },
              "affected": [
                {
                  "package": { "ecosystem": "NuGet", "name": "Newtonsoft.Json" },
                  "ranges": [
                    {
                      "type": "ECOSYSTEM",
                      "events": [ { "introduced": "0" }, { "fixed": "13.0.1" } ]
                    }
                  ]
                }
              ]
            }
            """;

        var finding = SupplyChainAudit.ParseOsvVulnerability(vulnDetail, matches[0].Package, "fallback");
        Assert.Equal("GHSA-5crp-9r3c-p9vr", finding.Id);
        Assert.Equal("HIGH", finding.Severity);
        Assert.Equal("13.0.1", finding.FixedVersion);
        Assert.Contains("Newtonsoft.Json", finding.Summary);
    }

    [Fact]
    public void ParseNuGetRegistration_DetectsDeprecationAndLatestStable()
    {
        const string regJson = """
            {
              "items": [
                {
                  "items": [
                    {
                      "catalogEntry": {
                        "version": "1.0.0",
                        "listed": true,
                        "deprecation": {
                          "reasons": ["Legacy"],
                          "message": "Use NewPkg instead."
                        }
                      }
                    },
                    {
                      "catalogEntry": {
                        "version": "2.1.0",
                        "listed": true
                      }
                    },
                    {
                      "catalogEntry": {
                        "version": "3.0.0-preview.1",
                        "listed": true
                      }
                    }
                  ]
                }
              ]
            }
            """;

        var health = SupplyChainAudit.ParseNuGetRegistration("OldPkg", "1.0.0", regJson);
        Assert.True(health.Deprecated);
        Assert.Equal("Use NewPkg instead.", health.DeprecationMessage);
        Assert.Equal("2.1.0", health.LatestVersion);
    }

    [Fact]
    public void DoctorChecks_EvaluateSupplyChainChecks_FlagsVulnsAsFailAndDeprecationsAsWarn()
    {
        var clean = DoctorChecks.EvaluateSupplyChainChecks(5, [], []);
        Assert.All(clean, c => Assert.Equal(DoctorChecks.Pass, c.Status));

        var vulns = new List<SupplyChainAudit.VulnerabilityFinding>
        {
            new("Newtonsoft.Json", "12.0.1", "GHSA-5crp-9r3c-p9vr", "Vuln", "13.0.1", "HIGH"),
        };
        var health = new List<SupplyChainAudit.PackageHealthFinding>
        {
            new("OldPkg", "1.0.0", "2.0.0", true, "Legacy"),
        };

        var flagged = DoctorChecks.EvaluateSupplyChainChecks(5, vulns, health);
        Assert.Equal(DoctorChecks.Fail, flagged.Single(c => c.Id == "osv-vulnerabilities").Status);
        Assert.Equal(DoctorChecks.Warn, flagged.Single(c => c.Id == "nuget-deprecation").Status);
    }
}
