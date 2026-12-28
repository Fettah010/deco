using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// DPAPI-encrypted secret payload persisted at rest for silent Partner Center API
/// requests. Never returned directly by `--status` or printed to logs.
/// </summary>
public sealed record PartnerAuthSecretPayload(
    PartnerAuthMethod Method,
    string AccountLabel,
    string TenantId,
    DateTimeOffset? ExpiresAtUtc,
    string? AccessToken,
    string? RefreshToken,
    Dictionary<string, string>? Cookies = null,
    string? CsrfToken = null);

/// <summary>
/// Silent Partner Center authentication provider backed by DPAPI-encrypted storage.
/// Never opens a browser window inside `AcquireSilentAsync` unless interactive login is
/// explicitly permitted by caller/terminal.
/// </summary>
public interface IPartnerAuthProvider
{
    string CachePath { get; }

    Task<PartnerAuthState> GetStatusAsync(CancellationToken ct = default);

    Task<PartnerAuthSecretPayload> AcquireSilentAsync(
        bool allowInteractiveAuth = false,
        CancellationToken ct = default);

    Task SaveAsync(PartnerAuthSecretPayload payload, CancellationToken ct = default);

    Task LogoutAsync(CancellationToken ct = default);
}

/// <summary>
/// Optional capability for providers that can transparently renew an expired or
/// server-rejected session from the persistent browser profile (headless, no popup).
/// </summary>
public interface IRefreshablePartnerAuthProvider
{
    Task<bool> TryRefreshAsync(CancellationToken ct = default);
}
