namespace DevCli.Core;

public static class CliPaths
{
    public static string DefaultPortalProfileDir(string appId) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appId, "portal-profile");

    public static string DefaultPartnerAuthCachePath(string appId) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appId, "partner-auth.dat");

    public static string WindowsSandboxExe =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsSandbox.exe");
}
