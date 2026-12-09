using System.Text.Json;
using System.Xml.Linq;

namespace DevCli.Core;

/// <summary>
/// Pure supply-chain and dependency audit logic: discovers NuGet packages
/// from <c>packages.lock.json</c> / <c>.csproj</c> / <c>Directory.Packages.props</c>,
/// builds and parses OSV.dev batch vulnerability queries, and parses NuGet v3
/// registration metadata for deprecation and latest-version checks.
/// </summary>
public static class SupplyChainAudit
{
    public sealed record PackageRef(string Name, string Version, string SourceFile);

    public sealed record OsvMatch(PackageRef Package, string VulnerabilityId);

    public sealed record VulnerabilityFinding(
        string PackageName,
        string InstalledVersion,
        string Id,
        string Summary,
        string? FixedVersion,
        string Severity);

    public sealed record PackageHealthFinding(
        string PackageName,
        string InstalledVersion,
        string? LatestVersion,
        bool Deprecated,
        string? DeprecationMessage);

    public sealed record AuditReport(
        int ScannedPackages,
        List<VulnerabilityFinding> Vulnerabilities,
        List<PackageHealthFinding> PackageHealth);

    public static List<PackageRef> DiscoverNuGetPackages(string repoRoot)
    {
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return [];
        }

        var found = new Dictionary<string, PackageRef>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string version, string source)
        {
            name = name.Trim();
            version = version.Trim();
            if (name.Length == 0 || version.Length == 0 || version.Contains('$', StringComparison.Ordinal))
            {
                return;
            }

            string key = $"{name}@{version}";
            if (!found.ContainsKey(key))
            {
                found[key] = new PackageRef(name, version, source);
            }
        }

        // 1. Prefer resolved versions from packages.lock.json when present.
        foreach (string lockFile in EnumerateRepoFiles(repoRoot, "packages.lock.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(lockFile));
                if (!doc.RootElement.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string rel = Path.GetRelativePath(repoRoot, lockFile);
                foreach (JsonProperty tfm in deps.EnumerateObject())
                {
                    if (tfm.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    foreach (JsonProperty pkg in tfm.Value.EnumerateObject())
                    {
                        if (pkg.Value.ValueKind == JsonValueKind.Object
                            && pkg.Value.TryGetProperty("resolved", out var res)
                            && res.ValueKind == JsonValueKind.String)
                        {
                            Add(pkg.Name, res.GetString() ?? string.Empty, rel);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 2. Also scan .csproj and Directory.Packages.props for explicit PackageReference / PackageVersion.
        var xmlFiles = EnumerateRepoFiles(repoRoot, "*.csproj")
            .Concat(EnumerateRepoFiles(repoRoot, "Directory.Packages.props"));
        foreach (string file in xmlFiles)
        {
            try
            {
                var doc = XDocument.Load(file);
                string rel = Path.GetRelativePath(repoRoot, file);
                foreach (XElement el in doc.Descendants())
                {
                    string local = el.Name.LocalName;
                    if (local is not ("PackageReference" or "PackageVersion"))
                    {
                        continue;
                    }

                    string? inc = el.Attribute("Include")?.Value ?? el.Attribute("Update")?.Value;
                    string? ver = el.Attribute("Version")?.Value
                        ?? el.Elements().FirstOrDefault(c => c.Name.LocalName == "Version")?.Value;
                    if (!string.IsNullOrWhiteSpace(inc) && !string.IsNullOrWhiteSpace(ver))
                    {
                        Add(inc, ver, rel);
                    }
                }
            }
            catch
            {
            }
        }

        return found.Values
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IEnumerable<string> EnumerateRepoFiles(string root, string pattern)
    {
        foreach (string file in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
        {
            string norm = file.Replace('\\', '/');
            if (norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains("/.git/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            yield return file;
        }
    }

    public static string BuildOsvBatchRequestJson(IReadOnlyList<PackageRef> packages)
    {
        return JsonSerializer.Serialize(new
        {
            queries = packages.Select(p => new
            {
                package = new { ecosystem = "NuGet", name = p.Name },
                version = p.Version,
            }),
        });
    }

    public static List<OsvMatch> ParseOsvBatchResponse(string batchJson, IReadOnlyList<PackageRef> queriedPackages)
    {
        var matches = new List<OsvMatch>();
        if (string.IsNullOrWhiteSpace(batchJson) || queriedPackages.Count == 0)
        {
            return matches;
        }

        using var doc = JsonDocument.Parse(batchJson);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return matches;
        }

        int i = 0;
        foreach (JsonElement item in results.EnumerateArray())
        {
            if (i >= queriedPackages.Count)
            {
                break;
            }

            PackageRef pkg = queriedPackages[i++];
            if (!item.TryGetProperty("vulns", out var vulns) || vulns.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement v in vulns.EnumerateArray())
            {
                string id = v.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString() ?? string.Empty
                    : string.Empty;
                if (!string.IsNullOrWhiteSpace(id))
                {
                    matches.Add(new OsvMatch(pkg, id));
                }
            }
        }

        return matches;
    }

    public static VulnerabilityFinding ParseOsvVulnerability(string vulnJson, PackageRef package, string fallbackId)
    {
        using var doc = JsonDocument.Parse(vulnJson);
        JsonElement root = doc.RootElement;

        string id = Str(root, "id") is { Length: > 0 } parsedId ? parsedId : fallbackId;
        string summary = Str(root, "summary");
        if (string.IsNullOrWhiteSpace(summary))
        {
            string details = Str(root, "details").Replace("\r", " ").Replace("\n", " ").Trim();
            summary = details.Length > 120 ? details[..120] + "..." : details;
        }

        string severity = string.Empty;
        if (root.TryGetProperty("database_specific", out var dbSpec) && dbSpec.ValueKind == JsonValueKind.Object)
        {
            severity = Str(dbSpec, "severity");
        }

        if (string.IsNullOrWhiteSpace(severity)
            && root.TryGetProperty("severity", out var sevArr)
            && sevArr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement s in sevArr.EnumerateArray())
            {
                string score = Str(s, "score");
                if (!string.IsNullOrWhiteSpace(score))
                {
                    severity = score;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(severity))
        {
            severity = "UNKNOWN";
        }

        string? fixedVersion = null;
        if (root.TryGetProperty("affected", out var affected) && affected.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement aff in affected.EnumerateArray())
            {
                if (aff.TryGetProperty("package", out var pkgObj) && pkgObj.ValueKind == JsonValueKind.Object)
                {
                    string affName = Str(pkgObj, "name");
                    if (!string.IsNullOrWhiteSpace(affName)
                        && !string.Equals(affName, package.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                if (!aff.TryGetProperty("ranges", out var ranges) || ranges.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement range in ranges.EnumerateArray())
                {
                    if (!range.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (JsonElement ev in events.EnumerateArray())
                    {
                        string fx = Str(ev, "fixed");
                        if (!string.IsNullOrWhiteSpace(fx))
                        {
                            fixedVersion = fx;
                            break;
                        }
                    }

                    if (fixedVersion is not null)
                    {
                        break;
                    }
                }

                if (fixedVersion is not null)
                {
                    break;
                }
            }
        }

        return new VulnerabilityFinding(package.Name, package.Version, id, summary, fixedVersion, severity);
    }

    public static PackageHealthFinding ParseNuGetRegistration(
        string packageName, string installedVersion, string registrationJson)
    {
        using var doc = JsonDocument.Parse(registrationJson);
        JsonElement root = doc.RootElement;

        string? latestStable = null;
        string? latestAny = null;
        bool deprecated = false;
        string? deprecationMessage = null;

        if (root.TryGetProperty("items", out var pages) && pages.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement page in pages.EnumerateArray())
            {
                if (!page.TryGetProperty("items", out var leaves) || leaves.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement leaf in leaves.EnumerateArray())
                {
                    if (!leaf.TryGetProperty("catalogEntry", out var entry) || entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string ver = Str(entry, "version");
                    if (string.IsNullOrWhiteSpace(ver))
                    {
                        continue;
                    }

                    bool listed = !entry.TryGetProperty("listed", out var listedEl) || listedEl.ValueKind != JsonValueKind.False;
                    if (listed)
                    {
                        latestAny = ver;
                        if (!ver.Contains('-', StringComparison.Ordinal))
                        {
                            latestStable = ver;
                        }
                    }

                    if (string.Equals(ver, installedVersion, StringComparison.OrdinalIgnoreCase)
                        && entry.TryGetProperty("deprecation", out var dep)
                        && dep.ValueKind == JsonValueKind.Object)
                    {
                        deprecated = true;
                        string msg = Str(dep, "message");
                        if (string.IsNullOrWhiteSpace(msg)
                            && dep.TryGetProperty("reasons", out var reasons)
                            && reasons.ValueKind == JsonValueKind.Array)
                        {
                            msg = string.Join(", ", reasons.EnumerateArray()
                                .Where(r => r.ValueKind == JsonValueKind.String)
                                .Select(r => r.GetString()));
                        }

                        deprecationMessage = string.IsNullOrWhiteSpace(msg) ? "Deprecated" : msg;
                    }
                }
            }
        }

        return new PackageHealthFinding(
            packageName,
            installedVersion,
            latestStable ?? latestAny,
            deprecated,
            deprecationMessage);
    }

    private static string Str(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;
}
