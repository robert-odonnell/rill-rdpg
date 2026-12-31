using Xunit;

namespace Rdpg.Runtime.Tests;

// The runtime's primitives driven directly, where a generated parser would
// never misuse them.
public sealed class PrimitiveTests
{
#pragma verifies RDPG-RECOVERY-011(1), RDPG-RECOVERY-011(2)
    [Fact]
    public void ABufferMustEndInExactlyOneEndOfInput()
    {
        var token = new LexToken(1, 4, 3, NewlineBefore: true);
        Assert.Equal((1, 4, 3, 7, true, 0), (token.Kind, token.Start, token.Length, token.End, token.NewlineBefore, token.Error));

        Assert.Throws<ArgumentException>(() => new TokenBuffer([], 0));
        Assert.Throws<ArgumentException>(() => new TokenBuffer([new LexToken(1, 0, 1)], 0));
        Assert.Throws<ArgumentException>(() => new TokenBuffer([new LexToken(0, 0, 0), new LexToken(1, 0, 1), new LexToken(0, 1, 0)], 0));
        Assert.Equal(2, new TokenBuffer([new LexToken(1, 0, 1), new LexToken(0, 1, 0)], 0).Count);
    }

#pragma verifies RDPG-RECOVERY-011(3)
    [Fact]
    public void ReadingPastTheEndReadsEndOfInput()
    {
        var parser = Probe(ProbeToken.A);

        Assert.Equal(ProbeToken.A, parser.Peek(0));
        Assert.Equal(ProbeToken.EndOfInput, parser.Peek(1));
        Assert.Equal(ProbeToken.EndOfInput, parser.Peek(50));
    }

#pragma verifies RDPG-CONTRACT-009(5), RDPG-CONTRACT-009(6)
    [Fact]
    public void TheBufferAndTheTablesMustAgreeOnEndOfInput()
    {
        var buffer = new TokenBuffer([new LexToken(1, 0, 0)], 1);

        Assert.Throws<ArgumentException>(() => new ProbeParser(buffer, new RecordingSink<ProbeToken, ProbeNode>()));
    }

#pragma verifies RDPG-CONTRACT-009(5)
    [Fact]
    public void ContractTablesRejectMalformedSoftTokensAndSplits()
    {
        Assert.Throws<ArgumentException>(() => ContractV1.Tables(0, 3, [new SoftToken(1, 1)], []));
        Assert.Throws<ArgumentException>(() => ContractV1.Tables(0, 3, [], [new SplitMapping(0, 2, [1], [1])]));
        Assert.Throws<ArgumentException>(() => ContractV1.Tables(0, 3, [], [new SplitMapping(0, 2, [1, 1], [1, 0])]));
        Assert.Throws<ArgumentException>(() => ContractV1.Tables(0, 3, [], [new SplitMapping(0, 2, [1, 1], [1, 1]), new SplitMapping(0, 2, [1, 1], [1, 1])]));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContractV1.Tables(3, 3, [], []));
    }

#pragma verifies RDPG-RECOVERY-014(1)
    [Fact]
    public void ASoftTokenStandsInForItsBaseOnly()
    {
        var sink = new RecordingSink<ProbeToken, ProbeNode>();
        var parser = Probe(sink, ProbeToken.Soft, ProbeToken.A);

        Assert.True(parser.AcceptsKind(ProbeToken.A, ProbeToken.Soft));
        Assert.False(parser.AcceptsKind(ProbeToken.Soft, ProbeToken.A));
        Assert.True(parser.InSetKind(ProbeToken.Soft, [ProbeToken.A]));
        Assert.False(parser.InSetKind(ProbeToken.A, [ProbeToken.Soft]));
        Assert.False(parser.MatchKind(ProbeToken.B));
        Assert.True(parser.MatchKind(ProbeToken.A));
        Assert.False(parser.MatchKind(ProbeToken.Soft));
        Assert.Equal((ProbeToken.Soft, ProbeToken.A), ((ProbeToken)sink.Consumed[0].Kind, (ProbeToken)sink.Consumed[0].Accepted));
    }

