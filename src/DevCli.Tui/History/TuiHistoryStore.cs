using System.Globalization;
using System.Text;
using System.Text.Json;
using DevCli.Tui.Configuration;
using DevCli.Tui.Diagnostics;

namespace DevCli.Tui.History;

/// <summary>One recorded execution. Never contains secrets (redacted on write).</summary>
public sealed record TuiHistoryEntry
{
    public string CommandPath { get; init; } = string.Empty;

    public string CommandLine { get; init; } = string.Empty;

    public string ProjectRoot { get; init; } = string.Empty;

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset EndedAt { get; init; }

    public double DurationSeconds { get; init; }

    public int? ExitCode { get; init; }

    public string Outcome { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;

    public string? LogPath { get; init; }

    public string Risk { get; init; } = string.Empty;

    public string StartedLocalText =>
        StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public string DurationText => DurationSeconds < 1
        ? $"{DurationSeconds * 1000:0} ms"
        : TimeSpan.FromSeconds(DurationSeconds).ToString(@"mm\:ss\.f", CultureInfo.InvariantCulture);
}

/// <summary>
/// Bounded JSONL history under %LocalAppData%\deco\tui. Append-only in normal
/// use, rewritten only to trim. Malformed lines are skipped, never fatal.
/// </summary>
public sealed class TuiHistoryStore
{
    public const int MaxEntries = 200;

    public const int MaxLogFiles = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private readonly string _file;
    private readonly object _gate = new();

    public TuiHistoryStore(string? file = null) => _file = file ?? TuiPaths.HistoryFile;

    public string FilePath => _file;

    public IReadOnlyList<TuiHistoryEntry> Load()
    {
        lock (_gate)
        {
            return LoadCore();
        }
    }

    public void Append(TuiHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        TuiHistoryEntry safe = entry with
        {
            CommandLine = TuiRedaction.Redact(entry.CommandLine),
            CommandPath = TuiRedaction.Redact(entry.CommandPath),
            Summary = TuiRedaction.Redact(entry.Summary),
        };

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.AppendAllText(_file, JsonSerializer.Serialize(safe, JsonOptions) + Environment.NewLine);
                TrimCore();
            }
            catch
            {
                // History is best-effort; a read-only profile must not break runs.
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(_file))
                {
                    File.Delete(_file);
                }
            }
            catch
            {
                // Best effort.
            }
        }
    }

    public string? SaveLog(string commandPath, string logText)
    {
        try
        {
            Directory.CreateDirectory(TuiPaths.LogsDirectory);
            string slug = Slug(commandPath);
            string name = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{slug}.log";
            string path = Path.Combine(TuiPaths.LogsDirectory, name);
            File.WriteAllText(path, TuiRedaction.Redact(logText));
            PruneLogs();
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Keeps the newest logs only: a long-lived profile must not grow without bound.</summary>
    private static void PruneLogs()
    {
        try
        {
            var logs = new DirectoryInfo(TuiPaths.LogsDirectory)
                .EnumerateFiles("*.log")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(MaxLogFiles)
                .ToList();
            foreach (FileInfo file in logs)
            {
                file.Delete();
            }
        }
        catch
        {
            // Best effort.
        }
    }

    private List<TuiHistoryEntry> LoadCore()
    {
        var entries = new List<TuiHistoryEntry>();
        try
        {
            if (!File.Exists(_file))
            {
                return entries;
            }

            foreach (string line in File.ReadLines(_file))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    TuiHistoryEntry? entry = JsonSerializer.Deserialize<TuiHistoryEntry>(line, JsonOptions);
                    if (entry is not null && !string.IsNullOrWhiteSpace(entry.CommandPath))
                    {
                        entries.Add(entry);
                    }
                }
                catch (JsonException)
                {
                    // Skip corrupt line; keep the rest of the history usable.
                }
            }
        }
        catch
        {
            return [];
        }

        return entries;
    }

    private void TrimCore()
    {
        List<TuiHistoryEntry> entries = LoadCore();
        if (entries.Count <= MaxEntries)
        {
            return;
        }

        var sb = new StringBuilder();
        foreach (TuiHistoryEntry entry in entries.Skip(entries.Count - MaxEntries))
        {
            sb.AppendLine(JsonSerializer.Serialize(entry, JsonOptions));
        }

        File.WriteAllText(_file, sb.ToString());
    }

    private static string Slug(string commandPath)
    {
        var sb = new StringBuilder();
        foreach (char c in commandPath)
        {
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        }

        string slug = sb.ToString().Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        return slug.Length == 0 ? "command" : slug;
    }
}
