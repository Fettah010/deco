using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class SandboxGuestTests
{
    [Fact]
    public void Bootstrap_MatchesGuestScript()
    {
        AssertScriptMatchesConst("capture.ps1", SandboxGuest.Bootstrap);
    }

    [Fact]
    public void Diagnose_MatchesGuestScript()
    {
        AssertScriptMatchesConst("diagnose.ps1", SandboxGuest.Diagnose);
    }

    private static void AssertScriptMatchesConst(string file, string value)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? script = null;
        while (dir is not null && script is null)
        {
            string cand = Path.Combine(dir.FullName, "guest", file);
            if (File.Exists(cand))
            {
                script = cand;
            }

            dir = dir.Parent;
        }

        Assert.True(script is not null, $"guest/{file} not found above test binaries.");
        static string Norm(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        Assert.Equal(Norm(File.ReadAllText(script!)), Norm(value));
    }
}
