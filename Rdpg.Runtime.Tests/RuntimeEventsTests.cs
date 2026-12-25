using Rdpg.Runtime.Tests.Generated.RuntimeEventsParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

// runtime-events.ebnf: what a parse reports, event by event.
public sealed class RuntimeEventsTests
{
#pragma verifies RDPG-RECOVERY-014(1), RDPG-CONTRACT-012(1), RDPG-CONTRACT-012(3), RDPG-RECOVERY-015(4)
    [Fact]
    public void ASoftTokenIsItsBaseWhereTheBaseIsExpected()
    {
        var sink = Parse("type + 1 ;");

        Assert.Empty(sink.Problems);
        Assert.Equal("(Program (Statement (ExprStatement (Expr (Atom Identifier) Plus (Atom Number)) Semicolon)) EndOfInput)", sink.Tree());
        var type = sink.Consumed[0];
        Assert.Equal((TokenKind.Type, TokenKind.Identifier), ((TokenKind)type.Kind, (TokenKind)type.Accepted));
    }

#pragma verifies RDPG-RECOVERY-014(1), RDPG-CONTRACT-012(2)
    [Fact]
    public void ASoftTokenIsItselfWhereTheGrammarNamesIt()
    {
        var sink = Parse("type x ;");

        Assert.Empty(sink.Problems);
        Assert.Equal("(Program (Statement (TypeDecl Type Identifier Semicolon)) EndOfInput)", sink.Tree());
        Assert.Equal(TokenKind.Type, (TokenKind)sink.Consumed[0].Accepted);
    }

#pragma verifies RDPG-CONTRACT-013(2), RDPG-RECOVERY-015(3)
    [Fact]
    public void ALeftAssociativeChainWrapsTheSameOperandAgain()
    {
        var sink = Parse("a + b + c ;");

        Assert.Equal(
            "(Program (Statement (ExprStatement (Expr (Expr (Atom Identifier) Plus (Atom Identifier)) Plus (Atom Identifier)) Semicolon)) EndOfInput)",
            sink.Tree());
        Assert.Equal(2, sink.Events.Count(e => e == "StartAt 0 Expr"));
    }

#pragma verifies RDPG-CONTRACT-013(2), RDPG-RECOVERY-015(3)
    [Fact]
    public void PrefixInfixAndPostfixOperatorsBindByPrecedence()
    {
        var sink = Parse("- a * b ! + c ;");

        Assert.Empty(sink.Problems);
        Assert.Equal(
            "(Program (Statement (ExprStatement " +
            "(Expr (Expr (Expr Minus (Atom Identifier)) Star (Expr (Atom Identifier) Bang)) Plus (Atom Identifier)) " +
            "Semicolon)) EndOfInput)",
            sink.Tree());
    }

#pragma verifies RDPG-RECOVERY-015(2), RDPG-RECOVERY-015(3)
    [Fact]
    public void NodesSpanFromTheirFirstTokenToTheirLastConsumed()
    {
        // `a + b ;` with each token two columns apart.
        var sink = Parse("a + b ;");

        Assert.Contains((NodeKind.Expr, 0, 5), sink.Finished);
        Assert.Contains((NodeKind.ExprStatement, 0, 7), sink.Finished);
        // EndOfInput, at 8, is not source text.
        Assert.Contains((NodeKind.Program, 0, 7), sink.Finished);
    }

#pragma verifies RDPG-RECOVERY-016(1)
    [Fact]
    public void AMissingTokenIsReportedAndNothingIsConsumed()
    {
        var sink = Parse("( a ;");

        var problem = Assert.Single(sink.Problems);
        Assert.Equal(ProblemKind.ExpectedToken, problem.Kind);
        Assert.Equal([(ushort)TokenKind.RightParen], problem.Expected);
        Assert.Equal(TokenKind.Semicolon, (TokenKind)problem.Found.Kind);
        var missing = Assert.Single(sink.MissingItems);
        Assert.Equal((MissingKind.Token, problem.Found.Start), (missing.Kind, missing.Position));
        Assert.Equal("(Program (Statement (ExprStatement (Atom LeftParen (Atom Identifier) ?RightParen) Semicolon)) EndOfInput)", sink.Tree());
    }

#pragma verifies RDPG-RECOVERY-016(3), RDPG-RECOVERY-016(4)
    [Fact]
    public void ADecisionWithNoAlternativeReportsWhatItExpected()
    {
        var sink = Parse("a + ;");

        var problem = Assert.Single(sink.Problems);
        Assert.Equal(ProblemKind.NoAlternative, problem.Kind);
        Assert.Contains((ushort)TokenKind.Identifier, problem.Expected);
        Assert.Equal(TokenKind.Semicolon, (TokenKind)problem.Found.Kind);
        Assert.Equal(MissingKind.Production, Assert.Single(sink.MissingItems).Kind);
        Assert.Empty(sink.SkippedTokens);
    }

#pragma verifies RDPG-RECOVERY-016(2), RDPG-RECOVERY-015(5)
    [Fact]
    public void InputAfterTheStartRuleIsSkippedAsOneRun()
    {
        var run = ParseRun("a ; ) )");

        var problem = Assert.Single(run.Sink.Problems);
        Assert.Equal([(ushort)TokenKind.EndOfInput], problem.Expected);
        Assert.Equal(
            [(TokenKind.RightParen, SkipKind.TrailingInput), (TokenKind.RightParen, SkipKind.TrailingInput)],
            run.Sink.SkippedTokens.Select(skip => ((TokenKind)skip.Token.Kind, skip.Kind)));
        Assert.Single(run.Sink.SkippedTokens.Select(skip => skip.Run).Distinct());
        Assert.Empty(run.Sink.MissingItems);
        Assert.Equal(TokenKind.EndOfInput, (TokenKind)run.Sink.Consumed[^1].Kind);
        AssertEveryTokenOnce(run);
    }

#pragma verifies RDPG-RECOVERY-015(5)
    [Theory]
    [InlineData("type x ; a + b ;")]
    [InlineData("( a ;")]
    [InlineData("a + ;")]
    [InlineData("a b c")]
    public void AStartRuleParseReportsEveryTokenExactlyOnce(string input) => AssertEveryTokenOnce(ParseRun(input));

