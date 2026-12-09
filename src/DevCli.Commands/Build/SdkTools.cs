namespace DevCli.Commands;

/// <summary>
/// Locates Windows SDK tools (makeappx, signtool, makepri). The SDK is never
/// on PATH: probe PATH first, then every installed Kits version newest-first.
/// Pure filesystem logic; roots are injectable for tests.
/// </summary>
public static class SdkTools
{
    public static string? Find(string exeName) =>
        Find(exeName, DefaultKitsRoots(), PathEnvDirs());

    public static string? Find(string exeName, string[] kitsRoots, string[] pathDirs)
    {
        string file = exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exeName : exeName + ".exe";
        foreach (string dir in pathDirs)
        {
            try
            {
                string candidate = Path.Combine(dir, file);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Malformed PATH segment: skip.
            }
        }

        foreach (string kits in kitsRoots)
        {
            string[] versions;
            try
            {
                if (!Directory.Exists(kits))
                {
                    continue;
                }

                versions = Directory.GetDirectories(kits);
            }
            catch
            {
                continue;
            }

            Array.Sort(versions, StringComparer.OrdinalIgnoreCase);
            Array.Reverse(versions);
            foreach (string version in versions)
            {
                string candidate = Path.Combine(version, "x64", file);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string[] DefaultKitsRoots()
    {
        var roots = new List<string>();
        string? programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string? programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            roots.Add(Path.Combine(programFilesX86, "Windows Kits", "10", "bin"));
        }

        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            roots.Add(Path.Combine(programFiles, "Windows Kits", "10", "bin"));
        }

        return [.. roots];
    }

    private static string[] PathEnvDirs()
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        return string.IsNullOrEmpty(pathEnv)
            ? []
            : pathEnv.Split(Path.PathSeparator);
    }
}
