using System.Net;
using System.Security.Cryptography;
using System.Text;
using DevCli.Core;
using DevCli.Infrastructure;

namespace DevCli.Infrastructure.Tests;

public sealed class GitHubReleaseUpdateClientTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = _respond(request);
            response.RequestMessage ??= request;
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task CheckLatest_IdentifiesNewStableReleaseAndExactAssets()
    {
        using var http = CreateClient(ReleaseJson("v1.2.3", withAssets: true));
        var client = new GitHubReleaseUpdateClient(http);

        UpdateCheckResult result = await client.CheckLatestAsync("1.2.2");

        Assert.True(result.UpdateAvailable);
        Assert.Equal("1.2.3", result.LatestVersion);
        Assert.Equal("deco-1.2.3-win-x64-setup.exe", result.Release.InstallerName);
        Assert.True(result.Release.HasInstaller);
    }

    [Fact]
    public async Task CheckLatest_StableReleaseSupersedesSameVersionPrerelease()
    {
        using var http = CreateClient(ReleaseJson("v1.2.3", withAssets: false));
        var client = new GitHubReleaseUpdateClient(http);

        UpdateCheckResult result = await client.CheckLatestAsync("1.2.3-beta.1");

        Assert.True(result.UpdateAvailable);
    }

    [Fact]
    public async Task CheckLatest_DoesNotOfferSameOrNewerCurrentVersion()
    {
        using var http = CreateClient(ReleaseJson("v1.2.3", withAssets: false));
        var client = new GitHubReleaseUpdateClient(http);

        UpdateCheckResult same = await client.CheckLatestAsync("1.2.3");
        UpdateCheckResult newer = await client.CheckLatestAsync("1.2.4");

        Assert.False(same.UpdateAvailable);
        Assert.False(newer.UpdateAvailable);
        Assert.False(same.Release.HasInstaller);
    }

    [Fact]
    public async Task CheckLatest_RejectsPrereleaseAndNonGitHubAssetUrls()
    {
        using var prereleaseHttp = CreateClient(ReleaseJson("v1.2.3-rc.1", withAssets: false));
        var prereleaseClient = new GitHubReleaseUpdateClient(prereleaseHttp);
        await Assert.ThrowsAsync<DecoException>(() => prereleaseClient.CheckLatestAsync("1.0.0"));

        using var invalidAssetHttp = CreateClient(ReleaseJson("v1.2.3", withAssets: true)
            .Replace("https://github.com/Fettah010/deco/releases/download", "https://example.com/download", StringComparison.Ordinal));
        var invalidAssetClient = new GitHubReleaseUpdateClient(invalidAssetHttp);
        await Assert.ThrowsAsync<DecoException>(() => invalidAssetClient.CheckLatestAsync("1.0.0"));

        using var mismatchedAssetHttp = CreateClient(ReleaseJson("v1.2.3", withAssets: true)
            .Replace("/v1.2.3/deco-1.2.3-win-x64-setup.exe", "/v1.2.3/other.exe", StringComparison.Ordinal));
        var mismatchedAssetClient = new GitHubReleaseUpdateClient(mismatchedAssetHttp);
        await Assert.ThrowsAsync<DecoException>(() => mismatchedAssetClient.CheckLatestAsync("1.0.0"));
    }

    [Fact]
    public async Task CheckLatest_ReportsWhenNoStableReleaseExists()
    {
        using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var client = new GitHubReleaseUpdateClient(http);

        DecoException error = await Assert.ThrowsAsync<DecoException>(() => client.CheckLatestAsync("1.0.0"));

        Assert.Equal("update-release-not-found", error.Reason);
    }

    [Fact]
    public async Task DownloadAndVerifyInstaller_StoresOnlyMatchingChecksum()
    {
        byte[] installer = Encoding.UTF8.GetBytes("verified installer payload");
        string hash = Convert.ToHexString(SHA256.HashData(installer));
        string json = ReleaseJson("v1.2.3", withAssets: true, installerSize: installer.Length);
        using var http = CreateClient(json, installer, checksum: $"{hash}  deco-1.2.3-win-x64-setup.exe");
        var client = new GitHubReleaseUpdateClient(http);
        UpdateCheckResult release = await client.CheckLatestAsync("1.0.0");
        string directory = CreateTempDirectory();
        string installerPath = Path.Combine(directory, release.Release.InstallerName);

        try
        {
            await client.DownloadAndVerifyInstallerAsync(release.Release, installerPath);

            Assert.Equal(installer, await File.ReadAllBytesAsync(installerPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadAndVerifyInstaller_DeletesPayloadWhenChecksumDoesNotMatch()
    {
        byte[] installer = Encoding.UTF8.GetBytes("untrusted installer payload");
        using var http = CreateClient(
            ReleaseJson("v1.2.3", withAssets: true, installerSize: installer.Length),
            installer,
            checksum: $"{new string('0', 64)}  deco-1.2.3-win-x64-setup.exe");
        var client = new GitHubReleaseUpdateClient(http);
        UpdateCheckResult release = await client.CheckLatestAsync("1.0.0");
        string directory = CreateTempDirectory();
        string installerPath = Path.Combine(directory, release.Release.InstallerName);

        try
        {
            await Assert.ThrowsAsync<DecoException>(() =>
                client.DownloadAndVerifyInstallerAsync(release.Release, installerPath));

            Assert.False(File.Exists(installerPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadAndVerifyInstaller_RejectsMissingReleaseAssets()
    {
        using var http = CreateClient(ReleaseJson("v1.2.3", withAssets: false));
        var client = new GitHubReleaseUpdateClient(http);
        UpdateCheckResult release = await client.CheckLatestAsync("1.0.0");
        string directory = CreateTempDirectory();

        try
        {
            await Assert.ThrowsAsync<DecoException>(() =>
                client.DownloadAndVerifyInstallerAsync(release.Release, Path.Combine(directory, "setup.exe")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadAndVerifyInstaller_DoesNotDeleteAnExistingDestination()
    {
        byte[] installer = Encoding.UTF8.GetBytes("verified installer payload");
        string hash = Convert.ToHexString(SHA256.HashData(installer));
        using var http = CreateClient(
            ReleaseJson("v1.2.3", withAssets: true, installerSize: installer.Length),
            installer,
            checksum: $"{hash}  deco-1.2.3-win-x64-setup.exe");
        var client = new GitHubReleaseUpdateClient(http);
        UpdateCheckResult release = await client.CheckLatestAsync("1.0.0");
        string directory = CreateTempDirectory();
        string installerPath = Path.Combine(directory, release.Release.InstallerName);
        await File.WriteAllTextAsync(installerPath, "preserve");

        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                client.DownloadAndVerifyInstallerAsync(release.Release, installerPath));

            Assert.Equal("preserve", await File.ReadAllTextAsync(installerPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static HttpClient CreateClient(
        string releaseJson,
        byte[]? installer = null,
        string? checksum = null)
    {
        var handler = new FakeHandler(request =>
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/releases/latest", StringComparison.Ordinal))
            {
                return Json(releaseJson);
            }

            if (path.EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(checksum ?? string.Empty, Encoding.UTF8),
                };
            }

            if (path.EndsWith(".exe", StringComparison.Ordinal) && installer is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(installer),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        return new HttpClient(handler);
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static string ReleaseJson(string tag, bool withAssets, long installerSize = 27)
    {
        string assets = withAssets
            ? $$"""
                "assets": [
                  {
                    "name": "deco-1.2.3-win-x64-setup.exe",
                    "browser_download_url": "https://github.com/Fettah010/deco/releases/download/{{tag}}/deco-1.2.3-win-x64-setup.exe",
                    "size": {{installerSize}}
                  },
                  {
                    "name": "deco-1.2.3-win-x64-setup.exe.sha256",
                    "browser_download_url": "https://github.com/Fettah010/deco/releases/download/{{tag}}/deco-1.2.3-win-x64-setup.exe.sha256",
                    "size": 100
                  }
                ],
                """
            : string.Empty;

        return $$"""
            {
              "tag_name": "{{tag}}",
              "html_url": "https://github.com/Fettah010/deco/releases/tag/{{tag}}",
              "draft": false,
              "prerelease": false,
              {{assets}}
              "body": "Release notes"
            }
            """;
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "deco-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