#pragma verifies RDPG-RECOVERY-012(2)
    [Fact]
    public void ACompositeOfTheWrongWidthIsARuntimeError()
    {
        var parser = new ProbeParser(
            new TokenBuffer([new LexToken((ushort)ProbeToken.AB, 0, 3), new LexToken(0, 3, 0)], 0),
            new RecordingSink<ProbeToken, ProbeNode>());
        using var split = parser.Split(0);

        Assert.Throws<InvalidOperationException>(() => parser.Peek(0));
    }

#pragma verifies RDPG-RECOVERY-012(3)
    [Fact]
    public void SplitScopesCloseInOrderAndOnlyForDeclaredModes()
    {
        var parser = Probe(ProbeToken.AB);

        Assert.Throws<ArgumentOutOfRangeException>(() => parser.Split(9));
        var outer = parser.Split(0);
        var inner = parser.Split(0);
        Assert.Throws<InvalidOperationException>(outer.Dispose);
        inner.Dispose();
        outer.Dispose();
        Assert.Equal(0, parser.SplitDepth);
    }

    // A limit that no cursor can reach is no limit, from any place in the input.
#pragma verifies RDPG-RECOVERY-013(2)
    [Theory]
    [InlineData((1 << 28) - 1)]
    [InlineData(1 << 28)]
    [InlineData(1 << 29)]
    [InlineData(int.MaxValue)]
    public void AGuardLimitPastTheLargestCursorStopsNothing(int count)
    {
        var parser = new ProbeParser(
            new TokenBuffer([new LexToken((ushort)ProbeToken.A, 0, 1), new LexToken((ushort)ProbeToken.B, 1, 1), new LexToken(0, 2, 0)], 0),
            new RecordingSink<ProbeToken, ProbeNode>());
        var second = parser.Advance(0);

        Assert.Equal(ProbeToken.A, parser.GuardPeekAt(0, parser.Limit(0, count)));
        Assert.Equal(ProbeToken.B, parser.GuardPeekAt(second, parser.Limit(second, count)));
    }

#pragma verifies RDPG-RECOVERY-013(2), RDPG-RECOVERY-013(4)
    [Fact]
    public void GuardCursorsStopAtTheirLimitAndSeeLineBreaksOnlyBeforeFirstParts()
    {
        var parser = new ProbeParser(
            new TokenBuffer(
                [new LexToken((ushort)ProbeToken.A, 0, 1), new LexToken((ushort)ProbeToken.AB, 2, 2, NewlineBefore: true), new LexToken(0, 4, 0)],
                0),
            new RecordingSink<ProbeToken, ProbeNode>());
        using var split = parser.Split(0);

        var limit = parser.Limit(0, 1);
        Assert.Equal(ProbeToken.A, parser.GuardPeekAt(0, limit));
        Assert.Equal(ProbeToken.EndOfInput, parser.GuardPeekAt(parser.Advance(0), limit));

        var first = parser.Advance(0);
        var second = parser.Advance(first);
        Assert.True(first < second);
        Assert.True(parser.NewlineBefore(first));
        Assert.False(parser.NewlineBefore(second));
        Assert.Equal(ProbeToken.B, parser.GuardPeekAt(second, int.MaxValue));
        Assert.Equal(0, parser.Position);
    }

#pragma verifies RDPG-RECOVERY-015(2)
    [Fact]
    public void ExitingAKindThatIsNotOpenIsARuntimeError()
    {
        var parser = Probe(ProbeToken.A);
        parser.Open(ProbeNode.Root);

        Assert.Throws<InvalidOperationException>(() => parser.Close(ProbeNode.Inner));
    }

#pragma verifies RDPG-RECOVERY-015(3)
    [Fact]
    public void AMarkOpensOnlyInTheNodeItWasTakenIn()
    {
        var parser = Probe(ProbeToken.A);
        parser.Open(ProbeNode.Root);
        var mark = parser.TakeMark();
        parser.Open(ProbeNode.Inner);

        Assert.Throws<InvalidOperationException>(() => parser.OpenAt(mark, ProbeNode.Root));
    }

