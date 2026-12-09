namespace DevCli.Tui.History;

/// <summary>Outcome options for the history filter, in cycle order.</summary>
public static class TuiHistoryOutcomes
{
    public static readonly string[] All = ["all", "succeeded", "failed", "canceled"];
}

/// <summary>
/// Pure search/filter over recorded runs (spec §6.10): every whitespace-separated
/// query word must appear in the command line, path, project, outcome, summary,
/// or timestamp text, so date fragments like "2026-12" and outcome words like
/// "failed" both work as filters.
/// </summary>
public static class TuiHistoryFilter
{
    public static IReadOnlyList<TuiHistoryEntry> Filter(
        IReadOnlyList<TuiHistoryEntry> entries,
        string? query,
        string? outcome = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        string[] words = (query ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string? wanted = string.IsNullOrWhiteSpace(outcome) ||
                           string.Equals(outcome, "all", StringComparison.OrdinalIgnoreCase)
            ? null
            : outcome.Trim();

        var result = new List<TuiHistoryEntry>();
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            TuiHistoryEntry entry = entries[i];
            if (wanted is not null &&
                !string.Equals(entry.Outcome, wanted, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (words.Length > 0)
            {
                string haystack = string.Join(' ', [
                    entry.CommandLine, entry.CommandPath, entry.ProjectRoot,
                    entry.Outcome, entry.Summary, entry.StartedLocalText,
                ]);
                if (!words.All(w => haystack.Contains(w, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            result.Add(entry);
        }

        return result;
    }
}
