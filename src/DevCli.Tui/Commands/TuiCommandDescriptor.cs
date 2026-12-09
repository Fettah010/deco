namespace DevCli.Tui.Commands;

/// <summary>How dangerous running a command is. Drives badges and confirmations.</summary>
public enum CommandRisk
{
    ReadOnly,
    RemoteRead,
    LocalMutating,
    SystemMutating,
    RemoteMutating,
}

public static class CommandRiskExtensions
{
    public static bool RequiresConfirmation(this CommandRisk risk) => risk >= CommandRisk.LocalMutating;

    public static string Badge(this CommandRisk risk) => risk switch
    {
        CommandRisk.ReadOnly => "read-only",
        CommandRisk.RemoteRead => "remote-read",
        CommandRisk.LocalMutating => "local-change",
        CommandRisk.SystemMutating => "system-change",
        CommandRisk.RemoteMutating => "remote-change",
        _ => "unknown",
    };

    public static string Explain(this CommandRisk risk) => risk switch
    {
        CommandRisk.ReadOnly => "Reads local state only. Safe to run.",
        CommandRisk.RemoteRead => "Reads remote or local state. No writes.",
        CommandRisk.LocalMutating => "Writes files in the selected project.",
        CommandRisk.SystemMutating => "Changes system or lab state (VM, sandbox, registry, packages).",
        CommandRisk.RemoteMutating => "Changes Partner Center or GitHub. Remote state may not be reversible.",
        _ => "Unknown side effects.",
    };
}

/// <summary>A curated, human-facing command entry. Paths must exist in the live tree.</summary>
public sealed record TuiCommandDescriptor(
    string Path,
    string Category,
    string Name,
    string Description,
    CommandRisk Risk,
    bool SupportsDryRun = false,
    bool InteractiveOnly = false,
    bool LongRunning = false,
    string? Example = null);

/// <summary>One row in the composer suggestion list.</summary>
public sealed record TuiSuggestion(
    string InsertText,
    string Title,
    string Detail,
    string Badge,
    bool IsOption);

/// <summary>A parsed, ready-to-run command line (no globals yet).</summary>
public sealed record CommandInvocation(
    string CommandPath,
    IReadOnlyList<string> Arguments,
    CommandRisk Risk,
    bool DryRunSupported,
    bool HasDryRun,
    bool InteractiveOnly)
{
    public string CommandLine => string.Join(' ', new[] { CommandPath }.Concat(Arguments));

    public string[] PathTokens => CommandPath.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
