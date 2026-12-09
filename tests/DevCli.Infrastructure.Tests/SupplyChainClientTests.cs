using System.Net;
using System.Text;
using DevCli.Core;
using DevCli.Infrastructure;

namespace DevCli.Infrastructure.Tests;

public sealed class SupplyChainClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    [Fact]
    public async Task CheckVulnerabilitiesAsync_QueriesBatchAndDetails()
    {
        var handler = new StubHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url.EndsWith("/v1/querybatch", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"results":[{"vulns":[{"id":"GHSA-1234"}]}]}""", Encoding.UTF8, "application/json"),
                };
            }

            if (url.EndsWith("/v1/vulns/GHSA-1234", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"GHSA-1234","summary":"Test vuln","database_specific":{"severity":"MODERATE"},"affected":[{"package":{"name":"PkgA"},"ranges":[{"events":[{"fixed":"2.0.0"}]}]}]}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new SupplyChainClient(new HttpClient(handler));
        var findings = await client.CheckVulnerabilitiesAsync([new SupplyChainAudit.PackageRef("PkgA", "1.0.0", "App.csproj")]);

        Assert.Single(findings);
        Assert.Equal("GHSA-1234", findings[0].Id);
        Assert.Equal("MODERATE", findings[0].Severity);
        Assert.Equal("2.0.0", findings[0].FixedVersion);
    }

    [Fact]
    public async Task CheckPackageHealthAsync_QueriesNuGetRegistration()
    {
        var handler = new StubHandler(req =>
        {
            Assert.Contains("api.nuget.org/v3/registration5-gz-semver2/pkga/index.json", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"items":[{"items":[{"catalogEntry":{"version":"1.0.0","listed":true}},{"catalogEntry":{"version":"1.2.0","listed":true}}]}]}""", Encoding.UTF8, "application/json"),
            };
        });

        var client = new SupplyChainClient(new HttpClient(handler));
        var health = await client.CheckPackageHealthAsync([new SupplyChainAudit.PackageRef("PkgA", "1.0.0", "App.csproj")]);

        Assert.Single(health);
        Assert.False(health[0].Deprecated);
        Assert.Equal("1.2.0", health[0].LatestVersion);
    }
}
