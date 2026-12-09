using DevCli.Tui.Commands;

namespace DevCli.Tui.Tests;

public sealed class CommandLineTokenizerTests
{
    [Fact]
    public void Splits_whitespace_separated_tokens()
    {
        Assert.True(CommandLineTokenizer.TryTokenize("doctor --workflow basic", out var tokens, out string error));
        Assert.Equal(string.Empty, error);
        Assert.Equal(["doctor", "--workflow", "basic"], tokens);
    }

    [Fact]
    public void Keeps_quoted_values_together()
    {
        Assert.True(CommandLineTokenizer.TryTokenize("build msix --output \"C:\\a b\\out\"", out var tokens, out _));
        Assert.Equal("C:\\a b\\out", tokens[^1]);
    }

    [Fact]
    public void Backslash_escapes_quote_and_backslash_inside_quotes()
    {
        Assert.True(CommandLineTokenizer.TryTokenize("\"say \\\"hi\\\"\" \"a\\\\b\"", out var tokens, out _));
        Assert.Equal(["say \"hi\"", "a\\b"], tokens);
    }

    [Fact]
    public void Windows_paths_keep_single_backslashes()
    {
        Assert.True(CommandLineTokenizer.TryTokenize("\"D:\\Users\\Morgan\\repo\"", out var tokens, out _));
        Assert.Equal("D:\\Users\\Morgan\\repo", tokens[0]);
    }

    [Fact]
    public void Unterminated_quote_is_an_error_not_a_guess()
    {
        Assert.False(CommandLineTokenizer.TryTokenize("store pricing --set \"FR", out var tokens, out string error));
        Assert.Empty(tokens);
        Assert.Contains("Unterminated quote", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_input_yields_no_tokens()
    {
        Assert.True(CommandLineTokenizer.TryTokenize("   ", out var tokens, out _));
        Assert.Empty(tokens);
    }

    [Theory]
    [InlineData("simple")]
    [InlineData("with space")]
    [InlineData("quote\"inside")]
    [InlineData("trailing\\")]
    [InlineData("C:\\Code\\My App")]
    [InlineData("")]
    public void FormatToken_round_trips(string token)
    {
        string formatted = CommandLineTokenizer.FormatToken(token);
        Assert.True(CommandLineTokenizer.TryTokenize(formatted, out var tokens, out string error));
        Assert.Equal(string.Empty, error);
        Assert.Equal([token], tokens);
    }

    [Fact]
    public void Quotes_are_not_interpreted_as_a_shell()
    {
        // No shell metacharacter expansion: everything is literal text.
        Assert.True(CommandLineTokenizer.TryTokenize("build msix --note \"$(rm -rf /) | && ;\"", out var tokens, out _));
        Assert.Equal("$(rm -rf /) | && ;", tokens[^1]);
    }
}
