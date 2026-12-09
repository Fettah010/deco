using System.Text.Json;

namespace DevCli.Core;

/// <summary>
/// Pure LanguageTool v2 request/response helpers for checking Store listing
/// grammar and spelling across locales.
/// </summary>
public static class ListingGrammarCheck
{
    public sealed record GrammarIssue(
        string Locale,
        string Field,
        string Message,
        string ContextText,
        string RuleId,
        List<string> Replacements);

    public static string MapLanguageCode(string localeTag)
    {
        if (string.IsNullOrWhiteSpace(localeTag))
        {
            return "auto";
        }

        string t = localeTag.Trim();
        return t.ToLowerInvariant() switch
        {
            "es-es" or "es-mx" or "es-419" => "es",
            "fr-fr" or "fr-ca" => "fr",
            "it-it" => "it",
            "nl-nl" => "nl",
            "pl-pl" => "pl",
            _ => t,
        };
    }

    public static Dictionary<string, string> BuildFormParameters(string text, string localeTag) => new()
    {
        ["text"] = text,
        ["language"] = MapLanguageCode(localeTag),
    };

    public static List<GrammarIssue> ParseResponse(string json, string locale, string field)
    {
        var issues = new List<GrammarIssue>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return issues;
        }

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("matches", out var matches) || matches.ValueKind != JsonValueKind.Array)
        {
            return issues;
        }

        foreach (JsonElement m in matches.EnumerateArray())
        {
            string message = m.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String
                ? msgEl.GetString() ?? string.Empty
                : string.Empty;

            string contextText = string.Empty;
            if (m.TryGetProperty("context", out var ctx) && ctx.ValueKind == JsonValueKind.Object
                && ctx.TryGetProperty("text", out var ctxText) && ctxText.ValueKind == JsonValueKind.String)
            {
                contextText = ctxText.GetString() ?? string.Empty;
            }

            string ruleId = string.Empty;
            if (m.TryGetProperty("rule", out var rule) && rule.ValueKind == JsonValueKind.Object
                && rule.TryGetProperty("id", out var ruleIdEl) && ruleIdEl.ValueKind == JsonValueKind.String)
            {
                ruleId = ruleIdEl.GetString() ?? string.Empty;
            }

            var replacements = new List<string>();
            if (m.TryGetProperty("replacements", out var reps) && reps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement r in reps.EnumerateArray().Take(3))
                {
                    if (r.TryGetProperty("value", out var val) && val.ValueKind == JsonValueKind.String)
                    {
                        string? s = val.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                        {
                            replacements.Add(s);
                        }
                    }
                }
            }

            issues.Add(new GrammarIssue(locale, field, message, contextText, ruleId, replacements));
        }

        return issues;
    }
}
