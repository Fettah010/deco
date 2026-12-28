using System.Text.Json;
using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Builds the DPAPI-protected auth payload from an interactive browser login
/// (`deco store portal-auth`). Captured internal SPA XHRs authenticate with the
/// <c>.AspNetCore.Cookies*</c> session cookies; <c>/api/user/AuthContext</c> is
/// read only to derive account metadata (its short-lived bearer JWTs are not
/// used for internal XHRs). Session-cookie payloads carry no fixed expiry so the
/// cached session stays usable until the server rejects it and silent refresh
/// re-captures fresh cookies from the persistent browser profile.
/// </summary>
public static class PartnerAuthSession
{
    public static PartnerAuthSecretPayload PayloadFromLogin(
        IReadOnlyDictionary<string, string>? cookies,
        string? authContextJson)
    {
        var cleanCookies = new Dictionary<string, string>(StringComparer.Ordinal);
        if (cookies is not null)
        {
            foreach ((string name, string value) in cookies)
            {
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrEmpty(value))
                {
                    cleanCookies[name] = value;
                }
            }
        }

        string accountLabel = string.Empty;
        if (!string.IsNullOrWhiteSpace(authContextJson))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(authContextJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (string tokenName in new[] { "partnerCenterAppToken", "partnerApiToken" })
                    {
                        string? jwt = doc.RootElement.TryGetProperty(tokenName, out JsonElement el)
                            && el.ValueKind == JsonValueKind.String
                                ? el.GetString()
                                : null;
                        string? account = ReadAccountClaim(jwt);
                        if (!string.IsNullOrWhiteSpace(account))
                        {
                            accountLabel = account;
                            break;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Token metadata is advisory; the cookies are what internal XHRs need.
            }
        }

        return new PartnerAuthSecretPayload(
            PartnerAuthMethod.SessionCookies,
            accountLabel,
            TenantId: string.Empty,
            ExpiresAtUtc: null,
            AccessToken: null,
            RefreshToken: null,
            Cookies: cleanCookies.Count == 0 ? null : cleanCookies);
    }

    private static string? ReadAccountClaim(string? jwt)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            return null;
        }

        string[] parts = jwt.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            byte[] payload = DecodeBase64Url(parts[1]);
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (string claim in new[] { "upn", "unique_name", "preferred_username", "name" })
            {
                if (root.TryGetProperty(claim, out JsonElement claimEl)
                    && claimEl.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(claimEl.GetString()))
                {
                    return claimEl.GetString();
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            // Malformed token metadata is ignored; cookies still authenticate requests.
        }

        return null;
    }

    private static byte[] DecodeBase64Url(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2:
                padded += "==";
                break;
            case 3:
                padded += "=";
                break;
            case 1:
                throw new FormatException("Invalid base64url segment.");
        }

        return Convert.FromBase64String(padded);
    }
}
