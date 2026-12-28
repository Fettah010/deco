using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DevCli.Core;
using DevCli.Infrastructure.PartnerPortal;

namespace DevCli.Infrastructure.Tests;

public sealed class PartnerPortalInfrastructureTests : IDisposable
{
    private readonly string _tmp;

    public PartnerPortalInfrastructureTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-partner-infra-" + Guid.NewGuid().ToString("N"));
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
    public async Task DpapiPartnerAuthCache_RoundTripsAndExpiresCleanlyOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        DateTimeOffset now = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
        string cachePath = Path.Combine(_tmp, "partner-auth.dat");
        var cache = new DpapiPartnerAuthCache(cachePath, () => now);

        PartnerAuthState empty = await cache.GetStatusAsync();
        Assert.False(empty.IsAuthenticated);
        Assert.Equal(PartnerAuthMethod.None, empty.Method);

        var payload = new PartnerAuthSecretPayload(
            PartnerAuthMethod.MsalSilent,
            "morgan@example.com",
            "tenant-123",
            now.AddMinutes(30),
            "access-secret-1",
            "refresh-secret-1");
        await cache.SaveAsync(payload);

        // Stored bytes must not contain plaintext token.
        string rawStored = Encoding.UTF8.GetString(File.ReadAllBytes(cachePath));
        Assert.DoesNotContain("access-secret-1", rawStored, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh-secret-1", rawStored, StringComparison.Ordinal);

        PartnerAuthState active = await cache.GetStatusAsync();
        Assert.True(active.IsUsable(now));
        Assert.Equal("morgan@example.com", active.AccountLabel);

        PartnerAuthSecretPayload acquired = await cache.AcquireSilentAsync(allowInteractiveAuth: false);
        Assert.Equal("access-secret-1", acquired.AccessToken);

        // Simulate time advancing past expiry (within 2-minute safety skew).
        now = now.AddMinutes(29);
        var expiredEx = await Assert.ThrowsAsync<DecoException>(() =>
            cache.AcquireSilentAsync(allowInteractiveAuth: false));
        Assert.Equal("partner-auth-expired", expiredEx.Reason);
        Assert.Equal(ExitCodes.UsageOrAuthNeeded, expiredEx.ExitCode);

        await cache.LogoutAsync();
        Assert.False(File.Exists(cachePath));
    }

