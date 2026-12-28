using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Silent session renewal for headless Partner Center API calls. Reuses the
/// persistent browser profile (already signed in from the last interactive
/// `deco store portal-auth`) in headless mode to re-capture fresh session
/// cookies into the DPAPI cache — no visible browser window and no re-login.
/// </summary>
public static class PartnerAuthRefresh
{
    public const int DefaultTimeoutSec = 20;

    public static async Task<PartnerAuthSecretPayload?> RefreshFromProfileAsync(
        string profileDir,
        int timeoutSec = DefaultTimeoutSec,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileDir);
        if (!Directory.Exists(profileDir) || Directory.GetFileSystemEntries(profileDir).Length == 0)
        {
            return null;
        }

        PortalSession.SessionResult result = await PortalSession.EnsureLoggedInAsync(
            profileDir,
            headed: false,
            timeoutSec: Math.Max(1, timeoutSec),
            log: null,
            ct: ct).ConfigureAwait(false);
        if (!result.LoggedIn || result.Cookies is null || result.Cookies.Count == 0)
        {
            return null;
        }

        return PartnerAuthSession.PayloadFromLogin(result.Cookies, result.AuthContextJson);
    }
}

/// <summary>
/// <see cref="IPartnerAuthProvider"/> decorator: returns the DPAPI-cached session
/// when usable, otherwise silently refreshes from the persistent browser profile
/// (serialized so concurrent requests trigger only one headless refresh).
/// </summary>
public sealed class RefreshingPartnerAuthProvider : IPartnerAuthProvider, IRefreshablePartnerAuthProvider
{
    private readonly IPartnerAuthProvider _storage;
    private readonly Func<CancellationToken, Task<PartnerAuthSecretPayload?>>? _refresh;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    public RefreshingPartnerAuthProvider(
        IPartnerAuthProvider storage,
        Func<CancellationToken, Task<PartnerAuthSecretPayload?>>? refresh)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;
        _refresh = refresh;
    }

    public string CachePath => _storage.CachePath;

    public Task<PartnerAuthState> GetStatusAsync(CancellationToken ct = default) =>
        _storage.GetStatusAsync(ct);

    public async Task<PartnerAuthSecretPayload> AcquireSilentAsync(
        bool allowInteractiveAuth = false,
        CancellationToken ct = default)
    {
        try
        {
            return await _storage.AcquireSilentAsync(allowInteractiveAuth, ct).ConfigureAwait(false);
        }
        catch (DecoException ex) when (ex.Reason == "partner-auth-expired" && _refresh is not null)
        {
            PartnerAuthSecretPayload? refreshed = await TryRefreshCoreAsync(ct).ConfigureAwait(false);
            if (refreshed is not null)
            {
                return refreshed;
            }

            throw;
        }
    }

    public Task SaveAsync(PartnerAuthSecretPayload payload, CancellationToken ct = default) =>
        _storage.SaveAsync(payload, ct);

    public Task LogoutAsync(CancellationToken ct = default) =>
        _storage.LogoutAsync(ct);

    public async Task<bool> TryRefreshAsync(CancellationToken ct = default) =>
        await TryRefreshCoreAsync(ct).ConfigureAwait(false) is not null;

    /// <summary>
    /// Convenience factory for CLI wiring: DPAPI cache for the app plus silent
    /// refresh from that app's persistent portal browser profile.
    /// </summary>
    public static RefreshingPartnerAuthProvider ForApp(string appId, int refreshTimeoutSec = PartnerAuthRefresh.DefaultTimeoutSec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        string profileDir = PortalSession.DefaultProfileDir(appId);
        return new RefreshingPartnerAuthProvider(
            DpapiPartnerAuthCache.ForApp(appId),
            ct => PartnerAuthRefresh.RefreshFromProfileAsync(profileDir, refreshTimeoutSec, ct));
    }

    private async Task<PartnerAuthSecretPayload?> TryRefreshCoreAsync(CancellationToken ct)
    {
        if (_refresh is null)
        {
            return null;
        }

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Another caller may have refreshed while we waited for the gate.
            try
            {
                return await _storage.AcquireSilentAsync(allowInteractiveAuth: false, ct).ConfigureAwait(false);
            }
            catch (DecoException ex) when (ex.Reason == "partner-auth-expired")
            {
                // Cache is still missing/expired — fall through to silent refresh.
            }

            PartnerAuthSecretPayload? refreshed = await _refresh(ct).ConfigureAwait(false);
            if (refreshed is null)
            {
                return null;
            }

            await _storage.SaveAsync(refreshed, ct).ConfigureAwait(false);
            return refreshed;
        }
        finally
        {
            _refreshGate.Release();
        }
    }
}
