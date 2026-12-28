using System.Net;
using System.Net.Http.Headers;
using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// HTTP <see cref="DelegatingHandler"/> that attaches silent auth material from
/// <see cref="IPartnerAuthProvider"/> per request without storing plaintext secrets
/// globally on shared <see cref="HttpClient.DefaultRequestHeaders"/>.
/// When the provider supports <see cref="IRefreshablePartnerAuthProvider"/>, a
/// rejected/expired session (401/403 or a login-page HTML redirect) triggers one
/// transparent headless refresh and request retry, avoiding manual re-auth.
/// </summary>
public sealed class PartnerAuthHttpHandler : DelegatingHandler
{
    private const string PartnerCenterHost = "partner.microsoft.com";

    private readonly IPartnerAuthProvider _authProvider;
    private readonly bool _allowInteractiveAuth;
    private readonly string _csrfHeaderName;

    public PartnerAuthHttpHandler(
        IPartnerAuthProvider authProvider,
        bool allowInteractiveAuth = false,
        string csrfHeaderName = "RequestVerificationToken")
    {
        ArgumentNullException.ThrowIfNull(authProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(csrfHeaderName);
        _authProvider = authProvider;
        _allowInteractiveAuth = allowInteractiveAuth;
        _csrfHeaderName = csrfHeaderName;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsPartnerCenterHost(request.RequestUri))
        {
            // Cross-origin upload endpoints (upload.xboxlive.com, Azure Blob SAS) must
            // never receive Partner Center cookies, and streaming uploads must not be
            // buffered into memory for request snapshots.
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        byte[]? contentBytes = null;
        if (request.Content is not null)
        {
            contentBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }

        RequestSnapshot snapshot = new(
            request.Method,
            request.RequestUri,
            request.Version,
            request.Headers.ToList(),
            request.Content?.Headers.ToList() ?? [],
            contentBytes);

        PartnerAuthSecretPayload payload = await _authProvider
            .AcquireSilentAsync(_allowInteractiveAuth, cancellationToken)
            .ConfigureAwait(false);
        ApplyAuth(request, payload);

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!IsSessionRejected(response) || _authProvider is not IRefreshablePartnerAuthProvider refreshable)
        {
            return response;
        }

        bool refreshed = await refreshable.TryRefreshAsync(cancellationToken).ConfigureAwait(false);
        if (!refreshed)
        {
            return response;
        }

        response.Dispose();
        PartnerAuthSecretPayload fresh = await _authProvider
            .AcquireSilentAsync(_allowInteractiveAuth, cancellationToken)
            .ConfigureAwait(false);
        using HttpRequestMessage retry = BuildRequest(snapshot);
        ApplyAuth(retry, fresh);
        return await base.SendAsync(retry, cancellationToken).ConfigureAwait(false);
    }

    private void ApplyAuth(HttpRequestMessage request, PartnerAuthSecretPayload payload)
    {
        if (!string.IsNullOrWhiteSpace(payload.AccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        }

        if (payload.Cookies is { Count: > 0 })
        {
            string cookieHeader = string.Join("; ", payload.Cookies
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Key))
                .Select(kv => $"{kv.Key}={kv.Value}"));
            if (!string.IsNullOrWhiteSpace(cookieHeader))
            {
                request.Headers.Remove("Cookie");
                request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            }
        }

        if (!string.IsNullOrWhiteSpace(payload.CsrfToken))
        {
            request.Headers.Remove(_csrfHeaderName);
            request.Headers.TryAddWithoutValidation(_csrfHeaderName, payload.CsrfToken);
        }
    }

    private static bool IsPartnerCenterHost(Uri? uri) =>
        uri is not null
        && uri.IsAbsoluteUri
        && (string.Equals(uri.Host, PartnerCenterHost, StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("." + PartnerCenterHost, StringComparison.OrdinalIgnoreCase));

    private static bool IsSessionRejected(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return true;
        }

        // Cookie expiry often manifests as a 302 to the sign-in page which
        // HttpClient follows to a 200 text/html login document.
        return response.Content.Headers.ContentType?.MediaType is "text/html";
    }

    private static HttpRequestMessage BuildRequest(RequestSnapshot snapshot)
    {
        var request = new HttpRequestMessage(snapshot.Method, snapshot.RequestUri)
        {
            Version = snapshot.Version,
        };
        foreach (KeyValuePair<string, IEnumerable<string>> header in snapshot.Headers)
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (snapshot.Content is not null)
        {
            var content = new ByteArrayContent(snapshot.Content);
            foreach (KeyValuePair<string, IEnumerable<string>> header in snapshot.ContentHeaders)
            {
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            request.Content = content;
        }

        return request;
    }

    private sealed record RequestSnapshot(
        HttpMethod Method,
        Uri? RequestUri,
        Version Version,
        List<KeyValuePair<string, IEnumerable<string>>> Headers,
        List<KeyValuePair<string, IEnumerable<string>>> ContentHeaders,
        byte[]? Content);
}
