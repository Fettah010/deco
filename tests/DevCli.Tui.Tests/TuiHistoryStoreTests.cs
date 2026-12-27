using DevCli.Tui.History;

namespace DevCli.Tui.Tests;

[Collection("TuiPaths")]
public sealed class TuiHistoryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "deco-tui-tests", Guid.NewGuid().ToString("n"));

    private string File => Path.Combine(_dir, "history.jsonl");

    private TuiHistoryEntry Entry(string commandLine, string outcome = "succeeded", int? exitCode = 0) => new()
    {
        CommandPath = commandLine.Split(' ')[0],
        CommandLine = commandLine,
        ProjectRoot = "D:\\repo",
        StartedAt = DateTimeOffset.Now,
        EndedAt = DateTimeOffset.Now,
        DurationSeconds = 1.5,
        ExitCode = exitCode,
        Outcome = outcome,
        Summary = "Completed.",
        Risk = "local-change",
    };

    [Fact]
    public void Missing_file_loads_empty()
    {
        var store = new TuiHistoryStore(File);

        Assert.Empty(store.Load());
    }

    [Fact]
    public void Round_trips_entries()
    {
        var store = new TuiHistoryStore(File);
        store.Append(Entry("doctor --workflow basic"));

        TuiHistoryEntry? loaded = Assert.Single(store.Load());
        Assert.Equal("doctor --workflow basic", loaded.CommandLine);
        Assert.Equal(0, loaded.ExitCode);
        Assert.Equal("succeeded", loaded.Outcome);
    }

    [Fact]
    public void Secrets_are_redacted_before_they_hit_the_disk()
    {
        var store = new TuiHistoryStore(File);
        store.Append(Entry("store submit --token ghp_0123456789abcdefghij"));

        string raw = System.IO.File.ReadAllText(File);
        Assert.DoesNotContain("ghp_0123456789abcdefghij", raw, StringComparison.Ordinal);
        Assert.Contains("***", store.Load()[0].CommandLine, StringComparison.Ordinal);
    }

    [Fact]
    public void Corrupt_lines_are_skipped_without_losing_good_entries()
    {
        Directory.CreateDirectory(_dir);
        System.IO.File.WriteAllText(File,
            "{ not json" + Environment.NewLine +
            "{\"CommandLine\":\"build msix\",\"CommandPath\":\"build\",\"Outcome\":\"succeeded\"}" + Environment.NewLine +
            Environment.NewLine);

        var store = new TuiHistoryStore(File);
        TuiHistoryEntry entry = Assert.Single(store.Load());
        Assert.Equal("build msix", entry.CommandLine);
    }

    [Fact]
    public void History_is_bounded_and_keeps_the_newest_entries()
    {
        var store = new TuiHistoryStore(File);
        for (int i = 0; i < TuiHistoryStore.MaxEntries + 25; i++)
        {
            store.Append(Entry($"info --n {i}"));
        }

        IReadOnlyList<TuiHistoryEntry> entries = store.Load();
        Assert.Equal(TuiHistoryStore.MaxEntries, entries.Count);
        Assert.Equal($"info --n {TuiHistoryStore.MaxEntries + 24}", entries[^1].CommandLine);
        Assert.DoesNotContain(entries, e => e.CommandLine == "info --n 0");
    }

    [Fact]
    public void Clear_removes_the_file_but_not_other_files()
    {
        var store = new TuiHistoryStore(File);
        store.Append(Entry("info"));
        store.Clear();

        Assert.Empty(store.Load());
        Assert.True(Directory.Exists(_dir));
    }

    [Fact]
    public void Saved_logs_are_redacted_and_named_after_the_command()
    {
        var previous = DevCli.Tui.Configuration.TuiPaths.HomeOverride;
        DevCli.Tui.Configuration.TuiPaths.HomeOverride = _dir;
        try
        {
            var store = new TuiHistoryStore(File);
            string? path = store.SaveLog("store submit", "deco store submit --password hunter2");

            Assert.NotNull(path);
            Assert.True(System.IO.File.Exists(path));
            Assert.DoesNotContain("hunter2", System.IO.File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Contains("store-submit", Path.GetFileName(path), StringComparison.Ordinal);
        }
        finally
        {
            DevCli.Tui.Configuration.TuiPaths.HomeOverride = previous;
        }
    }

    [Fact]
    public void Saved_logs_are_pruned_to_the_newest_files()
    {
        var previous = DevCli.Tui.Configuration.TuiPaths.HomeOverride;
        DevCli.Tui.Configuration.TuiPaths.HomeOverride = _dir;
        try
        {
            var store = new TuiHistoryStore(File);
            for (int i = 0; i < TuiHistoryStore.MaxLogFiles + 5; i++)
            {
                Assert.NotNull(store.SaveLog($"info --run {i}", "log " + i));
            }

            string[] logs = Directory.GetFiles(DevCli.Tui.Configuration.TuiPaths.LogsDirectory, "*.log");
            Assert.Equal(TuiHistoryStore.MaxLogFiles, logs.Length);
        }
        finally
        {
            DevCli.Tui.Configuration.TuiPaths.HomeOverride = previous;
        }
    }

    [Fact]
    public void DurationText_is_human_readable()
    {
        Assert.Equal("0 ms", (Entry("info") with { DurationSeconds = 0 }).DurationText);
        Assert.Equal("02:05.0", (Entry("info") with { DurationSeconds = 125 }).DurationText);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch
        {
            // Test cleanup is best effort.
        }
    }
}
