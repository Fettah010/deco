using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class SdkToolsTests : IDisposable
{
    private readonly string _tmp;

    public SdkToolsTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-sdk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tmp, recursive: true);
        }
        catch
        {
        }
    }

    [Fact]
    public void Find_PrefersNewestKitsVersion()
    {
        string kits = Path.Combine(_tmp, "Kits");
        Directory.CreateDirectory(Path.Combine(kits, "10.0.10000.0", "x64"));
        Directory.CreateDirectory(Path.Combine(kits, "10.0.28000.0", "x64"));
        File.WriteAllText(Path.Combine(kits, "10.0.10000.0", "x64", "makeappx.exe"), "x");
        string newest = Path.Combine(kits, "10.0.28000.0", "x64", "makeappx.exe");
        File.WriteAllText(newest, "x");

        Assert.Equal(newest, SdkTools.Find("makeappx", [kits], []));
    }

    [Fact]
    public void Find_ReturnsNull_WhenMissing()
    {
        Assert.Null(SdkTools.Find("makeappx", [Path.Combine(_tmp, "nope")], []));
    }

    [Fact]
    public void Find_ChecksPathFirst()
    {
        string bin = Path.Combine(_tmp, "bin");
        Directory.CreateDirectory(bin);
        string onPath = Path.Combine(bin, "signtool.exe");
        File.WriteAllText(onPath, "x");

        Assert.Equal(onPath, SdkTools.Find("signtool", [Path.Combine(_tmp, "nope")], [bin]));
    }
}
