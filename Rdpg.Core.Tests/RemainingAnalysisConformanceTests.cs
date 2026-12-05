using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class RemainingAnalysisConformanceTests
{
    // spec: RDPG-ANALYSIS-004(4)
    [Fact]
    public void UnresolvedConflictIsAnErrorButRetainsTheFirstClaimingProduction()
    {
        var (model, diagnostics, interner) = Lower("@ll { Start @start = $A, $B | $A, $C; }");
        new AnalysisPipeline(interner, diagnostics).Analyze(model);
        var error = Assert.Single(diagnostics.Items, d => d.Code == "LL_CONFLICT");
        Assert.Equal(DiagSeverity.Error, error.Severity);
        Assert.Contains("@ll(2)", error.Message, StringComparison.Ordinal);
        Assert.Contains("@guarded", error.Message, StringComparison.Ordinal);
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: false).BuildDecisionPlans();
        var plan = Assert.Single(model.LLDecisionPlans);
        Assert.Equal(LLDecisionKind.Error, plan.Kind);
        Assert.Equal(0, Assert.Single(plan.Entries).ProdIndex);
    }

    // spec: RDPG-ANALYSIS-006(1)
    [Theory]
    [InlineData("@ll { Start @start = $A; } @op Missing { Atom @atom = $A; }", "OP_NO_TARGET")]
    [InlineData("@ll { Start @start @op = ; } @op Start { Other = $A; }", "OP_NO_ATOM")]
    [InlineData("@ll { Start @start @op = ; } @op Start { First @atom = $A; Second @atom = $B; }", "OP_MULTI_ATOM")]
    public void InvalidOperatorBlocksReportTheirSpecificErrors(string grammar, string code)
    {
        var (model, diagnostics, _) = Lower(grammar);
        Assert.Contains(diagnostics.Items, d => d.Code == code && d.Severity == DiagSeverity.Error);
        if (code == "OP_NO_TARGET") Assert.Empty(model.PrattPlans);
    }

    // spec: RDPG-ANALYSIS-008(1)
    [Fact]
    public void LiveSuffixRetainsOnlyItsGuardPatternAndTransitiveBackingRules()
    {
        var (model, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze("""
            @tokens { Main { A: A; B: B; C: C; } }
            @ll { Start @start = Expr; Expr @op = ; Dead @op = ; }
            @op Expr {
              Atom @atom = $A;
              Tail = $B;
              Pat @pattern = Nested;
              Nested = $B;
              @suffix 10: Tail @virtual @guard { @try(%Pat) };
            }
            @op Dead {
              Atom @atom = $C;
              Tail = $C;
              Unused @pattern = $C;
              @suffix 10: Tail @virtual @guard { @try(%Unused) };
            }
            """);
        var live = Assert.Single(model.Patterns, p => interner.Get(p.NameTextId) == "Pat");
        Assert.Equal([live.Id.Value], analysis.RequiredGuardPatternIds);
        Assert.Single(analysis.RequiredGuardPlanIds);
        var nested = Assert.Single(model.Rules, r => interner.Get(r.NameTextId) == "Nested");
        Assert.Equal(new[] { live.BackingRule.Value, nested.Id.Value }.Order(), analysis.RequiredGuardRuleIds.Order());
    }

    private static (GrammarModel Model, DiagSink Diagnostics, StringInterner Interner) Lower(string grammar)
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        var source = ("@tokens { Main { A: A; B: B; C: C; } } " + grammar).AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(source, interner)), source, diagnostics, interner);
        return (new GrammarPipeline(interner, diagnostics).Lower(parser.Parse()), diagnostics, interner);
    }
}
