namespace DevCli.Tui.Configuration;

/// <summary>
/// Per-user TUI data location. Nothing project-specific lives here, and no secret
/// is ever written. Set <see cref="HomeOverride"/> (or AppContext data
/// "DevCli.Tui.Home") to redirect everything — used by tests so no test can
/// touch a real profile.
/// </summary>
public static class TuiPaths
{
    private const string AppContextKey = "DevCli.Tui.Home";

    /// <summary>Explicit root override. Null means %LocalAppData%\deco\tui.</summary>
    public static string? HomeOverride { get; set; }

    public static string Root => Resolve();

    public static string PreferencesFile => Path.Combine(Root, "preferences.json");

    public static string HistoryFile => Path.Combine(Root, "history.jsonl");

    public static string LogsDirectory => Path.Combine(Root, "logs");

    private static string Resolve()
    {
        if (!string.IsNullOrWhiteSpace(HomeOverride))
        {
            return HomeOverride;
        }

        if (AppContext.GetData(AppContextKey) is string fromContext && !string.IsNullOrWhiteSpace(fromContext))
        {
            return fromContext;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "deco", "tui");
    }
}
