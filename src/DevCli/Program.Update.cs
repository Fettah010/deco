using System.Text.Json;
using DevCli.Commands;
using DevCli.Core;
using DevCli.Infrastructure;
using Spectre.Console;

static partial class Program
{
    private static async Task<int> RunUpdateAsync(
        string verbosity,
        string format,
        bool noAnsi,
        bool checkOnly,
        bool install,
        bool yes,
        bool dryRun,
        bool requireAttestation,
        CancellationToken cancellationToken)
    {
        if (!ValidateGlobals(verbosity, format, out string globalError))
        {
            return WriteUpdateError(globalError, "invalid-global-option", ExitCodes.UsageOrAuthNeeded, format);
        }

        if (checkOnly && (install || yes))
        {
            return WriteUpdateError("--check cannot be combined with --install or --yes.", "invalid-update-options", ExitCodes.UsageOrAuthNeeded, format);
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var client = new GitHubReleaseUpdateClient(http);
            UpdateCheckResult result = await client.CheckLatestAsync(CliConstants.Version, cancellationToken).ConfigureAwait(false);
            bool installerSupported = OperatingSystem.IsWindows()
                && new InnoSetupInstallationLocator().IsCurrentInnoSetupInstall(AppContext.BaseDirectory);

            bool installRequested = UpdateInstallPolicy.ShouldInstall(checkOnly, install, installerSupported);
            bool proceedingWithInstall = installRequested && result.UpdateAvailable;
            if (IsJson(format) && !proceedingWithInstall)
            {
                EmitJson(new
                {
                    currentVersion = result.CurrentVersion,
                    latestVersion = result.LatestVersion,
                    updateAvailable = result.UpdateAvailable,
                    installerAvailable = result.Release.HasInstaller,
                    installerSupported,
                    releaseUrl = result.Release.ReleaseUrl,
                });
            }
            else if (!IsJson(format) && !result.UpdateAvailable)
            {
                Console.WriteLine($"deco {result.CurrentVersion} is up to date (latest stable: {result.LatestVersion}).");
                Console.WriteLine(result.Release.ReleaseUrl);
            }
            else if (!IsJson(format))
            {
                Console.WriteLine($"Stable update available: deco {result.CurrentVersion} -> {result.LatestVersion}");
                Console.WriteLine(result.Release.ReleaseUrl);
                if (!result.Release.HasInstaller)
                {
                    Console.WriteLine("This release does not yet include both the Windows x64 setup installer and its SHA-256 file.");
                }
                if (!installerSupported)
                {
                    Console.WriteLine("This copy is not running from its Inno Setup installation; use the release installer link to update it manually.");
                }
            }

            if (!installRequested || !result.UpdateAvailable)
            {
                return ExitCodes.Success;
            }

            if (!OperatingSystem.IsWindows())
            {
                return WriteUpdateError("Installing updates through the CLI is supported only on Windows.", "update-platform-unsupported", ExitCodes.Error, format);
            }

            if (!installerSupported)
            {
                return WriteUpdateError(
                    "This copy is not running from its Inno Setup installation. The update was not downloaded; use the release page to update manually.",
                    "update-installation-unsupported",
                    ExitCodes.Error,
                    format);
            }

            if (!result.Release.HasInstaller)
            {
                return WriteUpdateError(
                    $"Release {result.LatestVersion} is missing the expected setup executable or matching .sha256 file.",
                    "update-assets-missing",
                    ExitCodes.Error,
                    format);
            }

            if (dryRun)
            {
                if (IsJson(format))
                {
                    EmitJson(new { action = "would-install", version = result.LatestVersion, releaseUrl = result.Release.ReleaseUrl });
                }
                else
                {
                    Console.WriteLine("Dry run: no files were downloaded and no installer was started.");
                }

                return ExitCodes.Success;
            }

            if (!Environment.UserInteractive)
            {
                return WriteUpdateError(
                    "Starting the update wizard requires an interactive Windows session; no installer was downloaded.",
                    "update-interactive-session-required",
                    ExitCodes.Error,
                    format);
            }

            if (!yes)
            {
                if (IsJson(format) || Console.IsInputRedirected || Console.IsOutputRedirected)
                {
                    return WriteUpdateError(
                        "Confirmation is required. Run interactively or pass --yes; the setup wizard remains cancelable.",
                        "update-confirmation-required",
                        ExitCodes.UsageOrAuthNeeded,
                        format);
                }

                bool confirmed = noAnsi
                    ? ConfirmUpdatePlain(result.LatestVersion)
                    : AnsiConsole.Confirm($"Install deco {result.LatestVersion} now? The setup wizard can be canceled.", defaultValue: false);
                if (!confirmed)
                {
                    if (IsJson(format))
                    {
                        EmitJson(new { action = "cancelled", version = result.LatestVersion });
                    }
                    else
                    {
                        Console.WriteLine("Update cancelled; the installed version is unchanged.");
                    }

                    return ExitCodes.Success;
                }
            }

            string stagingDirectory = Path.Combine(Path.GetTempPath(), "deco-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDirectory);
            string installerPath = Path.Combine(stagingDirectory, result.Release.InstallerName);
            string helperPath = Path.Combine(AppContext.BaseDirectory, "_installer", "apply-update.ps1");
            bool handedOff = false;
            try
            {
                if (!IsJson(format))
                {
                    Console.WriteLine("Downloading and verifying the update installer...");
                }

                await client.DownloadAndVerifyInstallerAsync(result.Release, installerPath, cancellationToken).ConfigureAwait(false);
                var attest = await new AttestationVerifier().VerifyAsync(installerPath, "Fettah010/deco", cancellationToken).ConfigureAwait(false);
                if (attest.Verified)
                {
                    if (!IsJson(format))
                    {
                        Console.WriteLine(attest.Detail);
                    }
                }
                else if (requireAttestation || !attest.Skipped)
                {
                    return WriteUpdateError(
                        $"Artifact attestation verification failed: {attest.Detail}",
                        "update-attestation-failed",
                        ExitCodes.Error,
                        format);
                }
                new PowerShellUpdateInstallerLauncher().LaunchAfterParentExit(
                    helperPath,
                    installerPath,
                    stagingDirectory,
                    Environment.ProcessId);
                handedOff = true;

                if (IsJson(format))
                {
                    EmitJson(new { action = "installer-started", version = result.LatestVersion, releaseUrl = result.Release.ReleaseUrl });
                }
                else
                {
                    Console.WriteLine("The installer was verified and will open after deco exits. You can cancel the setup wizard.");
                }

                return ExitCodes.Success;
            }
            finally
            {
                if (!handedOff && Directory.Exists(stagingDirectory))
                {
                    Directory.Delete(stagingDirectory, recursive: true);
                }
            }
        }
        catch (DecoException ex)
        {
            return WriteUpdateError(ex.Message, ex.Reason, ex.ExitCode, format);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return WriteUpdateError("Update check or download was canceled; no installer was started.", "update-cancelled", ExitCodes.Error, format);
        }
    }

    private static bool ConfirmUpdatePlain(string version)
    {
        Console.Write($"Install deco {version} now? The setup wizard can be canceled. [y/N]: ");
        string? answer = Console.ReadLine();
        return string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase)
            || string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsJson(string format) => string.Equals(format, "json", StringComparison.OrdinalIgnoreCase);

    private static int WriteUpdateError(string message, string reason, int exitCode, string format)
    {
        if (IsJson(format))
        {
            EmitJson(new { error = message, reason });
        }
        else
        {
            Console.Error.WriteLine($"Error: {message}");
        }

        return exitCode;
    }
}
