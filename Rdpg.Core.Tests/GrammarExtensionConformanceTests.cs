using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Xunit;

namespace Rdpg.Core.Tests;

// Soft token groups, guard trial parses, guard cursors, loop progress, and
// policies on rules declared inside an operator block.
public sealed class GrammarExtensionConformanceTests
{
    private const string Tokens =
        "@tokens { Special { EndOfInput: EndOfInput; } Main { Identifier: Identifier; A: A; B: B; C: C; D: D; } " +
        "Words @soft($Identifier) { \"type\": TypeWord; } } ";

    // spec: RDPG-ANALYSIS-017(3)
    [Fact]
    public void TrialPrattClassifiesBeforeThresholdAndKeepsVirtualDeclarationOrder()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = Tried | $D;
              Tried @guard { @try(Wrapped) } = Wrapped;
              Wrapped = $A, Expr;
              Expr @op @first($B) = ;
            }
            @op Expr {
              @suffix 10: First @virtual @guard { @any($C) };
              @suffix 20: Second @virtual @guard { @any($C) };
              Atom @atom = $B;
              First @pattern = $C;
              Second @pattern = $C;
            }
            """);
        var trial = csharp[csharp.IndexOf("private bool GuardParse_Expr_bp", StringComparison.Ordinal)..];
        var first = trial.IndexOf("step = 2; bp = 10;", StringComparison.Ordinal);
        var second = trial.IndexOf("step = 2; bp = 20;", StringComparison.Ordinal);
        var threshold = trial.IndexOf("step == 0 || bp < minBp", StringComparison.Ordinal);
        Assert.True(first >= 0 && first < second && second < threshold);
        Assert.Contains("rightAssoc ? bp : bp + 1", trial, StringComparison.Ordinal);
    }

    // spec: RDPG-GRAMMAR-004(3)
    [Fact]
    public void ASoftTokenIsTakenWhereverItsBaseTokenIs()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Alias | Name ;
              Alias @ll(2) = "type", $A ;
              Name = $Identifier, $B ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var soft = Assert.Single(model.SoftTokens);
        Assert.Equal("TypeWord", TokenName(model, interner, soft.Key));
        Assert.Equal("Identifier", TokenName(model, interner, soft.Value));

        // `type` begins Alias only when an A follows; otherwise it is a name.
        var plan = PlanFor(model, interner, "Start");
        Assert.Equal(LLDecisionKind.Guarded, plan.Kind);
        var typeWord = plan.GuardEntries!.Where(entry => TokenName(model, interner, entry.Lookahead.Value) == "TypeWord").ToList();
        Assert.Equal(2, typeWord.Count);
        Assert.Equal(0, typeWord[0].ProdIndex);
        Assert.Equal("A", TokenName(model, interner, Assert.Single(Assert.Single(typeWord[0].Continuations!)).Value));
        Assert.Equal((-1, 1), (typeWord[1].GuardPlanIndex, typeWord[1].ProdIndex));
    }

    // spec: RDPG-GRAMMAR-004(3), RDPG-ANALYSIS-014(6)
    [Fact]
    public void ALookaheadStringThatBeginsWithABaseTokenBeginsWithItsSoftTokens()
    {
        // `type: B` is a Name, `type A` an Alias: only the second token tells.
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Choice ;
              Choice @ll(2) = $Identifier, ":", $B | "type", $A ;
            }
            """,
            "@tokens { Special { EndOfInput: EndOfInput; } Main { Identifier: Identifier; A: A; B: B; \":\": Colon; } Words @soft($Identifier) { \"type\": TypeWord; } } ");

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var plan = PlanFor(model, interner, "Choice");
        Assert.Equal(LLDecisionKind.PeekK, plan.Kind);
        var typeWord = plan.LookaheadEntries
            .Where(entry => TokenName(model, interner, entry.Lookahead[0].Value) == "TypeWord")
            .ToDictionary(entry => TokenName(model, interner, entry.Lookahead[1].Value), entry => entry.ProdIndex);
        Assert.Equal(new Dictionary<string, int> { ["Colon"] = 0, ["A"] = 1 }, typeWord);
    }

    // spec: RDPG-GRAMMAR-004(3)
    [Fact]
    public void ASoftGroupMustNameAToken()
    {
        var (_, diagnostics, _) = Analyze(
            "@ll { Start @start = $A ; }",
            "@tokens { Special { EndOfInput: EndOfInput; } Main { A: A; } Words @soft(Start) { \"type\": TypeWord; } } ");
        Assert.Contains(diagnostics.Items, d => d.Code == "SOFT_BAD_ARG" && d.Severity == DiagSeverity.Error);
    }

    // spec: RDPG-ANALYSIS-016(1)
    [Fact]
    public void AGuardsTrialParseDecidesAsTheParserWould()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll
            {
              Start @start = Tried | $A, $D ;
              Tried @guard { @try(Pair) } = Pair ;
              Pair @ll(2) = $A, $B | $A, $C ;
            }
            """);

        // The trial copy of Pair's decision reads the second token from the
        // trial position, and the trial parse switches on its answer.
        Assert.Contains("private int GuardChoose_Pair(int pos, int limitPos)", csharp, StringComparison.Ordinal);
        Assert.Contains("GuardPeekAhead(pos, 1, limitPos)", csharp, StringComparison.Ordinal);
        Assert.Contains("switch (GuardChoose_Pair(pos, limitPos))", csharp, StringComparison.Ordinal);
    }

    // spec: RDPG-ANALYSIS-016(2), RDPG-RECOVERY-013(1)
    [Fact]
    public void AGuardReadsTokensThroughCursorsOnlyTheRuntimeMoves()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll
            {
              Start @start = Tried | $A, $D ;
              Tried @guard @limit(8) { @try(Pair) } = Pair ;
              Pair @ll(2) = $A, $B | $A, $C ;
            }
            """);

        Assert.Contains("var limitPos = global::System.Math.Min(outerLimit, GuardLimit(basePos, 8));", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("pos + ", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("pos++", csharp, StringComparison.Ordinal);
    }

    // spec: RDPG-RECOVERY-010(1)
    [Fact]
    public void EveryLoopIterationMustConsumeInput()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll
            {
              Start @start = { $A }@loop, { $B }@loop, $C ;
            }
            """);

        // Each loop has its own mark, checked from the second iteration on.
        Assert.Contains("var loopMark0 = CaptureRecoveryPosition();", csharp, StringComparison.Ordinal);
        Assert.Contains("var loopMark1 = CaptureRecoveryPosition();", csharp, StringComparison.Ordinal);
        Assert.Contains("if (loopEntered0) EnsureRecoveryProgress(loopMark0);", csharp, StringComparison.Ordinal);
        Assert.Contains("if (loopEntered1) EnsureRecoveryProgress(loopMark1);", csharp, StringComparison.Ordinal);
    }

    // spec: RDPG-ANALYSIS-014(5)
    [Fact]
    public void ARuleInsideAnOperatorBlockCanDeclareLookahead()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Expr ;
              Expr @op @first($A) = ;
            }

            @op Expr
            {
              Atom @atom = Pair ;
              Pair @ll(2) = $A, $B | $A, $C ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        Assert.Equal(LLDecisionKind.PeekK, PlanFor(model, interner, "Pair").Kind);
    }

    // spec: RDPG-ANALYSIS-003(3)
    [Fact]
    public void WhatFollowsAnOperatorRuleFollowsTheRulesItsTableCalls()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Expr, $D ;
              Expr @op @first($A) = ;
            }

            @op Expr
            {
              @left 10: $B ;
              @suffix 20: $C -> Tail ;
              Atom @atom = $A ;
              Tail = $C, $A ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        foreach (var ruleName in new[] { "Atom", "Tail" })
        {
            var ruleId = model.Rules.FindIndex(rule => interner.Get(rule.NameTextId) == ruleName);
            var follow = Enumerable.Range(0, model.Tokens.Count)
                .Where(token => model.Follow[ruleId].Contains(token))
                .Select(token => TokenName(model, interner, token))
                .Order(StringComparer.Ordinal);
            Assert.Equal(["B", "C", "D"], follow);
        }
    }

    [Theory]
    [InlineData("@expected(0, \"Expected.\")", "RULE_DIAGNOSTIC_ARG")]
    [InlineData("@reject(1)", "RULE_DIAGNOSTIC_ARG")]
    [InlineData("@reject(1, \"Bad.\") @expected(2, \"Expected.\")", "RULE_DIAGNOSTIC_DUPLICATE")]
    public void DiagnosticAttributesRequireOneCodeAndMessage(string attributes, string error)
    {
        var (_, diagnostics, _) = Analyze($"@ll {{ Start @start {attributes} = $A ; }}");
        Assert.Contains(diagnostics.Items, diagnostic => diagnostic.Code == error);
    }

    private static string TokenName(GrammarModel model, StringInterner interner, int token) =>
        interner.Get(model.Tokens[token].KindNameTextId);

    private static LLDecisionPlan PlanFor(GrammarModel model, StringInterner interner, string ruleName) =>
        model.LLDecisionPlans.Single(plan => interner.Get(model.Rules[plan.Rule.Value].NameTextId) == ruleName);

    private static (GrammarModel Model, DiagSink Diagnostics, StringInterner Interner) Analyze(string grammar, string tokens = Tokens)
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        var source = (tokens + grammar).AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(source, interner)), source, diagnostics, interner);
        var model = new GrammarPipeline(interner, diagnostics).Lower(parser.Parse());
        new AnalysisPipeline(interner, diagnostics).Analyze(model);

        // Analysis reports conflicts but discards the plans it built doing so.
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: false).BuildDecisionPlans();
        return (model, diagnostics, interner);
    }
}