    // The sink has every event up to the limit before the parse stops: events
    // are delivered as the parser decides them.
#pragma verifies RDPG-RECOVERY-017(1), RDPG-RECOVERY-015(1)
    [Fact]
    public void NestingPastTheLimitStopsTheParse()
    {
        var input = string.Join(" ", Enumerable.Repeat("(", 600)) + " a " + string.Join(" ", Enumerable.Repeat(")", 600)) + " ;";
        var sink = new RecordingSink<TokenKind, NodeKind>();
        var parser = new RuntimeEventsParser(Buffer(input), sink);

        Assert.Throws<NestingLimitException>(parser.Parse_Program);
        Assert.Equal(ProblemKind.NestingLimit, sink.Problems[^1].Kind);
        Assert.Equal("Problem NestingLimit", sink.Events[^1]);
        Assert.Equal(512, sink.Events.Count(e => e.StartsWith("Start ", StringComparison.Ordinal)));

        var deep = new RecordingSink<TokenKind, NodeKind>();
        new RuntimeEventsParser(Buffer(input), deep) { NestingLimit = 5000 }.Parse();
        Assert.Empty(deep.Problems);
    }

    private static void AssertEveryTokenOnce(Run run) =>
        Assert.Equal(
            Enumerable.Range(0, run.Buffer.Count),
            run.Sink.Consumed.Select(token => token.Index).Concat(run.Sink.SkippedTokens.Select(skip => skip.Token.Index)).Order());

    private static RecordingSink<TokenKind, NodeKind> Parse(string input) => ParseRun(input).Sink;

    private static Run ParseRun(string input)
    {
        var buffer = Buffer(input);
        var sink = new RecordingSink<TokenKind, NodeKind>();
        new RuntimeEventsParser(buffer, sink).Parse();
        return new Run(buffer, sink);
    }

    // Space-separated spellings, each token two columns after the last.
    private static TokenBuffer Buffer(string input)
    {
        var tokens = input
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select((spelling, index) => new LexToken((ushort)Kind(spelling), index * 2, 1))
            .ToList();
        tokens.Add(new LexToken((ushort)TokenKind.EndOfInput, tokens.Count * 2, 0));
        return new TokenBuffer([.. tokens], (ushort)TokenKind.EndOfInput);
    }

    private static TokenKind Kind(string spelling) => spelling switch
    {
        "type" => TokenKind.Type,
        ";" => TokenKind.Semicolon,
        "(" => TokenKind.LeftParen,
        ")" => TokenKind.RightParen,
        "+" => TokenKind.Plus,
        "*" => TokenKind.Star,
        "-" => TokenKind.Minus,
        "!" => TokenKind.Bang,
        _ when char.IsDigit(spelling[0]) => TokenKind.Number,
        _ => TokenKind.Identifier
    };

    private sealed record Run(TokenBuffer Buffer, RecordingSink<TokenKind, NodeKind> Sink);
}
