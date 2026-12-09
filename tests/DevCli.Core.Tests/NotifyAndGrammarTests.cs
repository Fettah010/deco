using DevCli.Core;

namespace DevCli.Core.Tests;

public sealed class NotifyAndGrammarTests
{
    [Theory]
    [InlineData("my-topic", "https://ntfy.sh/my-topic")]
    [InlineData("https://ntfy.example.com/alerts", "https://ntfy.example.com/alerts")]
    [InlineData("https://discord.com/api/webhooks/123/abc", "https://discord.com/api/webhooks/123/abc")]
    public void NotifyMessage_ResolveEndpoint_HandlesTopicsAndUrls(string input, string expected)
    {
        Assert.Equal(expected, NotifyMessage.ResolveEndpoint(input));
    }

    [Fact]
    public void NotifyMessage_RedactTarget_HidesSecretMiddle()
    {
        Assert.Equal("(none)", NotifyMessage.RedactTarget(""));
        Assert.Equal("***", NotifyMessage.RedactTarget("short"));
        Assert.Equal("my-t***ic", NotifyMessage.RedactTarget("my-topic"));
    }

    [Theory]
    [InlineData("en-US", "en-US")]
    [InlineData("es-ES", "es")]
    [InlineData("fr-FR", "fr")]
    [InlineData("", "auto")]
    public void ListingGrammarCheck_MapLanguageCode_MapsLocales(string locale, string expected)
    {
        Assert.Equal(expected, ListingGrammarCheck.MapLanguageCode(locale));
    }

    [Fact]
    public void ListingGrammarCheck_ParseResponse_ExtractsMatchesAndReplacements()
    {
        const string json = """
            {
              "matches": [
                {
                  "message": "Possible spelling mistake found.",
                  "context": { "text": "Fast local PDF editer" },
                  "rule": { "id": "MORFOLOGIK_RULE_EN_US" },
                  "replacements": [
                    { "value": "editor" },
                    { "value": "edited" }
                  ]
                }
              ]
            }
            """;

        var issues = ListingGrammarCheck.ParseResponse(json, "en-US", "shortDescription");
        Assert.Single(issues);
        Assert.Equal("en-US", issues[0].Locale);
        Assert.Equal("shortDescription", issues[0].Field);
        Assert.Equal("MORFOLOGIK_RULE_EN_US", issues[0].RuleId);
        Assert.Equal(["editor", "edited"], issues[0].Replacements);
    }
}
