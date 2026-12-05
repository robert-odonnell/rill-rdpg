using Rdpg.Core.Text;
using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

public sealed class SourceTextTests
{
    [Fact]
    public void Line_numbers_are_one_based()
    {
        var text = new SourceText("alpha\nbeta\ngamma");
        Assert.Equal(1, text.LineOf(0));
        Assert.Equal(2, text.LineOf(6));
        Assert.Equal(3, text.LineOf(11));
    }

    [Fact]
    public void Slice_returns_the_exact_span()
    {
        var text = new SourceText("alpha\nbeta");
        Assert.Equal("beta", text.Slice(new SourceSpan(6, 4)));
    }

    [Fact]
    public void Doc_comment_above_collects_the_contiguous_slash_block()
    {
        const string src = "// first line\n// second line\nModule = X ;";
        var text = new SourceText(src);
        var doc = text.DocCommentAbove(src.IndexOf("Module", StringComparison.Ordinal));

        Assert.Equal("first line second line", doc);
    }

    [Fact]
    public void Doc_comment_above_stops_at_a_blank_line()
    {
        const string src = "// detached\n\n// attached\nModule = X ;";
        var text = new SourceText(src);
        var doc = text.DocCommentAbove(src.IndexOf("Module", StringComparison.Ordinal));

        Assert.Equal("attached", doc);
    }

    [Fact]
    public void Doc_comment_above_is_empty_when_there_is_no_comment()
    {
        const string src = "Module = X ;";
        var text = new SourceText(src);
        Assert.Equal("", text.DocCommentAbove(0));
    }

    [Fact]
    public void Trim_trailing_whitespace_shrinks_a_span_to_its_real_extent()
    {
        // Rdpg spans run to the next token's start, so a declaration's span swallows the newline
        // and indentation after it. Hashing that trivia would make a declaration's SourceHash
        // sensitive to edits between declarations.
        const string src = "A = X ;\n\n  B = Y ;";
        var text = new SourceText(src);

        var trimmed = text.TrimTrailingWhitespace(new SourceSpan(0, src.IndexOf('B')));

        Assert.Equal("A = X ;", text.Slice(trimmed));
        Assert.Equal(1, text.LineOf(trimmed.End));
    }

    [Fact]
    public void Trim_trailing_whitespace_tolerates_an_all_whitespace_span()
    {
        var text = new SourceText("   \n  ");
        var trimmed = text.TrimTrailingWhitespace(new SourceSpan(0, 6));

        Assert.Equal(0, trimmed.Length);
        Assert.Equal("", text.Slice(trimmed));
    }

    [Fact]
    public void Normalize_whitespace_collapses_runs_and_truncates()
    {
        Assert.Equal("a b c", SourceText.NormalizeWhitespace("a  \n  b\t\tc"));
        Assert.Equal("abcde...", SourceText.NormalizeWhitespace("abcdefghij", maxLength: 5));
    }

    [Fact]
    public void Spec_comments_parse_keys_and_default_kind()
    {
        var links = SpecComments.Parse("// spec: LANG-GRAM-008", isTest: false);
        var link = Assert.Single(links);
        Assert.Equal("LANG-GRAM-008", link.RuleKey);
        Assert.Equal("implements", link.Kind);
    }

    [Fact]
    public void Spec_comments_honor_an_explicit_kind_suffix()
    {
        var links = SpecComments.Parse("// spec: LANG-GRAM-003 (kind: related-to)", isTest: false);
        Assert.Equal("related-to", Assert.Single(links).Kind);
    }
}
