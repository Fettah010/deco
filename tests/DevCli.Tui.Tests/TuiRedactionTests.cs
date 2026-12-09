using DevCli.Tui.Diagnostics;

namespace DevCli.Tui.Tests;

public sealed class TuiRedactionTests
{
    [Theory]
    [InlineData("store submit --msixupload app.msixupload --token abc123", "--token ***")]
    [InlineData("deco store portal --client-secret \"s3cr3t value\"", "--client-secret ***")]
    [InlineData("deco msstore configure --api-key=abcdef", "--api-key=***")]
    public void Masks_secret_option_values(string input, string expectedFragment)
    {
        string redacted = TuiRedaction.Redact(input);

        Assert.Contains(expectedFragment, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cr3t", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Masks_environment_style_secrets()
    {
        string redacted = TuiRedaction.Redact("AZURE_DEVOPS_PAT=verysecretvalue deco build msix");

        Assert.DoesNotContain("verysecretvalue", redacted, StringComparison.Ordinal);
        Assert.Contains("AZURE_DEVOPS_PAT=***", redacted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ghp_0123456789abcdefghij")]
    [InlineData("github_pat_11ABCDEFG0abcdefghijkl")]
    [InlineData("sk-abcdefghijklmnop")]
    public void Masks_bare_tokens(string token)
    {
        Assert.DoesNotContain(token, TuiRedaction.Redact("upload " + token), StringComparison.Ordinal);
    }

    [Fact]
    public void Leaves_ordinary_commands_alone()
    {
        const string input = "deco store pricing --app-id 9NBLGGH4R315 --format table";

        Assert.Equal(input, TuiRedaction.Redact(input));
    }

    [Fact]
    public void Null_and_empty_are_safe()
    {
        Assert.Equal(string.Empty, TuiRedaction.Redact(null));
        Assert.Equal(string.Empty, TuiRedaction.Redact(string.Empty));
    }
}
