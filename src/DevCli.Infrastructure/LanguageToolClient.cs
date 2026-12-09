using DevCli.Core;

namespace DevCli.Infrastructure;

public interface ILanguageToolClient
{
    Task<List<ListingGrammarCheck.GrammarIssue>> CheckTextAsync(
        string text,
        string localeTag,
        string field,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Free LanguageTool public API (<c>api.languagetool.org/v2/check</c>) client
/// for Store listing grammar and spellcheck verification.
/// </summary>
public sealed class LanguageToolClient : ILanguageToolClient
{
    private readonly HttpClient _http;
    private readonly string _endpoint;

    public LanguageToolClient(
        HttpClient? httpClient = null,
        string endpoint = "https://api.languagetool.org/v2/check")
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _endpoint = endpoint;
    }

    public async Task<List<ListingGrammarCheck.GrammarIssue>> CheckTextAsync(
        string text,
        string localeTag,
        string field,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        using var content = new FormUrlEncodedContent(ListingGrammarCheck.BuildFormParameters(text, localeTag));
        using HttpResponseMessage resp = await _http.PostAsync(_endpoint, content, cancellationToken).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        string json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ListingGrammarCheck.ParseResponse(json, localeTag, field);
    }
}
