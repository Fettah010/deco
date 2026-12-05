using System.Diagnostics;
using Microsoft.Win32;
using DevCli.Core;

namespace DevCli.Infrastructure;

public interface IUpdateInstallationLocator
{
    bool IsCurrentInnoSetupInstall(string executableDirectory);
}

public sealed class InnoSetupInstallationLocator : IUpdateInstallationLocator
{
    public const string AppId = "{C7FBE6B5-A8D0-4C6C-A5C2-75D3B4BB9F01}";
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1";

    public bool IsCurrentInnoSetupInstall(string executableDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: false);
        string? installLocation = key?.GetValue("InstallLocation") as string;
        if (string.IsNullOrWhiteSpace(installLocation))
        {
            return false;
        }

        string registeredPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installLocation));
        string currentPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(executableDirectory));
        return string.Equals(registeredPath, currentPath, StringComparison.OrdinalIgnoreCase);
    }
}

public interface IUpdateInstallerLauncher
{
    void LaunchAfterParentExit(string helperPath, string installerPath, string stagingDirectory, int parentProcessId);
}

public sealed class PowerShellUpdateInstallerLauncher : IUpdateInstallerLauncher
{
    public void LaunchAfterParentExit(string helperPath, string installerPath, string stagingDirectory, int parentProcessId)
    {
        if (!File.Exists(helperPath) || !File.Exists(installerPath) || !Directory.Exists(stagingDirectory))
        {
            throw new DecoException("The verified update handoff files are missing.", "update-launch-failed");
        }

        string powershell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        if (!File.Exists(powershell))
        {
            throw new DecoException("Windows PowerShell is unavailable; the update installer was not started.", "update-launch-failed");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = powershell,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(helperPath);
        startInfo.ArgumentList.Add("-ParentProcessId");
        startInfo.ArgumentList.Add(parentProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-InstallerPath");
        startInfo.ArgumentList.Add(installerPath);
        startInfo.ArgumentList.Add("-CleanupDirectory");
        startInfo.ArgumentList.Add(stagingDirectory);

        try
        {
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                throw new DecoException("Windows could not start the update handoff.", "update-launch-failed");
            }
        }
        catch (DecoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DecoException($"Could not start the update handoff: {ex.Message}", "update-launch-failed");
        }
    }
}
