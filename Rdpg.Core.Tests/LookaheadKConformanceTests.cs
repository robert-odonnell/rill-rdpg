using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class LookaheadKConformanceTests
{
    private const string Tokens =
        "@tokens { Special { EndOfInput: EndOfInput; } Main { Identifier: Identifier; A: A; B: B; C: C; D: D; E: E; } } ";

    // spec: RDPG-ANALYSIS-004(3), RDPG-ANALYSIS-014(1), RDPG-ANALYSIS-014(3)
    [Fact]
    public void ThreeTokenLookaheadReadsOnlyAsDeepAsEachProductionNeeds()
    {
        var entries = DecideRule("""
            @ll
            {
              Start @start = Three, $E;
              Three @ll(3) = $A, $B, $C | $A, $B, $D | $A, $C | $B;
            }
            """, "Three");

        Assert.Equal(["A B C -> 0", "A B D -> 1", "A C -> 2", "B -> 3"], entries);
    }

    // spec: RDPG-ANALYSIS-014(1)
    [Fact]
    public void FourTokenLookaheadSeparatesProductionsThatShareThreeTokens()
    {
        var entries = DecideRule("""
            @ll
            {
              Start @start = Four;
              Four @ll(4) = $A, $A, $A, $B | $A, $A, $A, $C;
            }
            """, "Four");

        Assert.Equal(["A A A B -> 0", "A A A C -> 1"], entries);
    }

    // spec: RDPG-ANALYSIS-014(1), RDPG-ANALYSIS-014(3)
    [Fact]
    public void ALargerKThanTheGrammarNeedsStopsAtTheDepthThatDecides()
    {
        var entries = DecideRule("""
            @ll
            {
              Start @start = Wide;
              Wide @ll(6) = $A, $B, $C, $D | $A, $C, $C, $D;
            }
            """, "Wide");

        Assert.Equal(["A B -> 0", "A C -> 1"], entries);
    }

    // spec: RDPG-ANALYSIS-014(1)
    [Fact]
    public void LookaheadStringsRunThroughNonterminalsInTheProduction()
    {
        var entries = DecideRule("""
            @ll
            {
              Start @start = Outer;
              Outer @ll(3) = Pair, $C | Pair, $D;
              Pair = $A, $B;
            }
            """, "Outer");

        Assert.Equal(["A B C -> 0", "A B D -> 1"], entries);
    }

    // spec: RDPG-ANALYSIS-014(1)
    [Fact]
    public void LookaheadStringsContinueIntoWhatFollowsTheRule()
    {
        var entries = DecideRule("""
            @ll
            {
              Start @start = Short, $C, $E;
              Short @ll(3) = $A | $A, $C, $D;
            }
            """, "Short");

        Assert.Equal(["A C D -> 1", "A C E -> 0"], entries);
    }

    // spec: RDPG-ANALYSIS-014(2)
    [Fact]
    public void InputEndingAfterAPrefixTakesTheProductionThatEndsThere()
    {
        var entries = DecideRule("""
            @ll
            {
              Start @start = Tail;
              Tail @ll(2) = $A | $A, $B;
            }
            """, "Tail");

        Assert.Equal(["A -> 0", "A B -> 1"], entries);
    }

    // spec: RDPG-ANALYSIS-014(2), RDPG-ANALYSIS-014(4)
    [Fact]
    public void AnOperatorRuleEndsWhatLookaheadCanSeeAfterItsFirstToken()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Stmt;
              Stmt @ll(3) = Expr, $C | Expr, $D;
              Expr @op @first($Identifier) = ;
            }
            @op Expr
            {
              @left 10: $A;
              Atom @atom = $Identifier;
            }
            """);

        var error = Assert.Single(diagnostics.Items, d => d.Code == "LL_CONFLICT");
        Assert.Contains("LL(3)", error.Message, StringComparison.Ordinal);
        Assert.Contains("Identifier", error.Message, StringComparison.Ordinal);
        Assert.Equal(LLDecisionKind.Error, PlanFor(model, interner, "Stmt").Kind);
    }

    // spec: RDPG-ANALYSIS-004(4), RDPG-ANALYSIS-014(4)
    [Fact]
    public void TooLittleLookaheadIsAConflictNamingTheSharedPrefix()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Three;
              Three @ll(2) = $A, $B, $C | $A, $B, $D;
            }
            """);

        var error = Assert.Single(diagnostics.Items, d => d.Code == "LL_CONFLICT");
        Assert.Contains("LL(2)", error.Message, StringComparison.Ordinal);
        Assert.Contains("A B", error.Message, StringComparison.Ordinal);
        Assert.Contains("@guarded", error.Message, StringComparison.Ordinal);
        var plan = PlanFor(model, interner, "Three");
        Assert.Equal(LLDecisionKind.Error, plan.Kind);
        Assert.Equal(0, Assert.Single(plan.Entries).ProdIndex);
    }

    // spec: RDPG-ANALYSIS-014(3)
    [Fact]
    public void EmittedDecisionNestsOneSwitchPerLookaheadToken()
    {
        const string grammar = Tokens + """
            @ll
            {
              Start @start = Three, $E;
              Three @ll(3) = $A, $B, $C | $A, $B, $D | $A, $C | $B;
            }
            """;

        var csharp = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserProgramCSharp(grammar));
        Assert.Contains("switch (PeekKind(2))", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("PeekKind(3)", csharp, StringComparison.Ordinal);
    }

    private static List<string> DecideRule(string grammar, string ruleName)
    {
        var (model, diagnostics, interner) = Analyze(grammar);
        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var plan = PlanFor(model, interner, ruleName);
        Assert.Equal(LLDecisionKind.PeekK, plan.Kind);
        return
        [
            .. plan.LookaheadEntries
                .Select(entry =>
                    string.Join(" ", entry.Lookahead.Select(token => interner.Get(model.Tokens[token.Value].KindNameTextId))) +
                    $" -> {entry.ProdIndex}")
                .Order(StringComparer.Ordinal)
        ];
    }

    private static LLDecisionPlan PlanFor(GrammarModel model, StringInterner interner, string ruleName) =>
        model.LLDecisionPlans.Single(plan => interner.Get(model.Rules[plan.Rule.Value].NameTextId) == ruleName);

    private static (GrammarModel Model, DiagSink Diagnostics, StringInterner Interner) Analyze(string grammar)
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        var source = (grammar.Contains("@tokens", StringComparison.Ordinal) ? grammar : Tokens + grammar).AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(source, interner)), source, diagnostics, interner);
        var model = new GrammarPipeline(interner, diagnostics).Lower(parser.Parse());
        new AnalysisPipeline(interner, diagnostics).Analyze(model);

        // Analysis reports conflicts but discards the plans it built doing so.
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: false).BuildDecisionPlans();
        return (model, diagnostics, interner);
    }
}
