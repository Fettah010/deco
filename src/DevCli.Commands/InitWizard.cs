namespace DevCli.Commands;

public static class InitWizard
{
    public static bool ConfirmWrite(TextReader input, TextWriter output)
    {
        output.Write("Write the proposed files? [y/N]: ");
        string? answer = input.ReadLine();
        return string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase)
            || string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    }

    public static string[] FindCsprojCandidates(string directory)
    {
        try
        {
            string[] candidates = Directory.GetFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string[] appProjects = candidates
                .Where(path => !path.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return appProjects.Length > 0 ? appProjects : candidates;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new Core.DecoException(
                $"Cannot inspect project files in '{directory}': {ex.Message}",
                "init-project-scan");
        }
    }

    public static string? SelectCsprojCandidate(string[] candidates, int selection)
    {
        if (selection == 0)
        {
            return null;
        }

        if (selection < 1 || selection > candidates.Length)
        {
            throw new Core.DecoException(
                $"Project selection must be between 0 and {candidates.Length}.",
                "init-project-selection",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        return candidates[selection - 1];
    }
}
