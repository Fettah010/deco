using System.Net.Http.Headers;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevCli.Core;

namespace DevCli.Infrastructure;

public sealed record GitHubReleaseUpdate(
    string TagName,
    string Version,
    string ReleaseUrl,
    string InstallerName,
    Uri? InstallerUrl,
    long? InstallerSize,
    Uri? ChecksumUrl)
{
    public bool HasInstaller => InstallerUrl is not null && ChecksumUrl is not null && InstallerSize is not null;
}

public sealed record UpdateCheckResult(
    string CurrentVersion,
    string LatestVersion,
    bool UpdateAvailable,
    GitHubReleaseUpdate Release);

public sealed class GitHubReleaseUpdateClient
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/Fettah010/deco/releases/latest";
    private const long MaximumInstallerSize = 512L * 1024 * 1024;
    private static readonly Regex VersionPattern = new(
        @"^v?(?<core>\d+\.\d+\.\d+(?:\.\d+)?)(?:-(?<pre>[0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HttpClient _http;

    public GitHubReleaseUpdateClient(HttpClient http)
    {
        _http = http;
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("deco-update-check/1.0");
        }
    }

    public async Task<UpdateCheckResult> CheckLatestAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        ComparableVersion current = ParseVersion(currentVersion, allowPrerelease: true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            using HttpResponseMessage response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new DecoException("No stable GitHub release is published yet.", "update-release-not-found");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DecoException(
                    $"GitHub update check failed (HTTP {(int)response.StatusCode}). Check your connection or try again later.",
                    "update-check-failed");
            }

            if (response.Content.Headers.ContentLength is > 1_000_000)
            {
                throw new DecoException("GitHub returned an unexpectedly large release response.", "update-response-invalid");
            }

            string json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(json);
            GitHubReleaseUpdate release = ParseRelease(document.RootElement);
            ComparableVersion latest = ParseVersion(release.Version, allowPrerelease: false);
            bool available = latest.Numeric.CompareTo(current.Numeric) > 0
                || (latest.Numeric.CompareTo(current.Numeric) == 0 && current.IsPrerelease);
            return new UpdateCheckResult(currentVersion, release.Version, available, release);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DecoException("GitHub update check timed out after 30 seconds.", "update-check-timeout");
        }
        catch (HttpRequestException ex)
        {
            throw new DecoException($"Could not check GitHub for updates: {ex.Message}", "update-check-failed");
        }
        catch (JsonException ex)
        {
            throw new DecoException($"GitHub returned invalid release metadata: {ex.Message}", "update-response-invalid");
        }
    }

    public async Task DownloadAndVerifyInstallerAsync(
        GitHubReleaseUpdate release,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        if (!release.HasInstaller || release.InstallerSize is null || release.InstallerUrl is null || release.ChecksumUrl is null)
        {
            throw new DecoException(
                $"Release {release.TagName} does not contain both the Windows x64 setup executable and its SHA-256 file.",
                "update-assets-missing");
        }

        if (release.InstallerSize <= 0 || release.InstallerSize > MaximumInstallerSize)
        {
            throw new DecoException("The update installer has an invalid or unsupported size.", "update-asset-invalid");
        }

        string expectedInstallerName = $"deco-{ParseVersion(release.Version, allowPrerelease: false).Core}-win-x64-setup.exe";
        if (!string.Equals(release.InstallerName, expectedInstallerName, StringComparison.Ordinal))
        {
            throw new DecoException("The release installer name does not match its version.", "update-asset-invalid");
        }

        ValidateAssetUri(release.InstallerUrl);
        ValidateAssetUri(release.ChecksumUrl);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        bool installerDownloaded = false;
        try
        {
            string checksum = await DownloadChecksumAsync(release.ChecksumUrl, timeout.Token).ConfigureAwait(false);
            await DownloadFileAsync(release.InstallerUrl, destinationPath, release.InstallerSize.Value, timeout.Token)
                .ConfigureAwait(false);
            installerDownloaded = true;

            string[] fields = checksum.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 2
                || !string.Equals(fields[1].TrimStart('*'), release.InstallerName, StringComparison.Ordinal)
                || fields[0].Length != 64
                || !fields[0].All(Uri.IsHexDigit))
            {
                throw new DecoException("The release SHA-256 file is malformed or names a different installer.", "update-checksum-invalid");
            }

            await using var stream = File.OpenRead(destinationPath);
            byte[] digest = await SHA256.HashDataAsync(stream, timeout.Token).ConfigureAwait(false);
            string actual = Convert.ToHexString(digest);
            if (!string.Equals(actual, fields[0], StringComparison.OrdinalIgnoreCase))
            {
                throw new DecoException("The downloaded installer failed its SHA-256 check; it will not be run.", "update-checksum-mismatch");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            if (installerDownloaded)
            {
                DeleteIfPresent(destinationPath);
            }
            throw new DecoException("The update download timed out after 10 minutes.", "update-download-timeout");
        }
        catch
        {
            if (installerDownloaded)
            {
                DeleteIfPresent(destinationPath);
            }
            throw;
        }
    }

    private async Task<string> DownloadChecksumAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using HttpResponseMessage response = await _http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        EnsureDownloadResponse(response);
        if (response.Content.Headers.ContentLength is > 4096)
        {
            throw new DecoException("The release checksum file is unexpectedly large.", "update-checksum-invalid");
        }

        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (text.Length > 4096)
        {
            throw new DecoException("The release checksum file is unexpectedly large.", "update-checksum-invalid");
        }

        return text.Trim();
    }

    private async Task DownloadFileAsync(
        Uri uri,
        string destinationPath,
        long expectedSize,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using HttpResponseMessage response = await _http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        EnsureDownloadResponse(response);

        if (response.Content.Headers.ContentLength is long length && length != expectedSize)
        {
            throw new DecoException("The setup download size does not match the release metadata.", "update-asset-invalid");
        }

        bool created = false;
        try
        {
            await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(
                destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            created = true;
            byte[] buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                int read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > expectedSize || total > MaximumInstallerSize)
                {
                    throw new DecoException("The setup download exceeded its declared size.", "update-asset-invalid");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (total != expectedSize)
            {
                throw new DecoException("The setup download was incomplete.", "update-download-incomplete");
            }
        }
        catch
        {
            if (created)
            {
                DeleteIfPresent(destinationPath);
            }
            throw;
        }
    }

    private static GitHubReleaseUpdate ParseRelease(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new DecoException("GitHub release metadata is not an object.", "update-response-invalid");
        }

        string tag = RequiredString(root, "tag_name");
        string releaseUrl = RequiredString(root, "html_url");
        if (!Uri.TryCreate(releaseUrl, UriKind.Absolute, out Uri? releaseUri)
            || releaseUri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(releaseUri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || !releaseUri.IsDefaultPort
            || !string.IsNullOrEmpty(releaseUri.UserInfo)
            || !releaseUri.AbsolutePath.StartsWith("/Fettah010/deco/releases/tag/", StringComparison.OrdinalIgnoreCase))
        {
            throw new DecoException("GitHub returned an invalid release page URL.", "update-response-invalid");
        }

        if (root.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True)
        {
            throw new DecoException("The latest release is still a draft and cannot be installed.", "update-release-invalid");
        }

        if (root.TryGetProperty("prerelease", out JsonElement prerelease) && prerelease.ValueKind == JsonValueKind.True)
        {
            throw new DecoException("The latest release is a prerelease; only stable updates are supported.", "update-release-invalid");
        }

        ComparableVersion version = ParseVersion(tag, allowPrerelease: false);
        string installerName = $"deco-{version.Core}-win-x64-setup.exe";
        string checksumName = installerName + ".sha256";
        var assets = new List<(string Name, Uri Url, long Size)>();
        if (root.TryGetProperty("assets", out JsonElement assetArray) && assetArray.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assetArray.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object)
                {
                    throw new DecoException("GitHub returned an invalid release asset entry.", "update-response-invalid");
                }

                string name = RequiredString(asset, "name");
                string downloadUrl = RequiredString(asset, "browser_download_url");
                if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out Uri? downloadUri))
                {
                    throw new DecoException("GitHub returned an invalid release asset URL.", "update-response-invalid");
                }

                ValidateAssetUri(downloadUri);
                long size = asset.TryGetProperty("size", out JsonElement sizeElement) && sizeElement.TryGetInt64(out long parsedSize)
                    ? parsedSize
                    : -1;
                assets.Add((name, downloadUri, size));
            }
        }

        var installerMatches = assets.Where(asset => string.Equals(asset.Name, installerName, StringComparison.Ordinal)).ToList();
        var checksumMatches = assets.Where(asset => string.Equals(asset.Name, checksumName, StringComparison.Ordinal)).ToList();
        if (installerMatches.Count > 1 || checksumMatches.Count > 1)
        {
            throw new DecoException("GitHub release contains duplicate update assets.", "update-release-invalid");
        }
        if ((installerMatches.Count == 1 && !HasAssetPath(installerMatches[0].Url, installerName))
            || (checksumMatches.Count == 1 && !HasAssetPath(checksumMatches[0].Url, checksumName)))
        {
            throw new DecoException("A GitHub release asset URL does not match its declared filename.", "update-asset-invalid");
        }

        var installer = installerMatches.SingleOrDefault();
        var checksum = checksumMatches.SingleOrDefault();
        return new GitHubReleaseUpdate(
            tag,
            version.Display,
            releaseUri.AbsoluteUri,
            installerName,
            installer.Url,
            installer.Size > 0 ? installer.Size : null,
            checksum.Url);
    }

    private static ComparableVersion ParseVersion(string value, bool allowPrerelease)
    {
        Match match = VersionPattern.Match(value.Trim());
        if (!match.Success)
        {
            throw new DecoException($"Release version '{value}' is not a supported numeric version.", "update-version-invalid");
        }

        string prerelease = match.Groups["pre"].Value;
        if (!allowPrerelease && prerelease.Length > 0)
        {
            throw new DecoException("Only stable releases can be installed.", "update-release-invalid");
        }

        if (!Version.TryParse(match.Groups["core"].Value, out Version? numeric))
        {
            throw new DecoException($"Release version '{value}' is invalid.", "update-version-invalid");
        }

        string display = match.Groups["core"].Value + (prerelease.Length > 0 ? "-" + prerelease : string.Empty);
        return new ComparableVersion(numeric, display, prerelease.Length > 0, match.Groups["core"].Value);
    }

    private static string RequiredString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out JsonElement value)
            || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new DecoException($"GitHub release metadata is missing '{property}'.", "update-response-invalid");
        }

        return value.GetString()!;
    }

    private static void ValidateAssetUri(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.AbsolutePath.StartsWith("/Fettah010/deco/releases/download/", StringComparison.OrdinalIgnoreCase))
        {
            throw new DecoException("Update assets must be HTTPS downloads from the Fettah010/deco GitHub releases.", "update-asset-invalid");
        }
    }

    private static bool HasAssetPath(Uri uri, string assetName) =>
        Uri.UnescapeDataString(uri.AbsolutePath).EndsWith("/" + assetName, StringComparison.Ordinal);

    private static void EnsureDownloadResponse(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new DecoException(
                $"GitHub release asset download failed (HTTP {(int)response.StatusCode}).",
                "update-download-failed");
        }

        Uri? finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null
            || finalUri.Scheme != Uri.UriSchemeHttps
            || !finalUri.IsDefaultPort
            || !string.IsNullOrEmpty(finalUri.UserInfo)
            || !(string.Equals(finalUri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
                || finalUri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
        {
            throw new DecoException("GitHub redirected a release asset to an untrusted host.", "update-asset-invalid");
        }
    }

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private sealed record ComparableVersion(Version Numeric, string Display, bool IsPrerelease, string Core);
}
