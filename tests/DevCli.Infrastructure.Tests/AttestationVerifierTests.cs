using DevCli.Core;
using DevCli.Infrastructure;

namespace DevCli.Infrastructure.Tests;

public sealed class AttestationVerifierTests : IDisposable
{
    private readonly string _tmp;

    public AttestationVerifierTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-attest-" + Guid.NewGuid().ToString("N"));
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
    public void BuildGhVerifyArgs_FormatsExpectedArguments()
    {
        var args = AttestationVerifier.BuildGhVerifyArgs(@"C:\tmp\deco.exe", "Fettah010/deco");
        Assert.Equal(["attestation", "verify", @"C:\tmp\deco.exe", "--repo", "Fettah010/deco"], args);
    }

    [Fact]
    public async Task VerifyAsync_SkipsWhenGhMissing()
    {
        string file = Path.Combine(_tmp, "deco-setup.exe");
        File.WriteAllBytes(file, [1, 2, 3]);
        var runner = new FakeRunner((_, _) => FakeRunner.Ok());
        var verifier = new AttestationVerifier(runner, [_tmp]);

        var result = await verifier.VerifyAsync(file, "Fettah010/deco");

        Assert.False(result.Verified);
        Assert.True(result.Skipped);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task VerifyAsync_VerifiesWhenGhSucceeds_AndFailsWhenGhFails()
    {
        string file = Path.Combine(_tmp, "deco-setup.exe");
        File.WriteAllBytes(file, [1, 2, 3]);
        string ghExe = Path.Combine(_tmp, OperatingSystem.IsWindows() ? "gh.exe" : "gh");
        File.WriteAllBytes(ghExe, []);

        var okRunner = new FakeRunner((_, _) => FakeRunner.Ok("Verification succeeded!"));
        var okResult = await new AttestationVerifier(okRunner, [_tmp]).VerifyAsync(file, "Fettah010/deco");
        Assert.True(okResult.Verified);
        Assert.False(okResult.Skipped);

        var failRunner = new FakeRunner((_, _) => new ProcessResult(1, string.Empty, "no attestations found", TimeSpan.Zero));
        var failResult = await new AttestationVerifier(failRunner, [_tmp]).VerifyAsync(file, "Fettah010/deco");
        Assert.False(failResult.Verified);
        Assert.False(failResult.Skipped);
        Assert.Contains("no attestations found", failResult.Detail);
    }
}
