using System.Text;

namespace DevCli.Tui.Commands;

/// <summary>
/// Splits a typed command line into tokens the way the CLI expects them:
/// whitespace-separated, double quotes group spaces, and a backslash escapes the
/// next character inside quotes. Never routed through a shell.
/// </summary>
public static class CommandLineTokenizer
{
    public static bool TryTokenize(string input, out IReadOnlyList<string> tokens, out string error)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;
        bool hasToken = false;
        string text = input ?? string.Empty;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                // Only \" and \\ are escapes, so Windows paths keep their backslashes.
                if (c == '\\' && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\\'))
                {
                    current.Append(text[++i]);
                    hasToken = true;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = false;
                    continue;
                }

                current.Append(c);
                hasToken = true;
                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
                hasToken = true;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (hasToken)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }

                continue;
            }

            current.Append(c);
            hasToken = true;
        }

        if (inQuotes)
        {
            tokens = [];
            error = "Unterminated quote — close the \"…\" text before running.";
            return false;
        }

        if (hasToken)
        {
            result.Add(current.ToString());
        }

        tokens = result;
        error = string.Empty;
        return true;
    }

    /// <summary>Quotes a token for display/round-trip when it contains spaces or quotes.</summary>
    public static string FormatToken(string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return "\"\"";
        }

        bool needsQuotes = token.Any(char.IsWhiteSpace) || token.Contains('"', StringComparison.Ordinal);
        if (!needsQuotes)
        {
            return token;
        }

        return "\"" + token.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
