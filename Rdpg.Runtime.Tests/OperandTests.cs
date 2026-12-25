using Rdpg.Runtime.Tests.Generated.OperandParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

// operand-runtime.ebnf: a decision that enters a rule which splits a token, a
// rule that ends its operand, a split inside a guard, the work limit and the
// guard memo.
public sealed class OperandTests
{
    // ---- split-aware entry ------------------------------------------------

#pragma verifies RDPG-ANALYSIS-018(1), RDPG-ANALYSIS-018(2), RDPG-CONFORM-008(1)
    [Theory]
    // An optional over an inline split is taken on the composite, and skipped on any other token.
    [InlineData("RefMarker A ShiftLeft A Greater B Greater",
        "(Start (RefCase RefMarker (Ref A (List Less (Item (Group (List Less (Item (Ref A))Greater) B))Greater))) EndOfInput)")]
    [InlineData("RefMarker A Less A Greater", "(Start (RefCase RefMarker (Ref A (List Less (Item (Ref A))Greater))) EndOfInput)")]
    [InlineData("RefMarker A", "(Start (RefCase RefMarker (Ref A)) EndOfInput)")]
    // A rule that declares the split itself is entered the same way.
    [InlineData("RuleMarker A ShiftLeft A Greater Greater", "(Start (RuleCase RuleMarker A (Pair Less Less A Greater Greater)) EndOfInput)")]
    [InlineData("RuleMarker A", "(Start (RuleCase RuleMarker A) EndOfInput)")]
    // So is one alternative of a dispatch.
    [InlineData("PickMarker ShiftLeft A Greater B Greater A",
        "(Start (PickCase PickMarker (List Less (Item (Group (List Less (Item (Ref A))Greater) B))Greater)A) EndOfInput)")]
    [InlineData("PickMarker Less A Greater A", "(Start (PickCase PickMarker (List Less (Item (Ref A))Greater)A) EndOfInput)")]
    [InlineData("PickMarker A", "(Start (PickCase PickMarker A) EndOfInput)")]
    [InlineData("PickMarker Plus A", "(Start (PickCase PickMarker (Plus Plus A)) EndOfInput)")]
    public void ADecisionEntersASplitRuleOnTheCompositeItWillReadInParts(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
        Assert.Equal(0, run.Parser.SplitDepth);
        Assert.False(run.Parser.InsidePart);
    }

#pragma verifies RDPG-ANALYSIS-018(3), RDPG-RECOVERY-012(4)
    [Theory]
    // The same list, called without the split: the composite stays whole and the optional is skipped.
    [InlineData("PlainMarker A ShiftLeft A", "(Start (PlainCase PlainMarker (Plain A)) (Tail ShiftLeft A) EndOfInput)")]
    [InlineData("PlainMarker A Less A Greater", "(Start (PlainCase PlainMarker (Plain A (List Less (Item (Ref A))Greater))) EndOfInput)")]
    // A composite of another mode does not enter the rule.
    [InlineData("RefMarker A ShiftRight A", "(Start (RefCase RefMarker (Ref A)) (Tail ShiftRight A) EndOfInput)")]
    // After the split rule the caller reads whole tokens again.
    [InlineData("RefMarker A Less A Greater ShiftLeft A", "(Start (RefCase RefMarker (Ref A (List Less (Item (Ref A))Greater))) (Tail ShiftLeft A) EndOfInput)")]
    [InlineData("RefMarker A Less A Less A ShiftRight ShiftRight A",
        "(Start (RefCase RefMarker (Ref A (List Less (Item (Ref A (List Less (Item (Ref A))Greater)))Greater))) (Tail ShiftRight A) EndOfInput)")]
    public void ACallerThatDoesNotSplitKeepsTheWholeToken(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
        Assert.Equal(0, run.Parser.SplitDepth);
        Assert.False(run.Parser.InsidePart);
        // The token after the case was delivered whole.
        Assert.Equal(-1, run.Sink.Consumed[^3].Part);
    }

#pragma verifies RDPG-ANALYSIS-018(1), RDPG-RECOVERY-012(1), RDPG-RECOVERY-012(3), RDPG-RECOVERY-015(2)
    [Fact]
    public void TheEnteredRuleReadsTheCompositeInPartsWithExactSpans()
    {
        // ref a << a > b >   at offsets 0, 2, 4 and 5, 7, 9, 11, 13
        var run = Parse("RefMarker A ShiftLeft A Greater B Greater");

        var parts = run.Sink.Consumed.Where(token => token.Index == 2).ToArray();
        Assert.Equal(
            [(TokenKind.Less, 0, 4, 5), (TokenKind.Less, 1, 5, 6)],
            parts.Select(part => ((TokenKind)part.Accepted, part.Part, part.Start, part.End)));
        Assert.All(run.Sink.Consumed.Where(token => token.Index != 2), token => Assert.Equal(-1, token.Part));

        // The outer list spans both openers' token; the inner one starts at its second part.
        var lists = run.Sink.Finished.Where(node => node.Kind == NodeKind.List).ToArray();
        Assert.Equal([(NodeKind.List, 5, 10), (NodeKind.List, 4, 14)], lists);
        Assert.Contains((NodeKind.Ref, 2, 14), run.Sink.Finished);
    }

#pragma verifies RDPG-ANALYSIS-018(1), RDPG-RECOVERY-012(3)
    [Fact]
    public void NestedSplitScopesOpenOnOneCompositeAndCloseOnAnother()
    {
        var run = Parse("RefMarker A Less A Less A ShiftRight");
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(
            "(Start (RefCase RefMarker (Ref A (List Less (Item (Ref A (List Less (Item (Ref A))Greater)))Greater))) EndOfInput)",
            run.Sink.Tree());
        var closers = run.Sink.Consumed.Where(token => token.Kind == (ushort)TokenKind.Greater).ToArray();
        Assert.Equal([0, 1], closers.Select(token => token.Part));
        Assert.Equal(0, run.Parser.SplitDepth);
        Assert.False(run.Parser.InsidePart);
    }

#pragma verifies RDPG-ANALYSIS-018(3)
    [Fact]
    public void ARuleWithoutTheClosingSplitDoesNotReadAClosingCompositeInParts()
    {
        // Pair splits `<<` but not `>>`: the closer is missing, not misread.
        var run = Parse("RuleMarker A ShiftLeft A ShiftRight");
        Assert.Equal(
            "(Start (RuleCase RuleMarker A (Pair Less Less A ?Greater ?Greater)) (Tail ShiftRight ?A) EndOfInput)",
            run.Sink.Tree());
        Assert.Equal(0, run.Parser.SplitDepth);
    }

