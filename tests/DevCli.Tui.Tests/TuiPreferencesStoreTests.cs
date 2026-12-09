using DevCli.Tui.Configuration;

namespace DevCli.Tui.Tests;

public sealed class TuiPreferencesStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "deco-tui-tests", Guid.NewGuid().ToString("n"));

    private string File => Path.Combine(_dir, "preferences.json");

    [Fact]
    public void Missing_file_returns_defaults()
    {
        var store = new TuiPreferencesStore(File);

        TuiPreferences prefs = store.Load();
        Assert.Equal("dark", prefs.Theme);
        Assert.Null(prefs.LastProject);
        Assert.Empty(prefs.RecentProjects);
    }

    [Fact]
    public void Round_trips_theme_and_recents()
    {
        var store = new TuiPreferencesStore(File);
        TuiPreferences prefs = TuiPreferences.Defaults
            .WithTheme("light")
            .WithRecentProject("D:\\repo\\one")
            .WithRecentProject("D:\\repo\\two");

        Assert.True(store.Save(prefs));
        TuiPreferences loaded = store.Load();

        Assert.Equal("light", loaded.Theme);
        Assert.Equal(Path.GetFullPath("D:\\repo\\two"), loaded.LastProject);
        Assert.Equal(Path.GetFullPath("D:\\repo\\two"), loaded.RecentProjects[0]);
    }

    [Fact]
    public void Malformed_file_falls_back_to_defaults_instead_of_throwing()
    {
        Directory.CreateDirectory(_dir);
        System.IO.File.WriteAllText(File, "{ this is not json");

        TuiPreferences prefs = new TuiPreferencesStore(File).Load();

        Assert.Equal("dark", prefs.Theme);
    }

    [Fact]
    public void Future_schema_is_ignored_rather_than_misread()
    {
        Directory.CreateDirectory(_dir);
        System.IO.File.WriteAllText(File, "{\"schema\":99,\"theme\":\"light\"}");

        Assert.Equal("dark", new TuiPreferencesStore(File).Load().Theme);
    }

    [Fact]
    public void Unknown_theme_names_fall_back_to_dark()
    {
        Assert.Equal("dark", TuiPreferencesStore.NormalizeTheme("neon"));
        Assert.Equal("dark", TuiPreferencesStore.NormalizeTheme(null));
        Assert.Equal("light", TuiPreferencesStore.NormalizeTheme(" LIGHT "));
        Assert.Equal("plain", TuiPreferencesStore.NormalizeTheme("plain"));
    }

    [Fact]
    public void Recent_projects_are_deduplicated_newest_first_and_capped()
    {
        TuiPreferences prefs = TuiPreferences.Defaults;
        for (int i = 0; i < TuiPreferences.MaxRecentProjects + 4; i++)
        {
            prefs = prefs.WithRecentProject($"D:\\repo\\p{i}");
        }

        prefs = prefs.WithRecentProject("D:\\repo\\p5");

        Assert.Equal(TuiPreferences.MaxRecentProjects, prefs.RecentProjects.Length);
        Assert.Equal(Path.GetFullPath("D:\\repo\\p5"), prefs.RecentProjects[0]);
        Assert.Single(prefs.RecentProjects, p => p.EndsWith("p5", StringComparison.Ordinal));
        Assert.DoesNotContain(prefs.RecentProjects, p => p.EndsWith("p0", StringComparison.Ordinal));
    }

    [Fact]
    public void Recent_projects_can_be_forgotten()
    {
        TuiPreferences prefs = TuiPreferences.Defaults.WithRecentProject("D:\\repo\\one");

        Assert.Empty(prefs.WithoutRecentProjects().RecentProjects);
    }

    [Fact]
    public void Blank_paths_are_ignored()
    {
        TuiPreferences prefs = TuiPreferences.Defaults.WithRecentProject("   ");

        Assert.Empty(prefs.RecentProjects);
    }

    [Fact]
    public void Default_project_folder_round_trips_and_clears()
    {
        var store = new TuiPreferencesStore(File);
        TuiPreferences prefs = TuiPreferences.Defaults.WithDefaultProjectFolder("D:\\Code\\pinned");

        Assert.True(store.Save(prefs));
        Assert.Equal(Path.GetFullPath("D:\\Code\\pinned"), store.Load().DefaultProjectFolder);
        Assert.Null(prefs.WithDefaultProjectFolder("  ").DefaultProjectFolder);
        Assert.Null(prefs.WithDefaultProjectFolder(null).DefaultProjectFolder);
    }

    [Fact]
    public void Initial_project_precedence_is_argument_then_default_then_discovery()
    {
        TuiPreferences prefs = TuiPreferences.Defaults.WithDefaultProjectFolder("D:\\Code\\pinned");

        Assert.Equal("D:\\arg", TuiPreferences.ResolveInitialProject("D:\\arg", prefs));
        Assert.Equal(Path.GetFullPath("D:\\Code\\pinned"), TuiPreferences.ResolveInitialProject(null, prefs));
        Assert.Equal(Path.GetFullPath("D:\\Code\\pinned"), TuiPreferences.ResolveInitialProject("  ", prefs));
        Assert.Null(TuiPreferences.ResolveInitialProject(null, TuiPreferences.Defaults));

        // Recents never leak into the initial choice: a fresh repo must win.
        TuiPreferences withRecent = prefs.WithRecentProject("D:\\Code\\other");
        Assert.Equal(Path.GetFullPath("D:\\Code\\pinned"), TuiPreferences.ResolveInitialProject(null, withRecent));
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