    [Fact]
    public async Task PartnerHttpResilience_RetriesRateLimitAndScrubsDriftErrors()
    {
        int calls = 0;
        using var handler = new StubHandler(_ =>
        {
            calls++;
            if (calls == 1)
            {
                var retry = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                retry.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return retry;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(
                    "{\"error\":\"missing\",\"access_token\":\"secret123\",\"sig\":\"sassecret\"}",
                    Encoding.UTF8,
                    "application/json"),
            };
        });
        using var http = new HttpClient(handler);

        var ex = await Assert.ThrowsAsync<DecoException>(() =>
            PartnerHttpResilience.SendWithRetryAsync(
                http,
                () => new HttpRequestMessage(HttpMethod.Get, "https://partner.microsoft.com/api/draft"),
                delay: (_, _) => Task.CompletedTask));

        Assert.Equal(2, calls);
        Assert.Equal("partner-api-drift", ex.Reason);
        Assert.DoesNotContain("secret123", ex.Message, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PartnerBlobUploader_SendsBlockBlobHeaderAndScrubsSasUrlOnFailure()
    {
        string shotPath = Path.Combine(_tmp, "01-home.png");
        await File.WriteAllBytesAsync(shotPath, [1, 2, 3, 4]);

        string? capturedBlobType = null;
        using var okHandler = new StubHandler(req =>
        {
            capturedBlobType = req.Headers.TryGetValues("x-ms-blob-type", out var vals) ? vals.FirstOrDefault() : null;
            return new HttpResponseMessage(HttpStatusCode.Created);
        });
        using var okHttp = new HttpClient(okHandler);
        var okUploader = new PartnerBlobUploader(okHttp);
        await okUploader.UploadFileAsync(
            "https://account.blob.core.windows.net/shots/01.png?sv=2023&sig=topsecret",
            shotPath,
            "image/png");
        Assert.Equal("BlockBlob", capturedBlobType);

        using var failHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("bad blob"),
        });
        using var failHttp = new HttpClient(failHandler);
        var failUploader = new PartnerBlobUploader(failHttp);
        var ex = await Assert.ThrowsAsync<DecoException>(() =>
            failUploader.UploadFileAsync(
                "https://account.blob.core.windows.net/shots/01.png?sv=2023&sig=topsecret",
                shotPath,
                "image/png",
                delay: (_, _) => Task.CompletedTask));

        Assert.DoesNotContain("topsecret", ex.Message, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PartnerAuthHttpHandler_AttachesBearerCookiesAndCsrfHeadersFromProvider()
    {
        DateTimeOffset now = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
        var provider = new DpapiPartnerAuthCache(Path.Combine(_tmp, "handler-auth.dat"), () => now);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await provider.SaveAsync(new PartnerAuthSecretPayload(
            PartnerAuthMethod.Hybrid,
            "morgan@example.com",
            "t1",
            now.AddMinutes(30),
            "jwt-tok-1",
            null,
            new Dictionary<string, string> { ["sid"] = "cookie-val-1" },
            "xsrf-tok-1"));

        string? authHeader = null;
        string? cookieHeader = null;
        string? csrfHeader = null;

        var inner = new StubHandler(req =>
        {
            authHeader = req.Headers.Authorization?.ToString();
            cookieHeader = req.Headers.TryGetValues("Cookie", out var c) ? c.FirstOrDefault() : null;
            csrfHeader = req.Headers.TryGetValues("RequestVerificationToken", out var x) ? x.FirstOrDefault() : null;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var authHandler = new PartnerAuthHttpHandler(provider) { InnerHandler = inner };
        using var http = new HttpClient(authHandler);
        using HttpResponseMessage resp = await http.GetAsync("https://partner.microsoft.com/api/test");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("Bearer jwt-tok-1", authHeader);
        Assert.Equal("sid=cookie-val-1", cookieHeader);
        Assert.Equal("xsrf-tok-1", csrfHeader);
    }

    [Fact]
    public void PartnerAuthSession_BuildsNonExpiringCookieSessionWithJwtAccount()
    {
        string appJwt = FakeJwt("{\"exp\":1798390800}");
        string apiJwt = FakeJwt("{\"exp\":1798389000,\"upn\":\"morgan@example.com\"}");
        string contextJson = $$"""
            {"msGraphToken":"x","partnerCenterAppToken":"{{appJwt}}","partnerApiToken":"{{apiJwt}}","armToken":"y"}
            """;

        PartnerAuthSecretPayload payload = PartnerAuthSession.PayloadFromLogin(
            new Dictionary<string, string>
            {
                [".AspNetCore.Cookies"] = "session-cookie",
                ["SellerId"] = "12345",
                ["Empty"] = string.Empty,
            },
            contextJson);

        Assert.Equal(PartnerAuthMethod.SessionCookies, payload.Method);
        Assert.Null(payload.AccessToken);
        Assert.Equal("morgan@example.com", payload.AccountLabel);
        // Short-lived AuthContext bearer JWTs must not expire the cookie session.
        Assert.Null(payload.ExpiresAtUtc);
        Assert.NotNull(payload.Cookies);
        Assert.Equal("session-cookie", payload.Cookies![".AspNetCore.Cookies"]);
        Assert.Equal("12345", payload.Cookies["SellerId"]);
        Assert.False(payload.Cookies.ContainsKey("Empty"));
    }

    [Fact]
    public void PartnerAuthSession_ToleratesMissingAuthContextAndEmptyCookies()
    {
        PartnerAuthSecretPayload payload = PartnerAuthSession.PayloadFromLogin(null, "not-json");

        Assert.Equal(PartnerAuthMethod.SessionCookies, payload.Method);
        Assert.Null(payload.Cookies);
        Assert.Null(payload.ExpiresAtUtc);
        Assert.Equal(string.Empty, payload.AccountLabel);
    }

    [Fact]
    public async Task RefreshingPartnerAuthProvider_RefreshesOnceOnExpiredCacheAndSavesPayload()
    {
        var storage = new MemoryAuthProvider();
        int refreshCalls = 0;
        var provider = new RefreshingPartnerAuthProvider(storage, async ct =>
        {
            Interlocked.Increment(ref refreshCalls);
            await Task.Delay(40, ct);
            return SessionPayload("fresh-cookie");
        });

        PartnerAuthSecretPayload[] results = await Task.WhenAll(
            provider.AcquireSilentAsync(),
            provider.AcquireSilentAsync());

        Assert.Equal(1, refreshCalls);
        Assert.All(results, p => Assert.Equal("fresh-cookie", p.Cookies!["session"]));
        Assert.NotNull(storage.Saved);
        Assert.Equal("fresh-cookie", storage.Saved!.Cookies!["session"]);
    }

    [Fact]
    public async Task RefreshingPartnerAuthProvider_PropagatesExpiredWhenRefreshUnavailable()
    {
        var storage = new MemoryAuthProvider();
        var provider = new RefreshingPartnerAuthProvider(storage, _ => Task.FromResult<PartnerAuthSecretPayload?>(null));

        var ex = await Assert.ThrowsAsync<DecoException>(() => provider.AcquireSilentAsync());
        Assert.Equal("partner-auth-expired", ex.Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartnerAuthHttpHandler_RefreshesAndRetriesOnceOnRejectedSession(bool htmlLoginPage)
    {
        var provider = new RefreshableMemoryProvider(SessionPayload("old-cookie"), SessionPayload("new-cookie"));
        var inner = new StubHandler(req =>
        {
            string cookie = req.Headers.TryGetValues("Cookie", out var vals) ? vals.FirstOrDefault() ?? string.Empty : string.Empty;
            if (cookie.Contains("session=old-cookie", StringComparison.Ordinal))
            {
                if (htmlLoginPage)
                {
                    var loginHtml = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<html>sign in</html>", Encoding.UTF8, "text/html"),
                    };
                    return loginHtml;
                }

                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            };
        });

        using var authHandler = new PartnerAuthHttpHandler(provider) { InnerHandler = inner };
        using var http = new HttpClient(authHandler);
        using HttpResponseMessage resp = await http.PostAsync(
            "https://partner.microsoft.com/dashboard/product/api/products/1/submissions/2/invoke?linkRel=update",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(1, provider.RefreshCalls);
        Assert.Equal(2, provider.AcquireCalls);
        Assert.Equal("{\"ok\":true}", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PartnerAuthHttpHandler_BypassesAuthAndSnapshotForCrossOriginUploadHosts()
    {
        var provider = new RefreshableMemoryProvider(SessionPayload("old-cookie"), SessionPayload("new-cookie"));
        string? cookieHeader = null;
        byte[]? receivedBlobBody = null;
        var inner = new StubHandler(req =>
        {
            cookieHeader = req.Headers.TryGetValues("Cookie", out var vals) ? vals.FirstOrDefault() : null;
            if (req.RequestUri!.Host == "blob.example.invalid")
            {
                receivedBlobBody = req.Content?.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            }

            return new HttpResponseMessage(HttpStatusCode.Created);
        });

        using var authHandler = new PartnerAuthHttpHandler(provider) { InnerHandler = inner };
        using var http = new HttpClient(authHandler);
        using HttpResponseMessage initResp = await http.PostAsync(
            "https://upload.xboxlive.com/api/v2/assets/abc/initialize",
            new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"));
        using HttpResponseMessage blobResp = await http.PutAsync(
            "https://blob.example.invalid/asset?comp=block&blockid=AAA%3D",
            new ByteArrayContent([1, 2, 3]));

        Assert.Equal(HttpStatusCode.Created, initResp.StatusCode);
        Assert.Equal(HttpStatusCode.Created, blobResp.StatusCode);
        Assert.Equal(0, provider.AcquireCalls);
        Assert.Equal(0, provider.RefreshCalls);
        Assert.Null(cookieHeader);
        Assert.Equal(new byte[] { 1, 2, 3 }, receivedBlobBody);
    }

    private static PartnerAuthSecretPayload SessionPayload(string cookieValue) =>
        new(
            PartnerAuthMethod.SessionCookies,
            "morgan@example.com",
            string.Empty,
            null,
            null,
            null,
            new Dictionary<string, string> { ["session"] = cookieValue });

    private class MemoryAuthProvider : IPartnerAuthProvider
    {
        public PartnerAuthSecretPayload? Saved { get; protected set; }

        public string CachePath => "(memory)";

        public Task<PartnerAuthState> GetStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new PartnerAuthState(Saved is not null, PartnerAuthMethod.SessionCookies, "", "", null, CachePath));

        public virtual Task<PartnerAuthSecretPayload> AcquireSilentAsync(bool allowInteractiveAuth = false, CancellationToken ct = default)
        {
            if (Saved is null)
            {
                throw new DecoException("expired", "partner-auth-expired", ExitCodes.UsageOrAuthNeeded);
            }

            return Task.FromResult(Saved);
        }

        public Task SaveAsync(PartnerAuthSecretPayload payload, CancellationToken ct = default)
        {
            Saved = payload;
            return Task.CompletedTask;
        }

        public Task LogoutAsync(CancellationToken ct = default)
        {
            Saved = null;
            return Task.CompletedTask;
        }
    }

    private sealed class RefreshableMemoryProvider : MemoryAuthProvider, IRefreshablePartnerAuthProvider
    {
        private readonly PartnerAuthSecretPayload _fresh;
        private PartnerAuthSecretPayload _current;

        public RefreshableMemoryProvider(PartnerAuthSecretPayload initial, PartnerAuthSecretPayload fresh)
        {
            _current = initial;
            _fresh = fresh;
            Saved = initial;
        }

        public int AcquireCalls { get; private set; }

        public int RefreshCalls { get; private set; }

        public override Task<PartnerAuthSecretPayload> AcquireSilentAsync(bool allowInteractiveAuth = false, CancellationToken ct = default)
        {
            AcquireCalls++;
            return Task.FromResult(_current);
        }

        public Task<bool> TryRefreshAsync(CancellationToken ct = default)
        {
            RefreshCalls++;
            _current = _fresh;
            Saved = _fresh;
            return Task.FromResult(true);
        }
    }

    private static string FakeJwt(string payloadJson)
    {
        static string B64Url(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64Url("{\"alg\":\"none\"}")}.{B64Url(payloadJson)}.sig";
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
