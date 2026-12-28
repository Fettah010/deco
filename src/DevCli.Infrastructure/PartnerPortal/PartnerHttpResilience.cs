using System.Net;
using System.Net.Http.Headers;
using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Shared HTTP resilience, Retry-After backoff, schema-drift classification,
/// and secret scrubbing for Partner Center internal REST and Azure Blob calls.
/// </summary>
public static class PartnerHttpResilience
{
    public static async Task<HttpResponseMessage> SendWithRetryAsync(
        HttpClient http,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken ct = default,
        int maxRetries = 3,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        string authFailureReason = "partner-auth-expired",
        int authFailureExitCode = ExitCodes.UsageOrAuthNeeded)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(requestFactory);
        delay ??= Task.Delay;

        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using HttpRequestMessage req = requestFactory();
            HttpResponseMessage resp = await http.SendAsync(req, ct).ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.TooManyRequests
                || resp.StatusCode == HttpStatusCode.BadGateway
                || resp.StatusCode == HttpStatusCode.ServiceUnavailable
                || resp.StatusCode == HttpStatusCode.GatewayTimeout)
            {
                if (attempt >= maxRetries)
                {
                    string reason = resp.StatusCode == HttpStatusCode.TooManyRequests
                        ? "partner-rate-limited"
                        : "partner-api-drift";
                    string rawBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    resp.Dispose();
                    throw new DecoException(
                        $"Partner Center HTTP {(int)resp.StatusCode} after {attempt + 1} attempt(s): {TruncateAndScrub(rawBody)}",
                        reason);
                }

                TimeSpan wait = ResolveRetryDelay(resp.Headers, attempt);
                resp.Dispose();
                await delay(wait, ct).ConfigureAwait(false);
                continue;
            }

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                string rawBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                resp.Dispose();
                throw new DecoException(
                    $"Request rejected credentials (HTTP {(int)resp.StatusCode}): {TruncateAndScrub(rawBody)}",
                    authFailureReason,
                    authFailureExitCode);
            }

            if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.UnprocessableEntity)
            {
                string rawBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                resp.Dispose();
                throw new DecoException(
                    $"Partner Center endpoint drift/rejection (HTTP {(int)resp.StatusCode}): {TruncateAndScrub(rawBody)}",
                    "partner-api-drift");
            }

            return resp;
        }
    }

    public static TimeSpan ResolveRetryDelay(HttpResponseHeaders headers, int attempt)
    {
        if (headers.RetryAfter is { Delta: TimeSpan delta } && delta > TimeSpan.Zero)
        {
            return delta > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : delta;
        }

        if (headers.RetryAfter is { Date: DateTimeOffset date })
        {
            TimeSpan until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.Zero)
            {
                return until > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : until;
            }
        }

        int seconds = Math.Min(30, 1 << Math.Min(4, attempt));
        return TimeSpan.FromSeconds(seconds);
    }

    public static string TruncateAndScrub(string? body, int maxLength = 500)
    {
        string scrubbed = PartnerSecretRedactor.Redact(body).Trim();
        if (scrubbed.Length <= maxLength)
        {
            return scrubbed;
        }

        return scrubbed[..maxLength];
    }
}