    // ---- a split inside a guard -------------------------------------------

#pragma verifies RDPG-RECOVERY-018(4), RDPG-RECOVERY-013(5)
    [Fact]
    public void ASplitInsideAGuardScopesOnlyWhatItWraps()
    {
        var held = Parse("CallMarker A ShiftLeft A Greater B Greater LeftParen RightParen");
        Assert.Empty(held.Sink.Problems);
        Assert.Equal(
            "(Start (CallCase CallMarker A (TypedCall (List Less (Item (Group (List Less (Item (Ref A))Greater) B))Greater) LeftParen RightParen)) EndOfInput)",
            held.Sink.Tree());
        Assert.Equal(0, held.Parser.SplitDepth);
    }

#pragma verifies RDPG-RECOVERY-018(4), RDPG-RECOVERY-013(5), RDPG-ANALYSIS-018(3)
    [Theory]
    // The trial reads both parts and a whole list, then fails on what follows it.
    [InlineData("CallMarker A ShiftLeft A Greater B Greater A", "(Start (CallCase CallMarker A (Shift ShiftLeft A Greater B Greater A)) EndOfInput)")]
    // The trial fails inside the list.
    [InlineData("CallMarker A ShiftLeft A", "(Start (CallCase CallMarker A (Shift ShiftLeft A)) EndOfInput)")]
    public void AGuardThatFailsAfterReadingPartsLeavesTheCompositeWhole(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
        Assert.Equal(0, run.Parser.SplitDepth);
        Assert.False(run.Parser.InsidePart);
        var shift = Assert.Single(run.Sink.Consumed, token => token.Kind == (ushort)TokenKind.ShiftLeft);
        Assert.Equal((-1, 4, 2), (shift.Part, shift.Start, shift.Length));
        Assert.Equal(run.Sink.Consumed.Count, run.Sink.Consumed.Select(token => (token.Index, token.Part)).Distinct().Count());
    }

