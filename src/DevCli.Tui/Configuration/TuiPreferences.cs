using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevCli.Tui.Configuration;

/// <summary>Small, versioned, non-secret TUI preferences.</summary>
public sealed record TuiPreferences
{
    public const int CurrentSchema = 1;
    public const int MaxRecentProjects = 10;

    [JsonPropertyName("schema")]
    public int Schema { get; init; } = CurrentSchema;

    [JsonPropertyName("theme")]
    public string Theme { get; init; } = "dark";

    [JsonPropertyName("lastProject")]
    public string? LastProject { get; init; }

    [JsonPropertyName("recentProjects")]
    public string[] RecentProjects { get; init; } = [];

    [JsonPropertyName("defaultProjectFolder")]
    public string? DefaultProjectFolder { get; init; }

    public static TuiPreferences Defaults => new();

    public TuiPreferences WithRecentProject(string path, string? select = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return this;
        }

        string full = Path.GetFullPath(path);
        var recents = new List<string> { full };
        recents.AddRange(RecentProjects.Where(p =>
            !string.Equals(p, full, StringComparison.OrdinalIgnoreCase)));
        return this with
        {
            LastProject = select ?? full,
            RecentProjects = recents.Take(MaxRecentProjects).ToArray(),
        };
    }

    public TuiPreferences WithoutRecentProjects() => this with { RecentProjects = [] };

    public TuiPreferences WithTheme(string theme) => this with { Theme = theme };

    public TuiPreferences WithDefaultProjectFolder(string? folder) => this with
    {
        DefaultProjectFolder = string.IsNullOrWhiteSpace(folder) ? null : Path.GetFullPath(folder.Trim()),
    };

    /// <summary>
    /// Initial project for a fresh shell: an explicit --project argument wins,
    /// then the configured default folder, then null (walk-up discovery from
    /// the current directory). Recent projects are deliberately not used here:
    /// launching in a new repo must discover that repo, not resurrect the last one.
    /// </summary>
    public static string? ResolveInitialProject(string? argument, TuiPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (!string.IsNullOrWhiteSpace(argument))
        {
            return argument;
        }

        return string.IsNullOrWhiteSpace(preferences.DefaultProjectFolder)
            ? null
            : preferences.DefaultProjectFolder;
    }
}

/// <summary>
/// Loads/saves preferences and tolerates missing, malformed, or future files.
/// Never throws on read: a broken preferences file must not block the UI.
/// </summary>
public sealed class TuiPreferencesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string _file;

    public TuiPreferencesStore(string? file = null) => _file = file ?? TuiPaths.PreferencesFile;

    public string FilePath => _file;

    public TuiPreferences Load()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return TuiPreferences.Defaults;
            }

            string json = File.ReadAllText(_file);
            TuiPreferences? prefs = JsonSerializer.Deserialize<TuiPreferences>(json, JsonOptions);
            if (prefs is null || prefs.Schema <= 0 || prefs.Schema > TuiPreferences.CurrentSchema)
            {
                return TuiPreferences.Defaults;
            }

            return prefs with
            {
                Theme = NormalizeTheme(prefs.Theme),
                RecentProjects = prefs.RecentProjects
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(TuiPreferences.MaxRecentProjects)
                    .ToArray(),
                DefaultProjectFolder = string.IsNullOrWhiteSpace(prefs.DefaultProjectFolder)
                    ? null
                    : prefs.DefaultProjectFolder.Trim(),
            };
        }
        catch
        {
            return TuiPreferences.Defaults;
        }
    }

    public bool Save(TuiPreferences preferences)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            string temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(preferences, JsonOptions));
            File.Move(temp, _file, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string NormalizeTheme(string? theme) =>
        (theme ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "plain" => "plain",
            _ => "dark",
        };
}
