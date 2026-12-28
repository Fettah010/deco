using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Windows DPAPI CurrentUser-encrypted token/session cache for headless
/// Partner Center HTTP calls. Fails fast (&lt;1s, exit code 2) when missing
/// or expired instead of popping unexpected browser tabs.
/// </summary>
public sealed class DpapiPartnerAuthCache : IPartnerAuthProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly Func<DateTimeOffset> _utcNow;

    public DpapiPartnerAuthCache(string cachePath, Func<DateTimeOffset>? utcNow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);
        CachePath = cachePath;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public static DpapiPartnerAuthCache ForApp(string appId, Func<DateTimeOffset>? utcNow = null) =>
        new(CliPaths.DefaultPartnerAuthCachePath(appId), utcNow);

    public string CachePath { get; }

    public Task<PartnerAuthState> GetStatusAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(CachePath))
        {
            return Task.FromResult(Unauthenticated());
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new DecoException(
                "The DPAPI partner auth cache requires Windows.",
                "windows-only",
                ExitCodes.UsageOrAuthNeeded);
        }

        PartnerAuthSecretPayload? payload = TryReadWindows();
        if (payload is null)
        {
            return Task.FromResult(Unauthenticated());
        }

        var state = new PartnerAuthState(
            IsAuthenticated: true,
            Method: payload.Method,
            AccountLabel: payload.AccountLabel,
            TenantId: payload.TenantId,
            ExpiresAtUtc: payload.ExpiresAtUtc,
            CachePath: CachePath);

        if (state.IsExpired(_utcNow()))
        {
            state = state with { IsAuthenticated = false };
        }

        return Task.FromResult(state);
    }

    public async Task<PartnerAuthSecretPayload> AcquireSilentAsync(
        bool allowInteractiveAuth = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw new DecoException(
                "The DPAPI partner auth cache requires Windows.",
                "windows-only",
                ExitCodes.UsageOrAuthNeeded);
        }

        PartnerAuthSecretPayload? payload = File.Exists(CachePath) ? TryReadWindows() : null;
        if (payload is null)
        {
            throw CreateMissingOrExpiredException(allowInteractiveAuth, "not cached");
        }

        var state = new PartnerAuthState(
            IsAuthenticated: true,
            Method: payload.Method,
            AccountLabel: payload.AccountLabel,
            TenantId: payload.TenantId,
            ExpiresAtUtc: payload.ExpiresAtUtc,
            CachePath: CachePath);

        if (!state.IsUsable(_utcNow()))
        {
            await Task.CompletedTask.ConfigureAwait(false);
            throw CreateMissingOrExpiredException(allowInteractiveAuth, "expired");
        }

        return payload;
    }

    public Task SaveAsync(PartnerAuthSecretPayload payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(payload);
        if (!OperatingSystem.IsWindows())
        {
            throw new DecoException(
                "The DPAPI partner auth cache requires Windows.",
                "windows-only",
                ExitCodes.UsageOrAuthNeeded);
        }

        WriteWindows(payload);
        return Task.CompletedTask;
    }

    public Task LogoutAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (File.Exists(CachePath))
        {
            File.Delete(CachePath);
        }

        return Task.CompletedTask;
    }

    private PartnerAuthState Unauthenticated() =>
        new(false, PartnerAuthMethod.None, string.Empty, string.Empty, null, CachePath);

    private static DecoException CreateMissingOrExpiredException(bool allowInteractiveAuth, string reasonState)
    {
        if (!allowInteractiveAuth)
        {
            return new DecoException(
                $"Headless Partner Center auth is {reasonState}. Run `deco store portal-auth` interactively to cache a session.",
                "partner-auth-expired",
                ExitCodes.UsageOrAuthNeeded);
        }

        return new DecoException(
            $"Headless Partner Center auth is {reasonState}; interactive silent-token bootstrap is not wired until Phase 1/2 endpoint capture completes.",
            "partner-auth-expired",
            ExitCodes.UsageOrAuthNeeded);
    }

    [SupportedOSPlatform("windows")]
    private PartnerAuthSecretPayload? TryReadWindows()
    {
        try
        {
            byte[] encrypted = File.ReadAllBytes(CachePath);
            byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            try
            {
                return JsonSerializer.Deserialize<PartnerAuthSecretPayload>(plain, JsonOptions);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            throw new DecoException(
                "Cached Partner Center auth could not be decrypted or parsed. Run `deco store portal-auth --logout` then re-authenticate.",
                "partner-auth-expired",
                ExitCodes.UsageOrAuthNeeded);
        }
    }

    [SupportedOSPlatform("windows")]
    private void WriteWindows(PartnerAuthSecretPayload payload)
    {
        string? dir = Path.GetDirectoryName(CachePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        try
        {
            byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(CachePath, encrypted);
        }
        finally
        {
            Array.Clear(plain, 0, plain.Length);
        }
    }
}
