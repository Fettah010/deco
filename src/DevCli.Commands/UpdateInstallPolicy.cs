namespace DevCli.Commands;

public static class UpdateInstallPolicy
{
    public static bool ShouldInstall(bool checkOnly, bool installRequested, bool installerSupported) =>
        !checkOnly && (installRequested || installerSupported);
}
