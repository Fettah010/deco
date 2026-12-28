using DevCli.Core;

namespace DevCli.Core.Tests;

public sealed class PartnerPortalModelsTests
{
    [Fact]
    public void PortalVsApiBoundary_ThrowsSplitBrain_WhenPublicApiWritesPortalDraft()
    {
        var ex = Assert.Throws<DecoException>(() =>
            PortalVsApiBoundary.EnsureNotSplitBrain(
                PartnerApiSurface.PortalInternalDraft,
                PartnerApiSurface.PublicDevCenterApi));

        Assert.Equal("portal-api-split-brain", ex.Reason);
    }

    [Theory]
    [InlineData(PartnerApiSurface.PortalInternalDraft, PartnerApiSurface.PortalInternalDraft)]
    [InlineData(PartnerApiSurface.PublicDevCenterApi, PartnerApiSurface.PublicDevCenterApi)]
    [InlineData(PartnerApiSurface.PublicDevCenterApi, PartnerApiSurface.PortalInternalDraft)]
    public void PortalVsApiBoundary_AllowsConsistentTransitions(
        PartnerApiSurface draftSurface, PartnerApiSurface requested)
    {
        var ex = Record.Exception(() =>
            PortalVsApiBoundary.EnsureNotSplitBrain(draftSurface, requested));
        Assert.Null(ex);
    }

    [Fact]
    public void PartnerAuthState_RespectsExpirySafetySkew()
    {
        var now = new DateTimeOffset(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
        var validState = new PartnerAuthState(
            true, PartnerAuthMethod.MsalSilent, "dev@example.com", "tenant-1", now.AddMinutes(10), "cache.dat");
        var expiringSoon = validState with { ExpiresAtUtc = now.AddMinutes(1) };
        var unauthenticated = validState with { IsAuthenticated = false };

        Assert.False(validState.IsExpired(now));
        Assert.True(validState.IsUsable(now));

        Assert.True(expiringSoon.IsExpired(now));
        Assert.False(expiringSoon.IsUsable(now));

        Assert.False(unauthenticated.IsUsable(now));
    }

    [Fact]
    public void PartnerSecretRedactor_ScrubsBearerCookiesSasAndJsonSecrets()
    {
        const string raw = """
            Authorization: Bearer eyJhbGciOiJSUzI1NiJ9.secret-payload.sig123
            Cookie: .AspNetCore.Cookies=topsecretcookievalue; other=1
            https://example.blob.core.windows.net/shots/01.png?sv=2023-01-01&se=2026-12-28&sp=rw&sig=abc%2B123%3D
            {"access_token":"tok_abc","refresh_token":"ref_xyz","client_secret":"sec_999","name":"Formixa"}
            """;

        string scrubbed = PartnerSecretRedactor.Redact(raw);

        Assert.DoesNotContain("eyJhbGciOiJSUzI1NiJ9", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecretcookievalue", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("abc%2B123%3D", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("tok_abc", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("ref_xyz", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("sec_999", scrubbed, StringComparison.Ordinal);
        Assert.Contains("Formixa", scrubbed, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", scrubbed, StringComparison.Ordinal);
    }
}
