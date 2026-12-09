using DevCli.Tui.Commands;

namespace DevCli.Tui.Execution;

/// <summary>
/// Builds the exact child-process argument list. Ordering/duplication rules are
/// pure and tested: TUI-owned globals are stripped from typed text and re-appended
/// so JSON/ANSI output can never corrupt the log viewer.
/// </summary>
public static class CommandArgumentBuilder
{
    private static readonly string[] TuiOwnedGlobals = ["--project", "--format", "--no-ansi", "--verbosity"];

    public static string[] Build(
        IReadOnlyList<string> launchPrefix,
        CommandInvocation invocation,
        string? projectRoot,
        string verbosity)
    {
        ArgumentNullException.ThrowIfNull(launchPrefix);
        ArgumentNullException.ThrowIfNull(invocation);

        var args = new List<string>(launchPrefix.Count + invocation.PathTokens.Length + invocation.Arguments.Count + 8);
        args.AddRange(launchPrefix);
        args.AddRange(invocation.PathTokens);
        args.AddRange(StripTuiOwnedGlobals(invocation.Arguments));

        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            args.Add("--project");
            args.Add(projectRoot);
        }

        if (!string.IsNullOrWhiteSpace(verbosity))
        {
            args.Add("--verbosity");
            args.Add(verbosity);
        }

        args.Add("--format");
        args.Add("table");
        args.Add("--no-ansi");
        return args.ToArray();
    }

    /// <summary>Removes TUI-owned global options (and their values) from typed arguments.</summary>
    public static IReadOnlyList<string> StripTuiOwnedGlobals(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var kept = new List<string>(args.Count);
        for (int i = 0; i < args.Count; i++)
        {
            string token = args[i];
            string name = token.Split('=', 2)[0];
            if (!TuiOwnedGlobals.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                kept.Add(token);
                continue;
            }

            if (!token.Contains('=', StringComparison.Ordinal) &&
                i + 1 < args.Count &&
                !args[i + 1].StartsWith('-'))
            {
                i++; // skip the option value too (never a following flag)
            }
        }

        return kept;
    }

    /// <summary>Readable render of exactly what will run, e.g. for previews and logs.</summary>
    public static string Display(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return string.Join(' ', args.Select(Quote));
    }

    private static string Quote(string token) =>
        token.Length == 0 || token.Any(char.IsWhiteSpace) || token.Contains('"', StringComparison.Ordinal)
            ? "\"" + token.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""
            : token;
}
