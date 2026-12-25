using Rdpg.Runtime.Tests.Generated.ReviewParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

public sealed class ReviewSemanticsTests
{
#pragma verifies RDPG-RECOVERY-018(1), RDPG-RECOVERY-018(2), RDPG-RECOVERY-018(3)
    [Theory]
    [InlineData("And", "Pair")]
    [InlineData("Or", "OrGuard")]
    [InlineData("Sequence", "SequenceGuard")]
    [InlineData("Trial", "TrialGuard")]
    [InlineData("Limited", "Pair")]
    [InlineData("Unlimited", "UnlimitedGuard")]
    [InlineData("Not", "NotGuard")]
    public void GuardsUseOneStartCursorAndOnlyAtomsAdvance(string marker, string chosen)
    {
        var sink = Parse(marker, "A", "B");
        Assert.Empty(sink.Problems);
        Assert.Contains("Start " + chosen, sink.Events);
        Assert.Equal(4, sink.Consumed.Count);
    }

#pragma verifies RDPG-ANALYSIS-017(1), RDPG-ANALYSIS-017(2)
    [Theory]
    [InlineData("Minus A Caret A", "(Expr Minus (Expr (Atom A) Caret (Atom A)))")]
    [InlineData("Minus A Bang", "(Expr Minus (Expr (Atom A) Bang))")]
    [InlineData("Minus A LeftParen RightParen", "(Expr Minus (Expr (Atom A) (Call LeftParen RightParen)))")]
    [InlineData("A Plus A Plus A", "(Expr (Expr (Atom A) Plus (Atom A)) Plus (Atom A))")]
    [InlineData("A Caret A Caret A", "(Expr (Atom A) Caret (Expr (Atom A) Caret (Atom A)))")]
    [InlineData("A Plus A Bang", "(Expr (Expr (Atom A) Plus (Atom A)) Bang)")]
    [InlineData("A Caret A Bang", "(Expr (Atom A) Caret (Expr (Atom A) Bang))")]
    public void MixedFixityTiesUseInclusiveContinuationAndFixityThresholds(string tokens, string tree)
    {
        var sink = Parse(["ExprMarker", .. tokens.Split(' ')]);
        Assert.Empty(sink.Problems);
        Assert.Equal("(Start (Expression ExprMarker " + tree + ") EndOfInput)", sink.Tree());
    }

    private static RecordingSink<TokenKind, NodeKind> Parse(params string[] kinds)
    {
        var tokens = kinds.Select((kind, index) => new LexToken((ushort)Enum.Parse<TokenKind>(kind), index, 1)).ToList();
        tokens.Add(new LexToken((ushort)TokenKind.EndOfInput, kinds.Length, 0));
        var sink = new RecordingSink<TokenKind, NodeKind>();
        new ReviewParser(new TokenBuffer([.. tokens], (ushort)TokenKind.EndOfInput), sink).Parse();
        return sink;
    }
}
