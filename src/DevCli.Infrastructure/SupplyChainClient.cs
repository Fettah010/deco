using System.Net;
using System.Text;
using DevCli.Core;

namespace DevCli.Infrastructure;

public interface ISupplyChainClient
{
    Task<List<SupplyChainAudit.VulnerabilityFinding>> CheckVulnerabilitiesAsync(
        IReadOnlyList<SupplyChainAudit.PackageRef> packages,
        CancellationToken cancellationToken = default);

    Task<List<SupplyChainAudit.PackageHealthFinding>> CheckPackageHealthAsync(
        IReadOnlyList<SupplyChainAudit.PackageRef> packages,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Free, unauthenticated HTTP client for OSV.dev (<c>api.osv.dev</c>) batch
/// vulnerability scanning and NuGet v3 (<c>api.nuget.org</c>) package
/// deprecation / latest-version checks.
/// </summary>
public sealed class SupplyChainClient : ISupplyChainClient
{
    private readonly HttpClient _http;

    public SupplyChainClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
        }
        else
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            };
            _http = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30),
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"deco/{Core.CliConstants.Version}");
        }
    }

    public async Task<List<SupplyChainAudit.VulnerabilityFinding>> CheckVulnerabilitiesAsync(
        IReadOnlyList<SupplyChainAudit.PackageRef> packages,
        CancellationToken cancellationToken = default)
    {
        if (packages.Count == 0)
        {
            return [];
        }

        string body = SupplyChainAudit.BuildOsvBatchRequestJson(packages);
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage resp = await _http
            .PostAsync("https://api.osv.dev/v1/querybatch", content, cancellationToken)
            .ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        string batchJson = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        List<SupplyChainAudit.OsvMatch> matches = SupplyChainAudit.ParseOsvBatchResponse(batchJson, packages);
        var findings = new List<SupplyChainAudit.VulnerabilityFinding>(matches.Count);
        var vulnCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (SupplyChainAudit.OsvMatch match in matches)
        {
            if (!vulnCache.TryGetValue(match.VulnerabilityId, out string? vulnJson))
            {
                using HttpResponseMessage vResp = await _http
                    .GetAsync($"https://api.osv.dev/v1/vulns/{Uri.EscapeDataString(match.VulnerabilityId)}", cancellationToken)
                    .ConfigureAwait(false);
                if (vResp.IsSuccessStatusCode)
                {
                    vulnJson = await vResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    vulnCache[match.VulnerabilityId] = vulnJson;
                }
            }

            if (!string.IsNullOrWhiteSpace(vulnJson))
            {
                findings.Add(SupplyChainAudit.ParseOsvVulnerability(vulnJson, match.Package, match.VulnerabilityId));
            }
            else
            {
                findings.Add(new SupplyChainAudit.VulnerabilityFinding(
                    match.Package.Name, match.Package.Version, match.VulnerabilityId, string.Empty, null, "UNKNOWN"));
            }
        }

        return findings;
    }

    public async Task<List<SupplyChainAudit.PackageHealthFinding>> CheckPackageHealthAsync(
        IReadOnlyList<SupplyChainAudit.PackageRef> packages,
        CancellationToken cancellationToken = default)
    {
        if (packages.Count == 0)
        {
            return [];
        }

        var findings = new List<SupplyChainAudit.PackageHealthFinding>(packages.Count);
        foreach (SupplyChainAudit.PackageRef pkg in packages)
        {
            string url = $"https://api.nuget.org/v3/registration5-gz-semver2/{Uri.EscapeDataString(pkg.Name.ToLowerInvariant())}/index.json";
            using HttpResponseMessage resp = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                continue;
            }

            string regJson = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            findings.Add(SupplyChainAudit.ParseNuGetRegistration(pkg.Name, pkg.Version, regJson));
        }

        return findings;
    }
}
