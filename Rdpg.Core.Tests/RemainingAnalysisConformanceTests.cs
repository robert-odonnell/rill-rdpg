using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class RemainingAnalysisConformanceTests
{
#pragma verifies RDPG-ANALYSIS-004(4)
    [Fact]
    public void UnresolvedConflictIsAnErrorButRetainsTheFirstClaimingProduction()
    {
        var (model, diagnostics, interner) = Lower("Start @start = $A, $B | $A, $C;");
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

#pragma verifies RDPG-ANALYSIS-006(1)
    [Theory]
    [InlineData("Start @start @op(Missing) = Atom ; Atom = $A;", "OP_UNKNOWN_TABLE")]
    [InlineData("Start @start @op(Ops) = $A | $B ; @operators Ops { @level additive { @left: $C; } }", "OP_ENTRY_ATOM")]
    [InlineData("Start @start @op(Ops) = Atom ; Atom = $A; @operators Ops { @level additive { @left: $C; } } @operators Ops { @level plus { @left: $C; } }", "OP_DUP")]
    public void InvalidOperatorEntriesReportTheirSpecificErrors(string grammar, string code)
    {
        var (model, diagnostics, _) = Lower(grammar);
        Assert.Contains(diagnostics.Items, d => d.Code == code && d.Severity == DiagSeverity.Error);
        // An entry with no table or no operand is not planned.
        if (code != "OP_DUP") Assert.Empty(model.PrattPlans);
    }

#pragma verifies RDPG-ANALYSIS-008(1)
    [Fact]
    public void LiveSuffixRetainsOnlyItsGuardPatternAndTransitiveBackingRules()
    {
        var (model, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze("""
            @tokens { Main { A: A; B: B; C: C; } }
            Start @start = Expr;
            Expr @op(Live) = Atom ;
            Dead @op(Unreached) = DeadAtom ;
            @operators Live { @level tail { @suffix: Tail @virtual @guard { @try(%Pat) }; } }
            @operators Unreached { @level deadTail { @suffix: DeadTail @virtual @guard { @try(%Unused) }; } }
            Atom = $A;
            Tail = $B;
            Pat @pattern = Nested;
            Nested = $B;
            DeadAtom = $C;
            DeadTail = $C;
            Unused @pattern = $C;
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
