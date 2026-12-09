using DevCli.Tui.Diagnostics;

namespace DevCli.Tui.Tests;

public sealed class TuiClipboardTests
{
    [Fact]
    public void Copy_redacts_secrets_before_they_reach_the_clipboard()
    {
        string? copied = null;
        bool ok = TuiClipboard.TryCopy(
            "deco build msix --cert-password hunter2 token=ghp_1234567890abcdef",
            text => { copied = text; return true; },
            supported: true);

        Assert.True(ok);
        Assert.NotNull(copied);
        Assert.DoesNotContain("hunter2", copied, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", copied, StringComparison.Ordinal);
        Assert.Contains("***", copied, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsupported_clipboard_never_calls_the_setter()
    {
        int calls = 0;
        bool ok = TuiClipboard.TryCopy("anything", _ => { calls++; return true; }, supported: false);

        Assert.False(ok);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Empty_text_and_throwing_clipboard_fail_cleanly()
    {
        Assert.False(TuiClipboard.TryCopy("", _ => true, supported: true));
        Assert.False(TuiClipboard.TryCopy(null, _ => true, supported: true));
        Assert.False(TuiClipboard.TryCopy("x", _ => throw new InvalidOperationException("boom"), supported: true));
        Assert.False(TuiClipboard.TryCopy("x", _ => false, supported: true));
    }
}
