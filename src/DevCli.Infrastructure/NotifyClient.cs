using System.Text;
using System.Text.Json;
using DevCli.Core;

namespace DevCli.Infrastructure;

public interface INotifyClient
{
    Task SendAsync(NotifyMessage.Request request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Free, unauthenticated push-notification client for <c>ntfy.sh</c> (and
/// Discord/Slack-compatible webhook URLs).
/// </summary>
public sealed class NotifyClient : INotifyClient
{
    private readonly HttpClient _http;

    public NotifyClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task SendAsync(NotifyMessage.Request request, CancellationToken cancellationToken = default)
    {
        string endpoint = NotifyMessage.ResolveEndpoint(request.Target);
        using var msg = new HttpRequestMessage(HttpMethod.Post, endpoint);

        if (NotifyMessage.IsDiscordWebhook(endpoint))
        {
            string payload = JsonSerializer.Serialize(new
            {
                content = $"**{request.Title}**\n{request.Message}",
            });
            msg.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        }
        else
        {
            msg.Content = new StringContent(request.Message, Encoding.UTF8, "text/plain");
            if (!string.IsNullOrWhiteSpace(request.Title))
            {
                msg.Headers.TryAddWithoutValidation("Title", request.Title);
            }

            if (!string.IsNullOrWhiteSpace(request.Priority))
            {
                msg.Headers.TryAddWithoutValidation("Priority", request.Priority);
            }

            if (!string.IsNullOrWhiteSpace(request.Tags))
            {
                msg.Headers.TryAddWithoutValidation("Tags", request.Tags);
            }

            if (!string.IsNullOrWhiteSpace(request.ClickUrl))
            {
                msg.Headers.TryAddWithoutValidation("Click", request.ClickUrl);
            }
        }

        using HttpResponseMessage resp = await _http.SendAsync(msg, cancellationToken).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
    }
}