#pragma verifies RDPG-RECOVERY-015(5)
    [Fact]
    public void EndOfInputIsConsumedOnce()
    {
        var sink = new RecordingSink<ProbeToken, ProbeNode>();
        var parser = Probe(sink);

        parser.ExpectKind(ProbeToken.EndOfInput);
        parser.ExpectKind(ProbeToken.EndOfInput);

        Assert.Single(sink.Consumed);
        Assert.Empty(sink.Problems);
    }

#pragma verifies RDPG-RECOVERY-017(1), RDPG-CONTRACT-013(3)
    [Fact]
    public void GuardTrialParsesCountTowardTheNestingLimit()
    {
        var sink = new RecordingSink<ProbeToken, ProbeNode>();
        var parser = new ProbeParser(new TokenBuffer([new LexToken(0, 0, 0)], 0), sink) { NestingLimit = 2 };
        parser.Open(ProbeNode.Root);
        using var guard = parser.Guard();

        Assert.Throws<NestingLimitException>(() => parser.Open(ProbeNode.Inner));
        Assert.Equal(ProblemKind.NestingLimit, Assert.Single(sink.Problems).Kind);
    }

    private static ProbeParser Probe(params ProbeToken[] kinds) => Probe(new RecordingSink<ProbeToken, ProbeNode>(), kinds);

    private static ProbeParser Probe(RecordingSink<ProbeToken, ProbeNode> sink, params ProbeToken[] kinds)
    {
        var tokens = kinds
            .Select((kind, index) => new LexToken((ushort)kind, index, kind == ProbeToken.AB ? 2 : 1))
            .Append(new LexToken(0, kinds.Length * 2, 0))
            .ToArray();
        return new ProbeParser(new TokenBuffer(tokens, 0), sink);
    }
}

internal enum ProbeToken : ushort
{
    EndOfInput,
    A,
    B,
    AB,
    Soft
}

internal enum ProbeNode : ushort
{
    Root,
    Inner
}

// A parser with no grammar, exposing the primitives generated code calls.
internal sealed class ProbeParser(TokenBuffer tokens, IParseSink sink)
    : Parser<ProbeToken, ProbeNode>(tokens, sink, Tables)
{
    private static readonly ParserTables Tables = ContractV1.Tables(
        (ushort)ProbeToken.EndOfInput,
        5,
        [new SoftToken((ushort)ProbeToken.Soft, (ushort)ProbeToken.A)],
        [new SplitMapping(0, (ushort)ProbeToken.AB, [(ushort)ProbeToken.A, (ushort)ProbeToken.B], [1, 1])]);

    public ProbeToken Peek(int lookahead) => PeekKind(lookahead);

    public bool AcceptsKind(ProbeToken expected, ProbeToken actual) => Accepts(expected, actual);

    public bool InSetKind(ProbeToken kind, ProbeToken[] set) => InSet(kind, set);

    public bool MatchKind(ProbeToken kind) => Match(kind);

    public void ExpectKind(ProbeToken kind) => Expect(kind);

    public SplitScope Split(ushort mode) => SplitOn(mode);

    public GuardScope Guard() => EnterGuard();

    public void Open(ProbeNode kind) => Enter(kind);

    public void Close(ProbeNode kind) => Exit(kind);

    public NodeMark TakeMark() => Mark();

    public void OpenAt(NodeMark mark, ProbeNode kind) => EnterAt(mark, kind);

    public int Limit(int cursor, int count) => GuardLimit(cursor, count);

    public int Advance(int cursor) => GuardAdvance(cursor);

    public ProbeToken GuardPeekAt(int cursor, int limit) => GuardPeek(cursor, limit);

    public bool NewlineBefore(int cursor) => GuardNewlineBefore(cursor);
}
