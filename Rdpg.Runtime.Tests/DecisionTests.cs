using Xunit;
using Guarded = Rdpg.Runtime.Tests.Generated.GuardedDecisionParser;
using Lookahead = Rdpg.Runtime.Tests.Generated.LookaheadParser;

namespace Rdpg.Runtime.Tests;

// lookahead-k-runtime.ebnf and guarded-decision-runtime.ebnf: decisions over
// several tokens, @newline, @virtual rules, and conditional candidates.
public sealed class DecisionTests
{
#pragma verifies RDPG-ANALYSIS-014(1), RDPG-ANALYSIS-014(2), RDPG-ANALYSIS-014(3)
    [Theory]
    [InlineData("a b c ;")]
    [InlineData("a b d ;")]
    [InlineData("a c ;")]
    [InlineData("b ;")]
    [InlineData("f a a a b ;")]
    [InlineData("f a a a c ;")]
    [InlineData("t a")]
    [InlineData("t a b")]
    public void SeveralTokensOfLookaheadDecide(string input)
    {
        var kinds = input.Split(' ').Select(LookaheadKind).ToArray();
        var sink = ParseLookahead(kinds);

        Assert.Empty(sink.Problems);
        Assert.Equal(kinds, sink.Consumed.Select(token => (Lookahead.TokenKind)token.Kind).Where(kind => kind != Lookahead.TokenKind.EndOfInput));
    }

#pragma verifies RDPG-ANALYSIS-014(3)
    [Fact]
    public void LookaheadNoProductionClaimsIsRejected()
    {
        var sink = ParseLookahead([.. "a b a ;".Split(' ').Select(LookaheadKind)]);

        Assert.NotEmpty(sink.Problems);
    }

#pragma verifies RDPG-ANALYSIS-005(1)
    [Theory]
    [InlineData("[ ]", true)]
    [InlineData("[ a ]", true)]
    [InlineData("[ a , ]", true)]
    [InlineData("[ a , a , a ]", true)]
    [InlineData("[ a , a , ]", true)]
    [InlineData("[ a , , ]", false)]
    [InlineData("[ a , a , , ]", false)]
    [InlineData("[ , ]", false)]
    public void ASeparatedListTakesAtMostOneTrailingSeparator(string input, bool accepted)
    {
        var sink = ParseLookahead([.. input.Split(' ').Select(LookaheadKind)]);

        Assert.Equal(accepted, sink.Problems.Count == 0);
    }

#pragma verifies RDPG-ANALYSIS-005(1), RDPG-ANALYSIS-005(2)
    [Fact]
    public void ALongSeparatedListIsOneLoop()
    {
        string[] items = [.. Enumerable.Range(0, 1024).SelectMany(_ => new[] { "a", "," })];
        var sink = ParseLookahead([.. new[] { "[" }.Concat(items).Append("]").Select(LookaheadKind)]);

        Assert.Empty(sink.Problems);
        Assert.Equal(2048, sink.Consumed.Count(token => (Lookahead.TokenKind)token.Kind is Lookahead.TokenKind.A or Lookahead.TokenKind.Comma));
        // One Items node holds every item: the repeat is a loop, not a rule that calls itself.
        Assert.Single(sink.Finished, node => node.Kind == Lookahead.NodeKind.Items);
        Assert.All(sink.Finished, node => Assert.True(node.Kind is Lookahead.NodeKind.Items or Lookahead.NodeKind.Start, node.Kind.ToString()));
    }

#pragma verifies RDPG-GRAMMAR-008(4), RDPG-GRAMMAR-010(2), RDPG-ANALYSIS-005(3), RDPG-ANALYSIS-013(5), RDPG-ANALYSIS-013(6), RDPG-ANALYSIS-015(1), RDPG-ANALYSIS-015(2), RDPG-RECOVERY-013(4)
    [Theory]
    [InlineData("a line break ends a statement", true, "Identifier", "\nIdentifier")]
    [InlineData("no statement end on one line", false, "Identifier", "Identifier")]
    [InlineData("a closing brace ends a statement", true, "LeftBrace", "Identifier", "RightBrace")]
    [InlineData("return then a line break returns nothing", true, "Return", "\nIdentifier")]
    [InlineData("return with a value", true, "Return", "Identifier", "Semicolon")]
    [InlineData("postfix increment on one line", true, "Identifier", "PlusPlus", "Semicolon")]
    [InlineData("postfix increment does not cross a line break", false, "Identifier", "\nPlusPlus")]
    [InlineData("labelled statement", true, "Identifier", "Colon", "Identifier", "Semicolon")]
    [InlineData("arrow function", true, "LeftParen", "Identifier", "Comma", "Identifier", "RightParen", "FatArrow", "Identifier", "Semicolon")]
    [InlineData("arrow function with the other arrow", true, "LeftParen", "Identifier", "RightParen", "ThinArrow", "Identifier", "Semicolon")]
    [InlineData("parenthesised expression", true, "LeftParen", "Identifier", "RightParen", "Semicolon")]
    [InlineData("list with a trailing separator", true, "LeftBracket", "Identifier", "Semicolon", "Identifier", "Comma", "RightBracket", "Semicolon")]
    [InlineData("list without a trailing separator", true, "LeftBracket", "Identifier", "Comma", "Identifier", "RightBracket", "Semicolon")]
    public void GuardedDecisionsChooseAsTheGrammarSays(string scenario, bool accepted, params string[] tokens)
    {
        var lexed = new List<LexToken>();
        foreach (var token in tokens)
        {
            var kind = Enum.Parse<Guarded.TokenKind>(token.TrimStart('\n'));
            lexed.Add(new LexToken((ushort)kind, lexed.Count, 1, NewlineBefore: token.StartsWith('\n')));
        }

        lexed.Add(new LexToken((ushort)Guarded.TokenKind.EndOfInput, lexed.Count, 0));
        var sink = new RecordingSink<Guarded.TokenKind, Guarded.NodeKind>();
        new Guarded.GuardedDecisionParser(new TokenBuffer([.. lexed], (ushort)Guarded.TokenKind.EndOfInput), sink).Parse();

        if (accepted)
        {
            Assert.True(sink.Problems.Count == 0, scenario);
            Assert.True(sink.SkippedTokens.Count == 0, scenario);
            Assert.Equal(Guarded.TokenKind.EndOfInput, (Guarded.TokenKind)sink.Consumed[^1].Kind);
        }
        else
        {
            Assert.True(sink.Problems.Count > 0, scenario);
        }
    }

