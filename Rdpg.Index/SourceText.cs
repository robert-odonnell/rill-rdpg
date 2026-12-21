using System.Text;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;

namespace Rdpg.Index;

/// <summary>
/// Raw-text services the AST cannot provide. Rdpg's lexer treats `//` and `/* */` as trivia and
/// drops them before any token is produced, so doc summaries and `// spec:` annotations have to
/// be recovered by scanning the original source backwards from a declaration's start offset.
/// </summary>
public sealed class SourceText
{
    private readonly string _text;
    private readonly int[] _lineStarts;

    public SourceText(string text)
    {
        _text = text;
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                starts.Add(i + 1);
        }

        _lineStarts = [.. starts];
    }

    /// <summary>One-based line number containing <paramref name="offset"/>.</summary>
    public int LineOf(int offset)
    {
        var index = Array.BinarySearch(_lineStarts, offset);
        return index >= 0 ? index + 1 : ~index;
    }

    public string Slice(SourceSpan span)
    {
        var start = Math.Clamp(span.Start, 0, _text.Length);
        var length = Math.Clamp(span.Length, 0, _text.Length - start);
        return _text.Substring(start, length);
    }

    /// <summary>
    /// <paramref name="span"/> cut back to the end of its own last token.
    ///
    /// Rdpg's AST spans run to the start of the NEXT token, so a declaration's span swallows the
    /// whitespace and the comments between it and the next declaration - often the next one's
    /// leading comment. Left alone that inflates EndLine (a one-line token definition reports
    /// two), puts the comment in the signature, and folds the text between declarations into the
    /// hashed slice, so editing the comment above one production would change the previous one's
    /// SourceHash and spuriously stale every rule link pinned to it. The span is lexed with
    /// rdpg's own lexer, which skips exactly the trivia the grammar language defines
    /// (RDPG-GRAMMAR-002(1)).
    /// </summary>
    public SourceSpan TrimTrailingTrivia(SourceSpan span)
    {
        var start = Math.Clamp(span.Start, 0, _text.Length);
        var end = Math.Clamp(span.End, start, _text.Length);
        var lexer = new Lexer(_text.AsMemory(start, end - start), new StringInterner());
        var last = 0;
        for (var token = lexer.Next(); token is not EndOfFileToken; token = lexer.Next())
            last = token.Span.End;

        return new SourceSpan(start, last);
    }

    /// <summary>
    /// The contiguous run of `//` comment lines immediately above <paramref name="offset"/>,
    /// joined into one space-separated summary. A blank line breaks the run, so only a comment
    /// block genuinely attached to the declaration is collected. Returns the comment text with
    /// markers stripped; callers needing the unstripped block for
    /// <see cref="SpecComments.Parse"/> should use <see cref="DocCommentBlockAbove"/>.
    /// </summary>
    public string DocCommentAbove(int offset)
    {
        var lines = DocCommentBlockAbove(offset);
        var parts = lines
            .Select(line => line.TrimStart('/').Trim())
            .Where(line => line.Length > 0);
        return string.Join(" ", parts);
    }

    /// <summary>
    /// The same contiguous `//` run as <see cref="DocCommentAbove"/>, returned as raw lines
    /// (markers intact) so <see cref="SpecComments.Parse"/> can apply its own line-oriented
    /// grammar to them.
    /// </summary>
    public IReadOnlyList<string> DocCommentBlockAbove(int offset)
    {
        var startOfDecl = Math.Clamp(offset, 0, _text.Length);
        var before = _text[..startOfDecl];
        var lines = before.ReplaceLineEndings("\n").Split('\n');

        // The final element is the partial line the declaration itself starts on; skip it.
        var collected = new List<string>();
        for (var i = lines.Length - 2; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                collected.Add(line);
                continue;
            }

            break;
        }

        collected.Reverse();
        return collected;
    }

    public static string NormalizeWhitespace(string s, int maxLength = 200)
    {
        var builder = new StringBuilder(s.Length);
        var pendingSpace = false;
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        var normalized = builder.ToString();
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength] + "...";
    }
}
