using Rdpg.Runtime.Tests.Generated.SplitGuardRecoveryParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

// generated-runtime.ebnf: nested splits, exact part spans, guards that split
// and roll back, and recovery inside composites and repetitions.
public sealed class SplitGuardRecoveryTests
{
#pragma verifies RDPG-RECOVERY-012(1), RDPG-RECOVERY-012(3), RDPG-CONFORM-008(1)
    [Fact]
    public void NestedSplitScopesReadAClosingCompositeAsParts()
    {
        var run = Parse(
            parser => parser.Parse_Nested(),
            Token(TokenKind.NestedMarker, 0, 1),
            Token(TokenKind.Less, 1, 2),
            Token(TokenKind.Less, 2, 3),
            Token(TokenKind.Identifier, 3, 7),
            Token(TokenKind.ShiftRight, 7, 9),
            Token(TokenKind.EndOfInput, 9, 9));

        Assert.Equal(0, run.Parser.SplitDepth);
        Assert.False(run.Parser.InsidePart);
        AssertParts(run, TokenKind.ShiftRight, (TokenKind.Greater, 0, 7, 8), (TokenKind.Greater, 1, 8, 9));
    }

#pragma verifies RDPG-RECOVERY-012(1)
    [Theory]
    [InlineData("GreaterEqualMarker", "GreaterEqual", "Greater Equal")]
    [InlineData("ShiftRightMarker", "ShiftRight", "Greater Greater")]
    [InlineData("ShiftRightEqualMarker", "ShiftRightEqual", "Greater Greater Equal")]
    public void EachPartHasItsExactSpan(string markerName, string compositeName, string partNames)
    {
        var marker = Enum.Parse<TokenKind>(markerName);
        var composite = Enum.Parse<TokenKind>(compositeName);
        var parts = partNames.Split(' ').Select(Enum.Parse<TokenKind>).ToArray();
        var run = Parse(
            parser => parser.Parse(),
            Token(marker, 10, 11),
            Token(composite, 11, 11 + parts.Length),
            Token(TokenKind.EndOfInput, 11 + parts.Length, 11 + parts.Length));

        AssertParts(run, composite, [.. parts.Select((part, index) => (part, index, 11 + index, 12 + index))]);
        Assert.Empty(run.Sink.Problems);
    }

#pragma verifies RDPG-RECOVERY-012(4)
    [Fact]
    public void OperatorsOutsideEverySplitReadWhole()
    {
        var run = Parse(
            parser => parser.Parse_UnsplitOperators(),
            Token(TokenKind.UnsplitMarker, 0, 1),
            Token(TokenKind.GreaterEqual, 1, 3),
            Token(TokenKind.ShiftRight, 3, 5),
            Token(TokenKind.ShiftRightEqual, 5, 8),
            Token(TokenKind.EndOfInput, 8, 8));

        Assert.Equal(
            [(TokenKind.GreaterEqual, -1, 1, 3), (TokenKind.ShiftRight, -1, 3, 5), (TokenKind.ShiftRightEqual, -1, 5, 8)],
            run.Sink.Consumed.Skip(1).Take(3).Select(token => ((TokenKind)token.Kind, token.Part, token.Start, token.End)));
    }

#pragma verifies RDPG-RECOVERY-013(5), RDPG-CONFORM-008(1)
    [Fact]
    public void AFailedGuardMovesNothingAndReportsNothing()
    {
        var run = Parse(
            parser => parser.Parse_Expr(),
            Token(TokenKind.Identifier, 0, 1),
            Token(TokenKind.Less, 1, 2),
            Token(TokenKind.Identifier, 2, 3),
            Token(TokenKind.GreaterEqual, 3, 5),
            Token(TokenKind.EndOfInput, 5, 5));

        Assert.Equal(1, run.Parser.Position);
        Assert.Equal([TokenKind.Identifier], run.Sink.Consumed.Select(token => (TokenKind)token.Kind));
        Assert.False(run.Parser.InsidePart);
        Assert.Equal(0, run.Parser.SplitDepth);
        Assert.Empty(run.Sink.Problems);
    }

#pragma verifies RDPG-RECOVERY-013(3), RDPG-CONFORM-008(1)
    [Fact]
    public void ASucceedingGuardIsFollowedByOneConsumingParse()
    {
        var run = Parse(
            parser => parser.Parse_Expr(),
            Token(TokenKind.Identifier, 0, 1),
            Token(TokenKind.Less, 1, 2),
            Token(TokenKind.Identifier, 2, 5),
            Token(TokenKind.Less, 5, 6),
            Token(TokenKind.Identifier, 6, 7),
            Token(TokenKind.ShiftRight, 7, 9),
            Token(TokenKind.LeftParenthesis, 9, 10),
            Token(TokenKind.RightParenthesis, 10, 11),
            Token(TokenKind.EndOfInput, 11, 11));

        Assert.Equal(8, run.Parser.Position);
        Assert.Equal(9, run.Sink.Consumed.Count);
        AssertParts(run, TokenKind.ShiftRight, (TokenKind.Greater, 0, 7, 8), (TokenKind.Greater, 1, 8, 9));
        Assert.False(run.Parser.InsidePart);
        Assert.Equal(0, run.Parser.SplitDepth);
    }

#pragma verifies RDPG-RECOVERY-012(4)
    [Fact]
    public void ASuffixParsesOutsideItsGuardsSplit()
    {
        var run = Parse(
            parser => parser.Parse_Expr(),
            Token(TokenKind.Identifier, 0, 1),
            Token(TokenKind.Less, 1, 2),
            Token(TokenKind.Identifier, 2, 3),
            Token(TokenKind.Greater, 3, 4),
            Token(TokenKind.LeftParenthesis, 4, 5),
            Token(TokenKind.GreaterEqual, 5, 7),
            Token(TokenKind.RightParenthesis, 7, 8),
            Token(TokenKind.EndOfInput, 8, 8));

        Assert.Equal(7, run.Parser.Position);
        AssertParts(run, TokenKind.GreaterEqual, (TokenKind.GreaterEqual, -1, 5, 7));
    }

#pragma verifies RDPG-RECOVERY-013(3)
    [Fact]
    public void AGuardsTrialParseHonoursARulesSplit()
    {
        var run = Parse(
            parser => parser.Parse_TrialThroughSplit(),
            Token(TokenKind.TrialMarker, 0, 1),
            Token(TokenKind.Less, 1, 2),
            Token(TokenKind.Less, 2, 3),
            Token(TokenKind.Identifier, 3, 4),
            Token(TokenKind.ShiftRight, 4, 6),
            Token(TokenKind.RightParenthesis, 6, 7),
            Token(TokenKind.EndOfInput, 7, 7));

        Assert.Empty(run.Sink.Problems);
        AssertParts(run, TokenKind.ShiftRight, (TokenKind.Greater, 0, 4, 5), (TokenKind.Greater, 1, 5, 6));
        Assert.False(run.Parser.InsidePart);
    }

#pragma verifies RDPG-RECOVERY-016(4), RDPG-RECOVERY-015(4)
    [Fact]
    public void RecoveryInsideACompositeSkipsItsRemainingParts()
    {
        var run = Parse(
            parser => parser.Parse_RecoverComposite(),
            Token(TokenKind.RecoveryMarker, 0, 1),
            Token(TokenKind.ShiftRightEqual, 1, 4),
            Token(TokenKind.EndOfInput, 4, 4));

        AssertParts(run, TokenKind.ShiftRightEqual, (TokenKind.Greater, 0, 1, 2));
        Assert.Equal(
            [(TokenKind.Greater, 1, 2, 3), (TokenKind.Equal, 2, 3, 4)],
            run.Sink.SkippedTokens.Select(skip => ((TokenKind)skip.Token.Kind, skip.Token.Part, skip.Token.Start, skip.Token.End)));
        Assert.Single(run.Sink.SkippedTokens.Select(skip => skip.Run).Distinct());
        Assert.False(run.Parser.InsidePart);
        Assert.Equal(0, run.Parser.SplitDepth);
    }

#pragma verifies RDPG-RECOVERY-016(1), RDPG-RECOVERY-016(5), RDPG-CONFORM-008(1)
    [Fact]
    public void ARecoverableRepetitionReachesTheEndOfInput()
    {
        const int malformed = 256;
        var tokens = new List<LexToken> { Token(TokenKind.ListMarker, 0, 1), Token(TokenKind.LeftBracket, 1, 2) };
        for (var index = 0; index < malformed; index++)
            tokens.Add(Token(TokenKind.B, index + 2, index + 3));
        tokens.Add(Token(TokenKind.EndOfInput, malformed + 2, malformed + 2));

        var run = Parse(parser => parser.Parse_RecoveringList(), [.. tokens]);

        Assert.Equal(malformed, run.Sink.SkippedTokens.Count);
        Assert.Contains(run.Sink.Problems, problem =>
            problem.Kind == ProblemKind.ExpectedToken && problem.Expected.SequenceEqual([(ushort)TokenKind.RightBracket]));
        Assert.Contains(run.Sink.MissingItems, missing =>
            missing.Kind == MissingKind.Token && missing.Expected.SequenceEqual([(ushort)TokenKind.RightBracket]));
        Assert.Equal(TokenKind.EndOfInput, (TokenKind)run.Sink.Consumed[^1].Kind);
    }

    private static void AssertParts(
        Run run,
        TokenKind physical,
        params (TokenKind Kind, int Part, int Start, int End)[] expected) =>
        Assert.Equal(
            expected,
            run.Sink.Consumed
                .Where(token => (TokenKind)run.Buffer[token.Index].Kind == physical)
                .Select(token => ((TokenKind)token.Kind, token.Part, token.Start, token.End)));

    private static LexToken Token(TokenKind kind, int start, int end) => new((ushort)kind, start, end - start);

    private static Run Parse(Action<SplitGuardRecoveryParser> parse, params LexToken[] tokens)
    {
        var buffer = new TokenBuffer(tokens, (ushort)TokenKind.EndOfInput);
        var sink = new RecordingSink<TokenKind, NodeKind>();
        var parser = new SplitGuardRecoveryParser(buffer, sink);
        parse(parser);
        return new Run(buffer, sink, parser);
    }

    private sealed record Run(TokenBuffer Buffer, RecordingSink<TokenKind, NodeKind> Sink, SplitGuardRecoveryParser Parser);
}