    private static Lookahead.TokenKind LookaheadKind(string spelling) => spelling switch
    {
        "a" => Lookahead.TokenKind.A,
        "b" => Lookahead.TokenKind.B,
        "c" => Lookahead.TokenKind.C,
        "d" => Lookahead.TokenKind.D,
        "f" => Lookahead.TokenKind.FourMarker,
        "t" => Lookahead.TokenKind.TailMarker,
        ";" => Lookahead.TokenKind.Semicolon,
        "[" => Lookahead.TokenKind.LeftBracket,
        "]" => Lookahead.TokenKind.RightBracket,
        "," => Lookahead.TokenKind.Comma,
        _ => throw new ArgumentException(spelling, nameof(spelling))
    };

    private static RecordingSink<Lookahead.TokenKind, Lookahead.NodeKind> ParseLookahead(Lookahead.TokenKind[] kinds)
    {
        var tokens = kinds
            .Select((kind, index) => new LexToken((ushort)kind, index, 1))
            .Append(new LexToken((ushort)Lookahead.TokenKind.EndOfInput, kinds.Length, 0))
            .ToArray();
        var sink = new RecordingSink<Lookahead.TokenKind, Lookahead.NodeKind>();
        new Lookahead.LookaheadParser(new TokenBuffer(tokens, (ushort)Lookahead.TokenKind.EndOfInput), sink).Parse();
        return sink;
    }
}
