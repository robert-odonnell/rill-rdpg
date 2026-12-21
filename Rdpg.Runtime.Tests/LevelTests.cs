using Rdpg.Runtime.Tests.Generated.LevelParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

// level-runtime.ebnf: rules attached to a named binding level (`@attach`), the
// rule that reports where one is passed over (`@reject`), and a table entered at
// a level of its own (`@leveled @attach(name)`).
public sealed class LevelTests
{
    // ---- where a level rule stands ----------------------------------------

    // spec: RDPG-GRAMMAR-015(1), RDPG-ANALYSIS-021(1), RDPG-ANALYSIS-021(2)
    [Theory]
    // At the top of the table, and as the right operand of an operator as loose as it.
    [InlineData("YieldWord A", "(Start (Statement (Atom (Yield YieldWord (Atom A)))) EndOfInput)")]
    [InlineData("YieldWord", "(Start (Statement (Atom (Yield YieldWord))) EndOfInput)")]
    [InlineData("A Assign YieldWord A", "(Start (Statement (Expr (Atom A) Assign (Atom (Yield YieldWord (Atom A))))) EndOfInput)")]
    // Inside brackets and the branches of a suffix rule, which read the table from its top.
    [InlineData("LeftParen YieldWord A RightParen Plus A",
        "(Start (Statement (Expr (Atom LeftParen (Atom (Yield YieldWord (Atom A))) RightParen) Plus (Atom A))) EndOfInput)")]
    [InlineData("A Question YieldWord A Colon YieldWord",
        "(Start (Statement (Expr (Atom A) (Conditional Question (Atom (Yield YieldWord (Atom A))) Colon (Atom (Yield YieldWord))))) EndOfInput)")]
    // Its own operand is read from the top of the table.
    [InlineData("YieldWord A Plus A", "(Start (Statement (Atom (Yield YieldWord (Expr (Atom A) Plus (Atom A))))) EndOfInput)")]
    [InlineData("YieldWord Fn LeftBrace RightBrace Plus A",
        "(Start (Statement (Atom (Yield YieldWord (Expr (Atom (Lift Fn LeftBrace RightBrace)) Plus (Atom A))))) EndOfInput)")]
    // A guarded level rule: its own guard and the level both hold.
    [InlineData("Fn LeftBrace RightBrace", "(Start (Statement (Atom (Lift Fn LeftBrace RightBrace))) EndOfInput)")]
    // A table that is the whole operand of another reads it at the other's floor.
    [InlineData("LeftBracket YieldWord A RightBracket",
        "(Start (Statement (Atom LeftBracket (WrapAtom (UnaryAtom (Primary (Atom (Yield YieldWord (Atom A)))))) RightBracket)) EndOfInput)")]
    public void ALevelRuleStandsWhereItsOperandIsReadNoTighterThanItsLevel(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // spec: RDPG-GRAMMAR-015(1), RDPG-ANALYSIS-021(2), RDPG-ANALYSIS-021(3)
    [Theory]
    // The right operand of a tighter operator, the operand of a prefix, and a table
    // entered at a binding power tighter than the level: the guarded form is passed over
    // and `fn` is read alone, so the `{` that follows is not the operand's.
    [InlineData("A Plus Fn LeftBrace RightBrace", "(Start (Statement (Expr (Atom A) Plus (Atom Fn))) !LeftBrace !RightBrace EndOfInput)", 6)]
    [InlineData("A Star Fn LeftBrace RightBrace", "(Start (Statement (Expr (Atom A) Star (Atom Fn))) !LeftBrace !RightBrace EndOfInput)", 6)]
    [InlineData("Minus Fn LeftBrace RightBrace", "(Start (Statement (Expr Minus (Atom Fn))) !LeftBrace !RightBrace EndOfInput)", 4)]
    [InlineData("Hash Fn LeftBrace RightBrace",
        "(Start (Statement (UnaryCase Hash (UnaryAtom (Primary (Atom Fn))))) !LeftBrace !RightBrace EndOfInput)", 4)]
    public void ALevelRuleIsPassedOverWhereItsOperandIsReadTighter(string input, string tree, int at)
    {
        var run = Parse(input);
        Assert.Equal(tree, run.Sink.Tree());
        var problem = Assert.Single(run.Sink.Problems);
        Assert.Equal(ProblemKind.ExpectedToken, problem.Kind);
        Assert.Equal(at, problem.Start);
    }

    // spec: RDPG-ANALYSIS-021(1)
    [Theory]
    // Reached through a rule with one production, as the only claim on its word:
    // no decision asks the level, and the rule stands where it may.
    [InlineData("AwaitWord A", "(Start (Statement (Atom (Waiting (Await AwaitWord (Atom A))))) EndOfInput)")]
    [InlineData("A Assign AwaitWord A", "(Start (Statement (Expr (Atom A) Assign (Atom (Waiting (Await AwaitWord (Atom A)))))) EndOfInput)")]
    [InlineData("TryMarker AwaitWord A Tilde", "(Start (Statement (TryCase TryMarker (Ended (Atom (Waiting (Await AwaitWord (Atom A)))) Tilde))) EndOfInput)")]
    public void ALevelRuleNoDecisionAsksAboutStandsWhereItsLevelAllows(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // spec: RDPG-ANALYSIS-021(1)
    [Theory]
    // Where it may not, the rule checks its level itself: no production applies at
    // the word, which is reported there, and the form is read as written.
    [InlineData("A Plus AwaitWord A", 4, "(Start (Statement (Expr (Atom A) Plus (Atom (Waiting (Await AwaitWord (Atom A)))))) EndOfInput)")]
    [InlineData("Minus AwaitWord A", 2, "(Start (Statement (Expr Minus (Atom (Waiting (Await AwaitWord (Atom A)))))) EndOfInput)")]
    [InlineData("Hash AwaitWord", 2, "(Start (Statement (UnaryCase Hash (UnaryAtom (Primary (Atom (Waiting (Await AwaitWord))))))) EndOfInput)")]
    // A trial checks it as the parse does: `Ended` is not chosen, and the parse reports the word.
    [InlineData("TryMarker A Plus AwaitWord A Tilde", 6, null)]
    public void ALevelRuleNoDecisionAsksAboutChecksItsLevelWhereItBegins(string input, int at, string? tree)
    {
        var run = Parse(input);
        if (tree is not null)
            Assert.Equal(tree, run.Sink.Tree());
        else
            Assert.DoesNotContain("Ended", run.Sink.Tree(), StringComparison.Ordinal);
        var first = run.Sink.Problems[0];
        Assert.Equal(ProblemKind.NoAlternative, first.Kind);
        Assert.Equal(at, first.Start);
        Assert.Equal(TokenKind.AwaitWord, (TokenKind)first.Found.Kind);
    }

    // ---- the rule that reports it ------------------------------------------

    // spec: RDPG-GRAMMAR-015(2), RDPG-RECOVERY-017(1)
    [Theory]
    // Where Yield is passed over, the rule after it reads the word and reports
    // its own code, message and span: the word, at the word.
    [InlineData("A Plus YieldWord A", 4, "(Start (Statement (Expr (Atom A) Plus (Atom (MisplacedYield YieldWord)))) !A EndOfInput)")]
    [InlineData("A Star YieldWord A", 4, "(Start (Statement (Expr (Atom A) Star (Atom (MisplacedYield YieldWord)))) !A EndOfInput)")]
    [InlineData("Minus YieldWord A", 2, "(Start (Statement (Expr Minus (Atom (MisplacedYield YieldWord)))) !A EndOfInput)")]
    [InlineData("Hash YieldWord A", 2, "(Start (Statement (UnaryCase Hash (UnaryAtom (Primary (Atom (MisplacedYield YieldWord)))))) !A EndOfInput)")]
    // A table that is another's operand: its prefix, and the right operand of the outer table's operator.
    [InlineData("LeftBracket Minus YieldWord A RightBracket", 4, null)]
    [InlineData("LeftBracket A Plus YieldWord A RightBracket", 6, null)]
    public void WhereALevelRuleIsPassedOverTheRuleAfterItReportsItsCodeAtTheWord(string input, int at, string? tree)
    {
        var run = Parse(input);
        if (tree is not null)
            Assert.Equal(tree, run.Sink.Tree());
        var first = run.Sink.Problems[0];
        Assert.Equal(ProblemKind.Rejected, first.Kind);
        Assert.Equal(1109, first.Code);
        Assert.Equal("Expression expected.", first.Message);
        Assert.Equal(at, first.Start);
        Assert.Equal(1, first.Length);
        Assert.Equal(TokenKind.YieldWord, (TokenKind)first.Found.Kind);
    }

    // ---- nothing tighter continues it -------------------------------------

    // spec: RDPG-RECOVERY-022(1), RDPG-RECOVERY-022(2)
    [Theory]
    // Operators as loose as the level, or looser, take it as their left operand.
    [InlineData("Fn LeftBrace RightBrace Plus A", "(Start (Statement (Expr (Atom (Lift Fn LeftBrace RightBrace)) Plus (Atom A))) EndOfInput)")]
    [InlineData("Fn LeftBrace RightBrace Question A Colon A",
        "(Start (Statement (Expr (Atom (Lift Fn LeftBrace RightBrace)) (Conditional Question (Atom A) Colon (Atom A)))) EndOfInput)")]
    [InlineData("LeftBracket Fn LeftBrace RightBrace Plus A RightBracket",
        "(Start (Statement (Atom LeftBracket (Wrap (WrapAtom (UnaryAtom (Primary (Atom (Lift Fn LeftBrace RightBrace))))) Plus (WrapAtom (UnaryAtom (Primary (Atom A))))) RightBracket)) EndOfInput)")]
    public void AnOperatorNoTighterThanTheLevelContinuesTheOperand(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // spec: RDPG-RECOVERY-022(1), RDPG-RECOVERY-022(2)
    [Theory]
    // An infix, a suffix rule and a postfix tighter than the level do not.
    [InlineData("Fn LeftBrace RightBrace Star A", "Lift", 6)]
    [InlineData("Fn LeftBrace RightBrace LeftParen RightParen", "Lift", 6)]
    [InlineData("Fn LeftBrace RightBrace Bang", "Lift", 6)]
    // Nor does an operator looser than the level that takes no operand looser than @over.
    [InlineData("Fn LeftBrace RightBrace Assign A", "Lift", 6)]
    // A level rule's operand ends it: what follows is read after the whole form,
    // so an operator its operand would not take stops there.
    [InlineData("YieldWord Plus A", "Yield", 2)]
    [InlineData("YieldWord A Question A Colon A Assign A", null, -1)]
    public void NoOperatorTighterThanTheLevelContinuesTheOperand(string input, string? stopsAfter, int at)
    {
        var run = Parse(input);
        if (stopsAfter is null)
        {
            // `yield a ? a : a = a`: the yield's operand takes the whole conditional.
            Assert.Empty(run.Sink.Problems);
            Assert.StartsWith("(Start (Statement (Atom (Yield YieldWord (Expr", run.Sink.Tree());
            return;
        }

        Assert.StartsWith($"(Start (Statement (Atom ({stopsAfter} ", run.Sink.Tree());
        var problem = Assert.Single(run.Sink.Problems);
        Assert.Equal(ProblemKind.ExpectedToken, problem.Kind);
        Assert.Equal(at, problem.Start);
    }

    // ---- trial parses read levels as the parse does ------------------------

    // spec: RDPG-ANALYSIS-021(4), RDPG-RECOVERY-022(3), RDPG-RECOVERY-020(1)
    [Theory]
    // A trial that ends at `~` only where the parse would.
    [InlineData("TryMarker Fn LeftBrace RightBrace Tilde", "(Start (Statement (TryCase TryMarker (Ended (Atom (Lift Fn LeftBrace RightBrace)) Tilde))) EndOfInput)", true)]
    [InlineData("TryMarker Fn LeftBrace RightBrace Plus A Tilde",
        "(Start (Statement (TryCase TryMarker (Ended (Expr (Atom (Lift Fn LeftBrace RightBrace)) Plus (Atom A)) Tilde))) EndOfInput)", true)]
    [InlineData("TryMarker YieldWord A Tilde", "(Start (Statement (TryCase TryMarker (Ended (Atom (Yield YieldWord (Atom A))) Tilde))) EndOfInput)", true)]
    [InlineData("TryMarker Fn LeftBrace RightBrace Star A Tilde", "(Start (Statement (TryCase TryMarker (Atom (Lift Fn LeftBrace RightBrace)))) !Star !A !Tilde EndOfInput)", false)]
    [InlineData("TryMarker A Plus YieldWord A Tilde",
        "(Start (Statement (TryCase TryMarker (Expr (Atom A) Plus (Atom (MisplacedYield YieldWord))))) !A !Tilde EndOfInput)", false)]
    public void ATrialParseReadsLevelsAsTheParseDoes(string input, string tree, bool clean)
    {
        var run = Parse(input);
        Assert.Equal(tree, run.Sink.Tree());
        Assert.Equal(clean, run.Sink.Problems.Count == 0);
    }

    // spec: RDPG-RECOVERY-021(1), RDPG-ANALYSIS-021(4)
    [Theory]
    // A guard reads the operand in a table entered at 20 first and fails; the
    // parse then reads the same operand at the top of Expr, where the level rule stands.
    [InlineData("Fn LeftBrace RightBrace Plus A", "(Start (Statement (Expr (Atom (Lift Fn LeftBrace RightBrace)) Plus (Atom A))) EndOfInput)")]
    [InlineData("YieldWord A", "(Start (Statement (Atom (Yield YieldWord (Atom A)))) EndOfInput)")]
    [InlineData("A Tilde", "(Start (Statement (Peeked (UnaryAtom (Primary (Atom A))) Tilde)) EndOfInput)")]
    public void AGuardAnsweredAtOneFloorIsNotTheAnswerAtAnother(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // spec: RDPG-ANALYSIS-021(4), RDPG-RECOVERY-021(1)
    [Theory]
    // A guard asked where an operand of Expr begins: its trial enters Inner there and
    // reads it at the operand's floor, as the parse would. At the top of Expr Give
    // stands and Boxed is chosen; as the right operand of `+` it does not, so the
    // trial fails and Plain reads the words.
    [InlineData("GiveWord A Percent", "(Start (Statement (Atom (Boxed (InnerAtom (Give GiveWord A)) Percent))) EndOfInput)")]
    [InlineData("A Assign GiveWord A Percent", "(Start (Statement (Expr (Atom A) Assign (Atom (Boxed (InnerAtom (Give GiveWord A)) Percent)))) EndOfInput)")]
    [InlineData("A Plus GiveWord A Percent", "(Start (Statement (Expr (Atom A) Plus (Atom (Plain GiveWord A Percent)))) EndOfInput)")]
    [InlineData("Minus GiveWord A Percent", "(Start (Statement (Expr Minus (Atom (Plain GiveWord A Percent)))) EndOfInput)")]
    // Each place keeps its own answer: the memo is keyed by the operand's floor.
    [InlineData("A Plus GiveWord A Percent Semi GiveWord A Percent",
        "(Start (Statement (Expr (Atom A) Plus (Atom (Plain GiveWord A Percent)))) Semi (Statement (Atom (Boxed (InnerAtom (Give GiveWord A)) Percent))) EndOfInput)")]
    public void AGuardAskedWhereAnOperandBeginsReadsItAtTheOperandsFloor(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // spec: RDPG-RECOVERY-021(3)
    [Theory]
    [MemberData(nameof(Inputs))]
    public void TheMemoChangesNoEventOfAnyParse(string input)
    {
        var with = Parse(input);
        var without = Parse(input, (buffer, sink) => new LevelParser(buffer, sink) { MemoizeGuards = false });
        Assert.Equal(without.Sink.Events, with.Sink.Events);
        Assert.Equal(without.Sink.Finished, with.Sink.Finished);
    }

    public static TheoryData<string> Inputs() =>
    [
        "YieldWord A", "A Plus YieldWord A", "Fn LeftBrace RightBrace Plus A", "A Star Fn LeftBrace RightBrace",
        "TryMarker Fn LeftBrace RightBrace Tilde", "TryMarker Fn LeftBrace RightBrace Star A Tilde",
        "LeftBracket Minus YieldWord A RightBracket", "Fn LeftBrace RightBrace Tilde Semi A Tilde",
        "YieldWord Fn LeftBrace RightBrace Semi Hash Fn LeftBrace RightBrace",
        "A Plus AwaitWord A", "TryMarker A Plus AwaitWord A Tilde", "A Plus GiveWord A Percent Semi GiveWord A Percent",
        "GiveWord A Percent Semi A Plus GiveWord A Percent",
    ];

    private static (LevelParser Parser, RecordingSink<TokenKind, NodeKind> Sink) Parse(
        string kinds,
        Func<TokenBuffer, RecordingSink<TokenKind, NodeKind>, LevelParser>? create = null)
    {
        var sink = new RecordingSink<TokenKind, NodeKind>();
        var parser = (create ?? ((buffer, to) => new LevelParser(buffer, to)))(Buffer(kinds), sink);
        parser.Parse();
        return (parser, sink);
    }

    // Each token is one character wide, and one character separates neighbours.
    private static TokenBuffer Buffer(string kinds)
    {
        var tokens = new List<LexToken>();
        var start = 0;
        foreach (var name in kinds.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            tokens.Add(new LexToken((ushort)Enum.Parse<TokenKind>(name), start, 1));
            start += 2;
        }

        tokens.Add(new LexToken((ushort)TokenKind.EndOfInput, start, 0));
        return new TokenBuffer([.. tokens], (ushort)TokenKind.EndOfInput);
    }
}
