using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Builds a <see cref="PartnerPortalClient"/> with the silent DPAPI auth cache
/// (plus headless profile refresh) and <see cref="PartnerAuthHttpHandler"/> wired in.
/// </summary>
public static class PartnerPortalClientFactory
{
    public static PartnerPortalClient CreateForApp(
        string appId,
        int refreshTimeoutSec = PartnerAuthRefresh.DefaultTimeoutSec,
        HttpMessageHandler? innerHandler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        return Create(RefreshingPartnerAuthProvider.ForApp(appId, refreshTimeoutSec), innerHandler);
    }

    public static PartnerPortalClient Create(
        IPartnerAuthProvider authProvider,
        HttpMessageHandler? innerHandler = null,
        string baseUrl = PartnerPortalClient.DefaultBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(authProvider);

        var authHandler = new PartnerAuthHttpHandler(authProvider)
        {
            InnerHandler = innerHandler ?? new SocketsHttpHandler(),
        };
        var http = new HttpClient(authHandler)
        {
            // Allow multi-megabyte xfus block uploads without tripping the per-request timeout.
            Timeout = TimeSpan.FromMinutes(10),
        };
        try
        {
            return new PartnerPortalClient(http, baseUrl);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }
}