    // ---- a sealed rule ----------------------------------------------------

#pragma verifies RDPG-ANALYSIS-019(1), RDPG-RECOVERY-019(1), RDPG-RECOVERY-019(2), RDPG-CONTRACT-013(4)
    [Theory]
    // A suffix does not apply to a sealed rule: what follows is the next expression.
    [InlineData("ExprMarker Fn LeftBrace RightBrace LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Atom (Block Fn LeftBrace RightBrace)) (Atom (Parenthesized LeftParen (Atom A) RightParen))) EndOfInput)")]
    // Nor to the operator whose right operand it ended...
    [InlineData("ExprMarker A Assign Fn LeftBrace RightBrace LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Expr (Atom A) Assign (Atom (Block Fn LeftBrace RightBrace))) (Atom (Parenthesized LeftParen (Atom A) RightParen))) EndOfInput)")]
    // ...nor to a suffix rule that ends in it.
    [InlineData("ExprMarker A Question A Colon Fn LeftBrace RightBrace LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Expr (Atom A) (Conditional Question (Atom A) Colon (Atom (Block Fn LeftBrace RightBrace)))) (Atom (Parenthesized LeftParen (Atom A) RightParen))) EndOfInput)")]
    // A sealed rule inside a sealed rule.
    [InlineData("ExprMarker Fn LeftBrace Fn LeftBrace RightBrace RightBrace LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Atom (Block Fn LeftBrace (Atom (Block Fn LeftBrace RightBrace)) RightBrace)) (Atom (Parenthesized LeftParen (Atom A) RightParen))) EndOfInput)")]
    // An explicit separator changes nothing.
    [InlineData("ExprMarker Fn LeftBrace RightBrace Semi A Plus A",
        "(Start (ExprCase ExprMarker (Atom (Block Fn LeftBrace RightBrace)) Semi (Expr (Atom A) Plus (Atom A))) EndOfInput)")]
    public void NoOperatorContinuesASealedRule(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-RECOVERY-019(2), RDPG-RECOVERY-019(3)
    [Theory]
    // A token consumed after the sealed rule unseals: the parenthesised rule is an ordinary operand.
    [InlineData("ExprMarker LeftParen Fn LeftBrace RightBrace RightParen LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Expr (Atom (Parenthesized LeftParen (Atom (Block Fn LeftBrace RightBrace)) RightParen)) (Call LeftParen (Atom A) RightParen))) EndOfInput)")]
    // A sealed rule in the middle of a suffix rule seals nothing after it.
    [InlineData("ExprMarker A Question Fn LeftBrace RightBrace Colon A LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Expr (Atom A) (Conditional Question (Atom (Block Fn LeftBrace RightBrace)) Colon (Expr (Atom A) (Call LeftParen (Atom A) RightParen))))) EndOfInput)")]
    // Operators inside the sealed rule bind as ever.
    [InlineData("ExprMarker Fn LeftBrace A LeftParen RightParen Plus A RightBrace",
        "(Start (ExprCase ExprMarker (Atom (Block Fn LeftBrace (Expr (Expr (Atom A) (Call LeftParen RightParen)) Plus (Atom A)) RightBrace))) EndOfInput)")]
    // An ordinary atom keeps its suffixes and operators.
    [InlineData("ExprMarker A Assign A LeftParen A RightParen",
        "(Start (ExprCase ExprMarker (Expr (Atom A) Assign (Expr (Atom A) (Call LeftParen (Atom A) RightParen)))) EndOfInput)")]
    [InlineData("ExprMarker Minus A LeftBracket A RightBracket Plus A",
        "(Start (ExprCase ExprMarker (Expr (Expr Minus (Expr (Atom A) (Index LeftBracket (Atom A) RightBracket))) Plus (Atom A))) EndOfInput)")]
    public void OperatorsApplyAgainOnceATokenFollowsTheSealedRule(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-RECOVERY-019(2)
    [Theory]
    // An infix operator after a sealed rule is not taken, so it is an error here.
    [InlineData("ExprMarker Fn LeftBrace RightBrace Plus A", "(Start (ExprCase ExprMarker (Atom (Block Fn LeftBrace RightBrace))) !Plus !A EndOfInput)")]
    // A prefix operator's operand ended sealed: the operator's expression is sealed too.
    [InlineData("ExprMarker Minus Fn LeftBrace RightBrace LeftBracket A RightBracket",
        "(Start (ExprCase ExprMarker (Expr Minus (Atom (Block Fn LeftBrace RightBrace)))) !LeftBracket !A !RightBracket EndOfInput)")]
    public void AnOperatorAfterASealedRuleIsNotPartOfItsExpression(string input, string tree)
    {
        var run = Parse(input);
        Assert.Equal(ProblemKind.ExpectedToken, Assert.Single(run.Sink.Problems).Kind);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-RECOVERY-019(4), RDPG-CONTRACT-013(4)
    [Theory]
    [InlineData("TrialMarker Fn LeftBrace RightBrace Bang", "(Start (TrialCase TrialMarker (Banged (Atom (Block Fn LeftBrace RightBrace)) Bang)) EndOfInput)")]
    // The trial stops at the sealed rule as the parse will, so the guard fails and the other reading is taken.
    [InlineData("TrialMarker Fn LeftBrace RightBrace LeftParen A RightParen Bang",
        "(Start (TrialCase TrialMarker (Two (Atom (Block Fn LeftBrace RightBrace)) (Atom (Parenthesized LeftParen (Atom A) RightParen)) Bang)) EndOfInput)")]
    [InlineData("TrialMarker A LeftParen A RightParen Bang", "(Start (TrialCase TrialMarker (Banged (Expr (Atom A) (Call LeftParen (Atom A) RightParen)) Bang)) EndOfInput)")]
    public void ATrialParseIsSealedWhereTheParseIs(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // ---- a guard on part of a production -----------------------------------

#pragma verifies RDPG-GRAMMAR-013(1), RDPG-GRAMMAR-013(2)
    [Theory]
    // The guard holds: the guarded part is taken, and nothing in the tree says a guard was asked.
    [InlineData("WhenMarker A Less A Greater", "(Start (WhenCase WhenMarker A (List Less (Item (Ref A))Greater)) EndOfInput)")]
    // It fails on a token the part could begin with: the optional is skipped and the token read by what follows.
    [InlineData("WhenMarker A Less B", "(Start (WhenCase WhenMarker A Less B) EndOfInput)")]
    [InlineData("WhenMarker A", "(Start (WhenCase WhenMarker A) EndOfInput)")]
    public void AGuardedPartIsTakenWhereItsGuardHoldsAndMakesNoNode(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
        Assert.DoesNotContain(run.Sink.Finished, node => !node.Kind.ToString().StartsWith("__syn", StringComparison.Ordinal) && node.Kind.ToString().Contains("When", StringComparison.Ordinal) && node.Kind != NodeKind.WhenCase);
    }

    // ---- a leveled operator table -------------------------------------------

#pragma verifies RDPG-ANALYSIS-020(1), RDPG-ANALYSIS-020(2)
    [Theory]
    // A tight suffix, then looser ones: each binds to what is already built.
    [InlineData("LevMarker A LeftParen RightParen Bang Question", "(Start (LevCase LevMarker (Lev (Lev (Lev (LevAtom A) (Tight LeftParen RightParen)) Bang) (Loose Question))) EndOfInput)")]
    // An infix operator takes any left operand, and a loose suffix takes the whole of it.
    [InlineData("LevMarker A Question Plus A", "(Start (LevCase LevMarker (Lev (Lev (LevAtom A) (Loose Question)) Plus (LevAtom A))) EndOfInput)")]
    [InlineData("LevMarker A Plus A Question", "(Start (LevCase LevMarker (Lev (Lev (LevAtom A) Plus (LevAtom A)) (Loose Question))) EndOfInput)")]
    // A right operand takes the tight suffix itself.
    [InlineData("LevMarker A Bang Plus A LeftParen RightParen", "(Start (LevCase LevMarker (Lev (Lev (LevAtom A) Bang) Plus (Lev (LevAtom A) (Tight LeftParen RightParen)))) EndOfInput)")]
    [InlineData("LevMarker Minus A LeftParen RightParen", "(Start (LevCase LevMarker (Lev Minus (Lev (LevAtom A) (Tight LeftParen RightParen)))) EndOfInput)")]
    public void InALeveledTableOperatorsBindAsTheirLevelsSay(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-ANALYSIS-020(1)
    [Theory]
    // A suffix does not bind to an operand a looser suffix built...
    [InlineData("LevMarker A Question LeftParen RightParen", "(Start (LevCase LevMarker (Lev (LevAtom A) (Loose Question))) !LeftParen !RightParen EndOfInput)")]
    // ...nor to one a looser postfix built, nor does a postfix.
    [InlineData("LevMarker A Bang LeftParen RightParen", "(Start (LevCase LevMarker (Lev (LevAtom A) Bang)) !LeftParen !RightParen EndOfInput)")]
    [InlineData("LevMarker A Question Bang", "(Start (LevCase LevMarker (Lev (LevAtom A) (Loose Question))) !Bang EndOfInput)")]
    public void ATighterSuffixDoesNotBindToALooserOperand(string input, string tree)
    {
        var run = Parse(input);
        Assert.Equal(ProblemKind.ExpectedToken, Assert.Single(run.Sink.Problems).Kind);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-ANALYSIS-020(5), RDPG-ANALYSIS-020(6)
    [Theory]
    // A tight left operand, and an operand looser than the operator itself, are taken.
    [InlineData("LevMarker A LeftParen RightParen Assign A", "(Start (LevCase LevMarker (Lev (Lev (LevAtom A) (Tight LeftParen RightParen)) Assign (LevAtom A))) EndOfInput)")]
    [InlineData("LevMarker A Assign A Assign A", "(Start (LevCase LevMarker (Lev (LevAtom A) Assign (Lev (LevAtom A) Assign (LevAtom A)))) EndOfInput)")]
    [InlineData("LevMarker A Question Assign A", "(Start (LevCase LevMarker (Lev (Lev (LevAtom A) (Loose Question)) Assign (LevAtom A))) EndOfInput)")]
    [InlineData("LevMarker A Plus A Assign A", "(Start (LevCase LevMarker (Lev (LevAtom A) Plus (Lev (LevAtom A) Assign (LevAtom A)))) EndOfInput)")]
    public void AnOperatorWithALeftLevelTakesTightAndLooseOperands(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-ANALYSIS-020(5), RDPG-ANALYSIS-020(6)
    [Theory]
    // A postfix or prefix result is tighter than the operator and looser than its left level.
    [InlineData("LevMarker A Bang Assign A", "(Start (LevCase LevMarker (Lev (LevAtom A) Bang)) !Assign !A EndOfInput)")]
    [InlineData("LevMarker Minus A Assign A", "(Start (LevCase LevMarker (Lev Minus (LevAtom A))) !Assign !A EndOfInput)")]
    // What the right operand's own loop refused, the loop that holds it does not take either.
    [InlineData("LevMarker A Plus Minus A Assign A", "(Start (LevCase LevMarker (Lev (LevAtom A) Plus (Lev Minus (LevAtom A)))) !Assign !A EndOfInput)")]
    public void AnOperatorWithALeftLevelRefusesAnOperandBetween(string input, string tree)
    {
        var run = Parse(input);
        Assert.Equal(ProblemKind.ExpectedToken, Assert.Single(run.Sink.Problems).Kind);
        Assert.Equal(tree, run.Sink.Tree());
    }

#pragma verifies RDPG-ANALYSIS-020(3)
    [Theory]
    // The trial ends its operand where the parse will, so the guard fails and the other reading is taken.
    [InlineData("LevTrialMarker A Question LeftParen RightParen Semi", "(Start (LevTrialCase LevTrialMarker (LevCalled (Lev (LevAtom A) (Loose Question)) LeftParen RightParen Semi)) EndOfInput)")]
    [InlineData("LevTrialMarker A LeftParen RightParen Question Semi", "(Start (LevTrialCase LevTrialMarker (LevEnded (Lev (Lev (LevAtom A) (Tight LeftParen RightParen)) (Loose Question)) Semi)) EndOfInput)")]
    public void ATrialParseOfALeveledTableEndsWhereTheParseDoes(string input, string tree)
    {
        var run = Parse(input);
        Assert.Empty(run.Sink.Problems);
        Assert.Equal(tree, run.Sink.Tree());
    }

    // ---- the work limit ---------------------------------------------------

    public static TheoryData<string> WorkInputs() =>
    [
        "RefMarker A ShiftLeft A Greater B Greater",
        "CallMarker A ShiftLeft A Greater B Greater LeftParen RightParen",
        "CallMarker A ShiftLeft A Greater B Greater A",
        "TrialMarker Fn LeftBrace RightBrace LeftParen A RightParen Bang",
        "ExprMarker A Assign Fn LeftBrace RightBrace LeftParen A RightParen",
        "ExprMarker Plus Plus A",
        Nested(4),
        Nested(4, close: 2),
    ];

#pragma verifies RDPG-RECOVERY-020(1), RDPG-RECOVERY-020(2), RDPG-RECOVERY-020(4)
    [Theory]
    [MemberData(nameof(WorkInputs))]
    public void AParseStopsAtItsWorkLimitWhereverThatFalls(string input)
    {
        var whole = Parse(input);
        var work = whole.Parser.Work;
        Assert.True(work > 0);

        // At the limit and above it the parse is the one an unlimited parser makes.
        foreach (var limit in new[] { work, work + 1, 0, -1 })
        {
            var run = Parse(input, (buffer, sink) => new OperandParser(buffer, sink) { WorkLimit = limit });
            Assert.Equal(work, run.Parser.Work);
            Assert.Equal(whole.Sink.Events, run.Sink.Events);
        }

        // Below it, at every step, in a trial or out of one: one problem, then nothing.
        for (var limit = 1L; limit < work; limit++)
        {
            var sink = new RecordingSink<TokenKind, NodeKind>();
            var parser = new OperandParser(Buffer(input), sink) { WorkLimit = limit };
            Assert.Throws<WorkLimitException>(parser.Parse);
            Assert.Equal(limit, parser.Work);
            Assert.Equal("Problem WorkLimit", sink.Events[^1]);
            Assert.Equal(ProblemKind.WorkLimit, Assert.Single(sink.Problems, problem => problem.Kind == ProblemKind.WorkLimit).Kind);

            // What was delivered before the limit is what the whole parse delivers first.
            Assert.Equal(whole.Sink.Events.Take(sink.Events.Count - 1), sink.Events.SkipLast(1));
            Assert.Equal(0, parser.SplitDepth);

            // The parser is spent: it does nothing more, and says so again.
            var events = sink.Events.Count;
            Assert.Throws<WorkLimitException>(parser.Parse);
            Assert.Equal(limit, parser.Work);
            Assert.Equal(events, sink.Events.Count);
        }
    }

#pragma verifies RDPG-RECOVERY-020(1)
    [Fact]
    public void WorkIsCountedTheSameEveryTimeAndStartsAgainForEachParser()
    {
        var input = Nested(6);
        var first = Parse(input);
        var spent = new RecordingSink<TokenKind, NodeKind>();
        Assert.Throws<WorkLimitException>(new OperandParser(Buffer(input), spent) { WorkLimit = first.Parser.Work - 1 }.Parse);

        var second = Parse(input);
        Assert.Equal(first.Parser.Work, second.Parser.Work);
        Assert.Equal(first.Sink.Events, second.Sink.Events);
        Assert.Empty(second.Sink.Problems);
    }

#pragma verifies RDPG-RECOVERY-020(3)
    [Fact]
    public void TheDefaultLimitGrowsWithTheTokens()
    {
        var buffer = Buffer("RefMarker A");
        Assert.Equal(1_000_000 + 256L * buffer.Count, new OperandParser(buffer, new RecordingSink<TokenKind, NodeKind>()).WorkLimit);
        Assert.Equal(1_000_000, ParseLimits.WorkFor(0));
        Assert.Equal(1_000_000 + 256L * 70_000, ParseLimits.WorkFor(70_000));
    }

#pragma verifies RDPG-RECOVERY-020(1), RDPG-RECOVERY-020(2), RDPG-RECOVERY-021(1)
    [Fact]
    public void TrialParsesThatMultiplyAreStoppedByTheLimitAndNotByTime()
    {
        // Without the memo each level asks its guard twice: the work doubles.
        var works = Enumerable.Range(1, 12)
            .Select(depth => Parse(Nested(depth), (buffer, sink) => new OperandParser(buffer, sink) { MemoizeGuards = false }).Parser.Work)
            .ToArray();
        for (var depth = 6; depth < works.Length; depth++)
            Assert.True(works[depth] > works[depth - 1] * 19 / 10, $"depth {depth + 1}: {works[depth]} after {works[depth - 1]}");

        // Sixty levels would be 2^60 steps. The default limit ends it.
        var sink = new RecordingSink<TokenKind, NodeKind>();
        var parser = new OperandParser(Buffer(Nested(60)), sink) { MemoizeGuards = false };
        Assert.Throws<WorkLimitException>(parser.Parse);
        Assert.Equal(parser.WorkLimit, parser.Work);
        Assert.Equal("Problem WorkLimit", sink.Events[^1]);

        // So is the same input cut off before its last level closes: the parse
        // will fail, and the trials inside it multiply all the same.
        var cut = new OperandParser(Buffer(Nested(60, close: 59)), new RecordingSink<TokenKind, NodeKind>()) { MemoizeGuards = false };
        Assert.Throws<WorkLimitException>(cut.Parse);
    }

    // ---- the guard memo ---------------------------------------------------

#pragma verifies RDPG-RECOVERY-021(1), RDPG-RECOVERY-021(2), RDPG-CONTRACT-013(5)
    [Fact]
    public void AGuardAskedAgainAtTheSamePlaceIsAnsweredFromTheMemo()
    {
        long previous = 0;
        foreach (var depth in new[] { 10, 20, 40, 80 })
        {
            var input = Nested(depth);
            var with = Parse(input);
            Assert.Empty(with.Sink.Problems);

            // The innermost `( )` holds no nested rule, so no guard is asked there.
            Assert.Equal(depth - 1, with.Parser.GuardMemoEntries);

            // A trial walks the levels inside it and asks at each: answered from the memo.
            Assert.Equal((depth - 2L) * (depth - 1) / 2, with.Parser.GuardMemoHits);

            // So twice the depth is about four times the work, where without
            // the memo it is the work squared.
            if (previous > 0)
                Assert.InRange(with.Parser.Work, previous * 3, previous * 9 / 2);
            previous = with.Parser.Work;
        }
    }

#pragma verifies RDPG-RECOVERY-021(1), RDPG-RECOVERY-021(3)
    [Theory]
    [MemberData(nameof(WorkInputs))]
    public void TheMemoChangesNoEventOfAnyParse(string input)
    {
        var with = Parse(input);
        var without = Parse(input, (buffer, sink) => new OperandParser(buffer, sink) { MemoizeGuards = false });
        var refused = Parse(input, (buffer, sink) => new OperandParser(buffer, sink) { GuardMemoLimit = 1 });
        Assert.Equal(without.Sink.Events, with.Sink.Events);
        Assert.Equal(without.Sink.Events, refused.Sink.Events);
        Assert.Equal(without.Sink.Consumed, with.Sink.Consumed);
        Assert.Equal(without.Sink.Finished, with.Sink.Finished);
        Assert.Equal(0, without.Parser.GuardMemoEntries);
        Assert.True(refused.Parser.GuardMemoEntries <= 1);
        Assert.True(with.Parser.Work <= without.Parser.Work + with.Parser.GuardMemoHits);
    }

#pragma verifies RDPG-RECOVERY-021(4)
    [Fact]
    public void TheMemoKeepsNoMoreAnswersThanItsLimit()
    {
        var input = Nested(12);
        var whole = Parse(input);
        var capped = Parse(input, (buffer, sink) => new OperandParser(buffer, sink) { GuardMemoLimit = 5 });
        Assert.Equal(5, capped.Parser.GuardMemoEntries);
        Assert.Equal(whole.Sink.Events, capped.Sink.Events);
        Assert.True(capped.Parser.Work > whole.Parser.Work);
    }

#pragma verifies RDPG-RECOVERY-021(3), RDPG-RECOVERY-020(2)
    [Fact]
    public void ALimitReachedInsideAGuardIsNotKeptAsItsAnswer()
    {
        var input = Nested(8);
        var whole = Parse(input);
        for (var limit = 1L; limit < whole.Parser.Work; limit++)
        {
            var parser = new OperandParser(Buffer(input), new RecordingSink<TokenKind, NodeKind>()) { WorkLimit = limit };
            Assert.Throws<WorkLimitException>(parser.Parse);
            // Every answer kept is one the whole parse also reached.
            Assert.True(parser.GuardMemoEntries <= whole.Parser.GuardMemoEntries);
        }
    }

    // `deep ( ( ( ) a ) a ) a`: a guard whose trial meets the same guard one level in.
    private static string Nested(int depth, int? close = null) =>
        string.Join(' ',
            Enumerable.Repeat("LeftParen", depth).Prepend("DeepMarker")
                .Concat(Enumerable.Repeat("RightParen A", close ?? depth)));

    private static (OperandParser Parser, RecordingSink<TokenKind, NodeKind> Sink) Parse(
        string kinds,
        Func<TokenBuffer, RecordingSink<TokenKind, NodeKind>, OperandParser>? create = null)
    {
        var sink = new RecordingSink<TokenKind, NodeKind>();
        var parser = (create ?? ((buffer, to) => new OperandParser(buffer, to)))(Buffer(kinds), sink);
        parser.Parse();
        return (parser, sink);
    }

    // Each token is as wide as its spelling, so a composite has the width its
    // parts need, and one character separates neighbours.
    private static TokenBuffer Buffer(string kinds)
    {
        var tokens = new List<LexToken>();
        var start = 0;
        foreach (var name in kinds.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var kind = Enum.Parse<TokenKind>(name);
            var width = kind is TokenKind.ShiftLeft or TokenKind.ShiftRight ? 2 : 1;
            tokens.Add(new LexToken((ushort)kind, start, width));
            start += width + 1;
        }

        tokens.Add(new LexToken((ushort)TokenKind.EndOfInput, start, 0));
        return new TokenBuffer([.. tokens], (ushort)TokenKind.EndOfInput);
    }
}
