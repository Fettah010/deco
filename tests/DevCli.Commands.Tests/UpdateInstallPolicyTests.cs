using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class UpdateInstallPolicyTests
{
    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(true, false, true, false)]
    public void ShouldInstall_RespectsCheckModeAndInstallationSupport(
        bool checkOnly,
        bool installRequested,
        bool installerSupported,
        bool expected)
    {
        Assert.Equal(expected, UpdateInstallPolicy.ShouldInstall(checkOnly, installRequested, installerSupported));
    }
}
