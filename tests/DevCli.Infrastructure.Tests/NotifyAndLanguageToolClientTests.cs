using System.Net;
using System.Text;
using DevCli.Core;
using DevCli.Infrastructure;

namespace DevCli.Infrastructure.Tests;

public sealed class NotifyAndLanguageToolClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
            return respond(request);
        }
    }

    [Fact]
    public async Task NotifyClient_SendsNtfyHeadersAndBody()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = new NotifyClient(new HttpClient(handler));

        await client.SendAsync(new NotifyMessage.Request("deco-alerts", "Cert Complete", "Formixa is live", "high", "rocket"));

        Assert.Equal("https://ntfy.sh/deco-alerts", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Formixa is live", handler.LastBody);
        Assert.Equal("Cert Complete", handler.LastRequest.Headers.GetValues("Title").Single());
        Assert.Equal("high", handler.LastRequest.Headers.GetValues("Priority").Single());
    }

    [Fact]
    public async Task NotifyClient_FormatsDiscordWebhookAsJson()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        var client = new NotifyClient(new HttpClient(handler));

        await client.SendAsync(new NotifyMessage.Request("https://discord.com/api/webhooks/1/abc", "Alert", "Body"));

        Assert.Contains("\"content\":", handler.LastBody);
        Assert.Contains("Alert", handler.LastBody);
    }

    [Fact]
    public async Task LanguageToolClient_ChecksTextAndParsesIssues()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"matches":[{"message":"Typo","context":{"text":"teh app"},"rule":{"id":"R1"},"replacements":[{"value":"the"}]}]}""", Encoding.UTF8, "application/json"),
        });
        var client = new LanguageToolClient(new HttpClient(handler));

        var issues = await client.CheckTextAsync("teh app", "en-US", "description");

        Assert.Single(issues);
        Assert.Equal("the", issues[0].Replacements.Single());
        Assert.Contains("language=en-US", handler.LastBody);
    }
}
