using DevCli.Tui.History;

namespace DevCli.Tui.Tests;

public sealed class TuiHistoryFilterTests
{
    private static TuiHistoryEntry Entry(string command, string outcome, string root, DateTimeOffset started) => new()
    {
        CommandPath = command.Split(' ')[0],
        CommandLine = command,
        Outcome = outcome,
        ProjectRoot = root,
        StartedAt = started,
        EndedAt = started,
        ExitCode = outcome == "succeeded" ? 0 : 1,
    };

    private static readonly DateTimeOffset Morning = new(2026, 12, 8, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Evening = new(2026, 12, 9, 21, 5, 0, TimeSpan.Zero);

    private static List<TuiHistoryEntry> Sample() =>
    [
        Entry("info", "succeeded", "C:\\Code\\Alpha", Morning),
        Entry("store pricing", "failed", "C:\\Code\\Beta", Morning.AddHours(2)),
        Entry("doctor --workflow basic", "succeeded", "C:\\Code\\Alpha", Evening),
        Entry("build msix --validate", "canceled", "C:\\Code\\Gamma", Evening.AddHours(1)),
    ];

    [Fact]
    public void Empty_query_returns_everything_newest_first()
    {
        IReadOnlyList<TuiHistoryEntry> result = TuiHistoryFilter.Filter(Sample(), null);

        Assert.Equal(4, result.Count);
        Assert.Equal("build msix --validate", result[0].CommandLine);
        Assert.Equal("info", result[^1].CommandLine);
    }

    [Fact]
    public void Every_word_must_match_somewhere()
    {
        IReadOnlyList<TuiHistoryEntry> result = TuiHistoryFilter.Filter(Sample(), "alpha doctor");

        Assert.Single(result);
        Assert.Equal("doctor --workflow basic", result[0].CommandLine);
    }

    [Fact]
    public void Date_fragments_match_the_timestamp_text()
    {
        Assert.Equal(2, TuiHistoryFilter.Filter(Sample(), "2026-12-08").Count);

        // Local-time fragment (HH:mm) of the evening doctor run, timezone-proof.
        string eveningTime = Sample()[2].StartedLocalText[11..16];
        Assert.Single(TuiHistoryFilter.Filter(Sample(), $"2026-12-09 {eveningTime}"));
    }

    [Fact]
    public void Outcome_parameter_filters_exactly()
    {
        Assert.Equal(2, TuiHistoryFilter.Filter(Sample(), null, "succeeded").Count);
        Assert.Single(TuiHistoryFilter.Filter(Sample(), null, "failed"));
        Assert.Single(TuiHistoryFilter.Filter(Sample(), "msix", "canceled"));
        Assert.Empty(TuiHistoryFilter.Filter(Sample(), "msix", "succeeded"));
        Assert.Equal(4, TuiHistoryFilter.Filter(Sample(), null, "all").Count);
    }

    [Fact]
    public void Outcome_word_in_the_query_also_matches()
    {
        IReadOnlyList<TuiHistoryEntry> result = TuiHistoryFilter.Filter(Sample(), "pricing failed");

        Assert.Single(result);
        Assert.Equal("store pricing", result[0].CommandLine);
    }

    [Fact]
    public void Matching_is_case_insensitive_and_no_match_is_empty()
    {
        Assert.Single(TuiHistoryFilter.Filter(Sample(), "GAMMA"));
        Assert.Empty(TuiHistoryFilter.Filter(Sample(), "nope-not-here"));
    }
}
