using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevCli.Commands;

/// <summary>
/// `deco init` core: locale validation, manifest generation, and file
/// writing (temp-dir testable). The dev.ps1 shim text is embedded so the
/// installed single-file exe needs no templates folder at runtime; a test
/// pins it byte-identical to templates/dev.ps1 (no drift, ever).
/// </summary>
public static class InitProject
{
    public sealed record Plan(
        string Dir,
        string AppId,
        string? Csproj,
        string? StoreAppId,
        string[] Locales,
        string? VmName,
        string? VmUser,
        bool Force,
        bool DryRun,
        Core.ProjectManifest? ExistingManifest = null,
        bool ClearCsproj = false);

    public sealed record Result(
        string ManifestPath,
        string? ShimPath,
        bool ManifestWritten,
        bool ShimWritten);

    private static readonly Regex LocaleRe = new(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})+$");

    /// <summary>Parses "en-US, fr-FR" strictly; empty = ["en-US"]. Throws DecoException naming bad entries.</summary>
    public static string[] ValidateLocales(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return ["en-US"];
        }

        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var bad = parts.Where(p => !LocaleRe.IsMatch(p)).ToList();
        if (bad.Count > 0)
        {
            throw new Core.DecoException(
                $"Invalid locale(s): {string.Join(", ", bad)} (want BCP-47 like en-US, fr-FR).",
                "init-locales",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        var clean = Core.ProjectManifest.NormalizeLocales(parts);
        return clean ?? ["en-US"];
    }

    public static string BuildManifest(Plan plan)
    {
        var root = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["appId"] = plan.AppId,
            ["locales"] = plan.Locales,
        };
        Core.ProjectManifest? existing = plan.ExistingManifest;
        string? csproj = plan.ClearCsproj ? null : plan.Csproj ?? existing?.Csproj;
        if (!string.IsNullOrWhiteSpace(csproj))
        {
            root["csproj"] = csproj;
        }

        string? storeAppId = plan.StoreAppId ?? existing?.StoreAppId;
        if (!string.IsNullOrWhiteSpace(storeAppId))
        {
            root["storeAppId"] = storeAppId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(existing?.Protocol))
        {
            root["protocol"] = existing.Protocol;
        }

        if (!string.IsNullOrWhiteSpace(existing?.DefaultPublisher))
        {
            root["defaultPublisher"] = existing.DefaultPublisher;
        }

        if (existing is not null)
        {
            if (existing.Channels is not null)
            {
                root["channels"] = existing.Channels;
            }

            if (existing.Features is { Count: > 0 })
            {
                root["features"] = existing.Features;
            }

            if (existing.Paths is not null)
            {
                root["paths"] = existing.Paths;
            }
        }

        string? vmName = plan.VmName ?? existing?.Capture?.VmName;
        string? vmUser = plan.VmUser ?? existing?.Capture?.VmUser;
        if (!string.IsNullOrWhiteSpace(vmName) || !string.IsNullOrWhiteSpace(vmUser))
        {
            var capture = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(vmName))
            {
                capture["vmName"] = vmName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(vmUser))
            {
                capture["vmUser"] = vmUser.Trim();
            }

            root["capture"] = capture;
        }

        return JsonSerializer.Serialize(root,
            new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
    }

    /// <summary>The dev.ps1 shim, pinned to templates/dev.ps1 by test (line-ending insensitive).</summary>
    public static readonly string DevShim = """
#Requires -Version 5.1
<#
.SYNOPSIS
  Thin per-repo shim: every old script becomes `deco <command>`.
  Created by `deco init`. Anything not yet ported falls through to docs/archive/ with a pointer.
#>
[CmdletBinding()]
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$DecoArgs
)

$ErrorActionPreference = 'Stop'

function Find-Deco {
    $c = Get-Command deco -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    $local = Join-Path $PSScriptRoot '..' '..' 'DevCli' 'src' 'DevCli' 'bin' 'Release' 'net10.0' 'deco.exe'
    if (Test-Path -LiteralPath $local) { return $local }
    throw "deco not found: install it (see DevCli/packaging/install.ps1) or build DevCli."
}

$repo = Split-Path -Parent $PSScriptRoot
$json = Join-Path $repo '.devcli.json'
$extra = @()
if (Test-Path -LiteralPath $json) { $extra += @('--project', $repo) }

& (Find-Deco) @extra @DecoArgs
exit $LASTEXITCODE
""" + "\n";

    public static Result Run(Plan plan)
    {
        string manifestPath = Path.Combine(plan.Dir, ".devcli.json");
        string shimPath = Path.Combine(plan.Dir, "Scripts", "dev.ps1");
        bool manifestExists = File.Exists(manifestPath);
        bool shimExists = File.Exists(shimPath);
        if ((manifestExists || shimExists) && !plan.Force && !plan.DryRun)
        {
            string what = manifestExists ? manifestPath : shimPath;
            throw new Core.DecoException(
                $"Already initialized ({what} exists). Re-run with --force to overwrite.",
                "init-exists",
                Core.ExitCodes.UsageOrAuthNeeded);
        }

        if (plan.DryRun)
        {
            return new Result(manifestPath, shimPath, false, false);
        }

        var writes = new List<FileWrite>();
        if (!manifestExists || plan.Force)
        {
            writes.Add(new FileWrite(manifestPath, BuildManifest(plan), manifestExists));
        }

        if (!shimExists || plan.Force)
        {
            writes.Add(new FileWrite(shimPath, DevShim, shimExists));
        }

        WriteFiles(writes);
        return new Result(manifestPath, shimExists && !plan.Force ? null : shimPath,
            writes.Any(write => write.Path == manifestPath),
            writes.Any(write => write.Path == shimPath));
    }

    private sealed record FileWrite(string Path, string Content, bool ReplaceExisting);

    private static void WriteFiles(IReadOnlyList<FileWrite> writes)
    {
        if (writes.Count == 0)
        {
            return;
        }

        var staged = new List<(FileWrite Write, string TempPath, string BackupPath)>();
        var committed = new List<(FileWrite Write, string BackupPath)>();
        var backupsToPreserve = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Core.DecoException? failure = null;
        var cleanupErrors = new List<string>();
        try
        {
            foreach (FileWrite write in writes)
            {
                string directory = Path.GetDirectoryName(write.Path)!;
                Directory.CreateDirectory(directory);
                string tempPath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
                string backupPath = Path.Combine(directory, $".{Guid.NewGuid():N}.bak");
                staged.Add((write, tempPath, backupPath));
                File.WriteAllText(tempPath, write.Content, System.Text.Encoding.UTF8);
            }

            foreach ((FileWrite write, string tempPath, string backupPath) in staged)
            {
                if (write.ReplaceExisting)
                {
                    File.Move(write.Path, backupPath);
                }

                File.Move(tempPath, write.Path);
                committed.Add((write, backupPath));
            }
        }
        catch (Exception ex)
        {
            var rollbackErrors = new List<string>();
            foreach ((FileWrite write, _, string backupPath) in staged.AsEnumerable().Reverse())
            {
                try
                {
                    if (File.Exists(backupPath))
                    {
                        File.Move(backupPath, write.Path, overwrite: true);
                    }
                    else if (committed.Any(entry => entry.Write.Path == write.Path) && File.Exists(write.Path))
                    {
                        File.Delete(write.Path);
                    }
                }
                catch (Exception rollbackException)
                {
                    backupsToPreserve.Add(backupPath);
                    rollbackErrors.Add(
                        $"{write.Path} (backup preserved at {backupPath}): {rollbackException.Message}");
                }
            }

            string rollbackDetail = rollbackErrors.Count == 0
                ? " No generated files were left behind."
                : " Rollback also failed: " + string.Join("; ", rollbackErrors);
            failure = new Core.DecoException(
                $"Could not write initialization files: {ex.Message}.{rollbackDetail}",
                "init-write");
        }
        finally
        {
            foreach ((_, string tempPath, string backupPath) in staged)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception cleanupException)
                {
                    cleanupErrors.Add($"{tempPath}: {cleanupException.Message}");
                }

                try
                {
                    if (!backupsToPreserve.Contains(backupPath) && File.Exists(backupPath))
                    {
                        File.Delete(backupPath);
                    }
                }
                catch (Exception cleanupException)
                {
                    cleanupErrors.Add($"{backupPath}: {cleanupException.Message}");
                }
            }
        }

        if (failure is not null)
        {
            string cleanupDetail = cleanupErrors.Count == 0
                ? string.Empty
                : " Cleanup also failed: " + string.Join("; ", cleanupErrors);
            throw new Core.DecoException(
                failure.Message + cleanupDetail,
                failure.Reason,
                failure.ExitCode);
        }

        if (cleanupErrors.Count > 0)
        {
            throw new Core.DecoException(
                "Initialization completed but temporary-file cleanup failed: " + string.Join("; ", cleanupErrors),
                "init-cleanup");
        }
    }
}
