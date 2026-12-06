// Command handlers: init. Shared helpers, types, Main, and the command tree stay in Program.cs.
using DevCli.Commands;
using DevCli.Core;

static partial class Program
{
    private static int RunInit(string? project, string verbosity, string format, bool noAnsi,
        string appId, string storeId, string csproj, string localesCsv,
        string vmName, string vmUser, bool interactive, bool force, bool dryRun)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            Console.Error.WriteLine(globalError);
            return ExitCodes.UsageOrAuthNeeded;
        }

        format = format.Trim().ToLowerInvariant();
        TextWriter output = format == "json" ? Console.Error : Console.Out;
        string dir = string.IsNullOrWhiteSpace(project)
            ? Directory.GetCurrentDirectory()
            : Path.GetFullPath(project.Trim());
        if (!Directory.Exists(dir))
        {
            Console.Error.WriteLine($"Error: Directory not found: {dir}");
            return ExitCodes.UsageOrAuthNeeded;
        }

        if (interactive && Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Error: --interactive requires an interactive terminal.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        string manifestFile = Path.Combine(dir, ".devcli.json");
        string shimFile = Path.Combine(dir, "Scripts", "dev.ps1");
        if (interactive && !force && (File.Exists(manifestFile) || File.Exists(shimFile)))
        {
            string existingFile = File.Exists(manifestFile) ? manifestFile : shimFile;
            Console.Error.WriteLine($"Error: Already initialized ({existingFile} exists). Re-run with --force to authorize replacement.");
            return ExitCodes.UsageOrAuthNeeded;
        }

        ProjectManifest? existingManifest = null;
        bool skipCsprojSelection = false;
        if (interactive && File.Exists(manifestFile))
        {
            try
            {
                existingManifest = ProjectDiscovery.LoadManifest(manifestFile);
            }
            catch (DecoException ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return ex.ExitCode;
            }
        }

        if (interactive)
        {
            if (string.IsNullOrWhiteSpace(csproj))
            {
                if (!string.IsNullOrWhiteSpace(existingManifest?.Csproj))
                {
                    string existingCsproj = Path.IsPathRooted(existingManifest.Csproj)
                        ? existingManifest.Csproj
                        : Path.Combine(dir, existingManifest.Csproj);
                    if (File.Exists(existingCsproj))
                    {
                        csproj = existingCsproj;
                        output.WriteLine($"Project file from existing manifest: {Path.GetRelativePath(dir, csproj)}");
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(csproj))
            {
                string[] candidates;
                try
                {
                    candidates = InitWizard.FindCsprojCandidates(dir);
                }
                catch (DecoException ex)
                {
                    Console.Error.WriteLine($"Error: {ex.Message}");
                    return ex.ExitCode;
                }

                if (candidates.Length == 1)
                {
                    csproj = candidates[0];
                    output.WriteLine($"Project file: {Path.GetRelativePath(dir, csproj)}");
                }
                else if (candidates.Length == 0)
                {
                    skipCsprojSelection = true;
                }
                else if (candidates.Length > 1)
                {
                    output.WriteLine("Multiple project files found; choose the app project or 0 for none:");
                    for (int i = 0; i < candidates.Length; i++)
                    {
                        output.WriteLine($"  {i + 1}. {Path.GetRelativePath(dir, candidates[i])}");
                    }

                    output.Write("Selection [0]: ");
                    string? selected = Console.ReadLine();
                    if (selected is null)
                    {
                        return InitCancelled(output);
                    }

                    if (string.IsNullOrWhiteSpace(selected))
                    {
                        selected = "0";
                    }

                    if (!int.TryParse(selected, out int selection))
                    {
                        Console.Error.WriteLine("Error: Enter a project number or 0.");
                        return ExitCodes.UsageOrAuthNeeded;
                    }

                    try
                    {
                        string? selectionPath = InitWizard.SelectCsprojCandidate(candidates, selection);
                        skipCsprojSelection = selectionPath is null;
                        csproj = selectionPath ?? string.Empty;
                    }
                    catch (DecoException ex)
                    {
                        Console.Error.WriteLine($"Error: {ex.Message}");
                        return ex.ExitCode;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(appId))
            {
                string suggestedId = GuessAppId(dir, csproj, !skipCsprojSelection);
                if (!PromptValue("App ID", suggestedId, output, out appId))
                {
                    return InitCancelled(output);
                }
            }

            if (string.IsNullOrWhiteSpace(localesCsv))
            {
                string suggestedLocales = existingManifest?.Locales is { Length: > 0 } existingLocales
                    ? string.Join(",", existingLocales)
                    : "en-US";
                if (!PromptValue("Store locales (comma-separated BCP-47)", suggestedLocales, output, out localesCsv))
                {
                    return InitCancelled(output);
                }
            }

            if (string.IsNullOrWhiteSpace(storeId)
                && !PromptValue("Store Product ID (optional)", existingManifest?.StoreAppId ?? string.Empty, output, out storeId))
            {
                return InitCancelled(output);
            }

            if (string.IsNullOrWhiteSpace(vmName)
                && !PromptValue("Capture VM name (optional)", existingManifest?.Capture?.VmName ?? string.Empty, output, out vmName))
            {
                return InitCancelled(output);
            }

            if (string.IsNullOrWhiteSpace(vmUser)
                && !PromptValue("Capture VM user (optional)", existingManifest?.Capture?.VmUser ?? string.Empty, output, out vmUser))
            {
                return InitCancelled(output);
            }
        }

        if (string.IsNullOrWhiteSpace(appId))
        {
            appId = GuessAppId(dir, csproj);
        }

        string[] locales;
        try
        {
            locales = InitProject.ValidateLocales(localesCsv);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        string? csprojRel = string.IsNullOrWhiteSpace(csproj)
            ? (skipCsprojSelection ? null : GuessCsproj(dir))
            : csproj.Trim();
        if (!string.IsNullOrWhiteSpace(csprojRel))
        {
            string full = Path.IsPathRooted(csprojRel) ? csprojRel : Path.Combine(dir, csprojRel);
            if (!File.Exists(full))
            {
                Console.Error.WriteLine($"Error: csproj not found: {full}");
                return ExitCodes.Error;
            }

            if (full.StartsWith(dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                csprojRel = Path.GetRelativePath(dir, full);
            }
            else
            {
                csprojRel = full;
            }
        }

        var plan = new InitProject.Plan(dir, appId.Trim(), csprojRel, storeId,
            locales, vmName, vmUser, force, dryRun, interactive ? existingManifest : null,
            ClearCsproj: interactive && skipCsprojSelection);
        if (interactive)
        {
            string manifestPath = Path.Combine(dir, ".devcli.json");
            string shimPath = Path.Combine(dir, "Scripts", "dev.ps1");
            output.WriteLine("Proposed .devcli.json:");
            output.WriteLine(InitProject.BuildManifest(plan));
            foreach (string path in new[] { manifestPath, shimPath })
            {
                bool exists = File.Exists(path);
                output.WriteLine($"  {(exists ? force ? "Replace" : "Already exists (protected)" : "Create")}: {path}");
                if (exists && !force && !dryRun)
                {
                    Console.Error.WriteLine("Error: Existing files are protected. Re-run with --force to authorize replacement.");
                    return ExitCodes.UsageOrAuthNeeded;
                }
            }

            if (!dryRun && !InitWizard.ConfirmWrite(Console.In, output))
            {
                return InitCancelled(output);
            }
        }

        if (dryRun)
        {
            if (format == "json")
            {
                EmitInitJson(dir, plan.AppId, locales, Path.Combine(dir, ".devcli.json"),
                    Path.Combine(dir, "Scripts", "dev.ps1"));
            }
            else
            {
                output.WriteLine("DRYRUN plan (nothing written):");
                output.WriteLine($"  dir: {dir}");
                output.WriteLine($"  appId: {plan.AppId}");
                output.WriteLine($"  locales: {string.Join(", ", locales)}");
                output.WriteLine($"  manifest: {Path.Combine(dir, ".devcli.json")}");
                output.WriteLine($"  shim: {Path.Combine(dir, "Scripts", "dev.ps1")}");
            }

            return ExitCodes.Success;
        }

        InitProject.Result result;
        try
        {
            result = InitProject.Run(plan);
        }
        catch (DecoException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ex.ExitCode;
        }

        if (format != "json")
        {
            output.WriteLine(result.ManifestWritten
                ? $"Wrote {result.ManifestPath}"
                : $"Kept {result.ManifestPath}");
            if (result.ShimPath is not null)
            {
                output.WriteLine(result.ShimWritten
                    ? $"Wrote {result.ShimPath}"
                    : $"Kept {result.ShimPath}");
            }

            output.WriteLine("Next: deco doctor --workflow basic");
        }

        if (format == "json")
        {
            EmitInitJson(dir, plan.AppId, locales, result.ManifestPath, result.ShimPath);
        }

        return ExitCodes.Success;
    }

    private static bool PromptValue(string label, string suggested, TextWriter output, out string value)
    {
        output.Write($"{label}{(suggested.Length > 0 ? $" [{suggested}]" : string.Empty)}: ");
        string? answer = Console.ReadLine();
        if (answer is null)
        {
            value = string.Empty;
            return false;
        }

        value = string.IsNullOrWhiteSpace(answer) ? suggested : answer.Trim();
        return true;
    }

    private static int InitCancelled(TextWriter output)
    {
        output.WriteLine("Initialization canceled; no files were written.");
        return ExitCodes.UsageOrAuthNeeded;
    }

    private static void EmitInitJson(string dir, string appId, string[] locales, string manifest, string? shim)
    {
        EmitJson(new
        {
            tool = CliConstants.ToolName,
            version = CliConstants.Version,
            command = "init",
            dir,
            appId,
            locales,
            manifest,
            shim,
        });
    }

    private static string GuessAppId(string dir, string csproj, bool allowCsprojGuess = true)
    {
        string manifestPath = Path.Combine(dir, ".devcli.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                string existing = ProjectDiscovery.LoadManifest(manifestPath).AppId;
                if (!string.IsNullOrWhiteSpace(existing))
                {
                    return existing.Trim();
                }
            }
            catch (DecoException)
            {
            }
        }

        string? csprojPath = string.IsNullOrWhiteSpace(csproj) && allowCsprojGuess
            ? GuessCsproj(dir)
            : (Path.IsPathRooted(csproj) ? csproj : Path.Combine(dir, csproj));
        if (!string.IsNullOrWhiteSpace(csprojPath) && File.Exists(csprojPath))
        {
            return Path.GetFileNameWithoutExtension(csprojPath);
        }

        return new DirectoryInfo(dir).Name;
    }

    private static string? GuessCsproj(string dir)
    {
        string[] found;
        try
        {
            found = Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            return null;
        }

        Array.Sort(found, StringComparer.OrdinalIgnoreCase);
        foreach (string f in found)
        {
            if (!f.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
            {
                return f;
            }
        }

        return found.Length > 0 ? found[0] : null;
    }
}
