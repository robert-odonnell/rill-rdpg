using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Rdpg.Planning.Plan;
using Rdpg.Planning.Helpers;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class AnalysisClauseConformanceTests
{
#pragma verifies RDPG-ANALYSIS-003(2)
    [Fact]
    public void FixedPointComputationRejectsNonconvergenceInsteadOfPublishingPartialFacts()
    {
        var computation = new NonconvergingSet();
        var error = Assert.Throws<InvalidOperationException>(() => computation.Compute(
            new GrammarModel(), new Dictionary<int, int>(), BitSet.Empty, [], []));
        Assert.Contains("iteration budget", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, computation.Steps);
    }

    private sealed class NonconvergingSet : ComputeSet
    {
        public int Steps { get; private set; }
        protected override bool Step(GrammarModel model, IReadOnlyDictionary<int, int> symbols, BitSet nullable, BitSet[] first, BitSet[] follow)
        {
            Steps++;
            return true;
        }
    }

#pragma verifies RDPG-ANALYSIS-004(1), RDPG-ANALYSIS-004(3)
    [Theory]
    [InlineData("Start @start = $A | $B;", LLDecisionKind.Switch)]
    [InlineData("Start @start @ll(2) = $A, $B | $A, $C;", LLDecisionKind.PeekK)]
    public void DisjointLookaheadSelectsTheSpecifiedDispatch(string rule, LLDecisionKind kind)
    {
        var (model, _, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(
            "@tokens { Main { A: A; B: B; C: C; } } " + rule);
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: true).BuildDecisionPlans();
        var decision = Assert.Single(model.LLDecisionPlans);
        Assert.Equal(kind, decision.Kind);
        if (kind == LLDecisionKind.PeekK)
            Assert.Equal(2, decision.LookaheadEntries.Count);
        else
            Assert.Equal(2, decision.Entries.Count);
    }

#pragma verifies RDPG-ANALYSIS-007(1)
    [Fact]
    public void AGroupInAnEntrysGuardIsTriedByTheGuardButIsNoParseFunction()
    {
        var (model, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze("""
            @tokens { Main { A: A; B: B; C: C; } }
            Start @start = Expr;
            Expr @op(Ops) = Atom ;
            @operators Ops { @level tail { @suffix: Tail @virtual @guard { @try(( $B | $C ), $A) }; } }
            Atom = $A;
            Tail = ( $B | $C ), $A;
            """);
        var group = Assert.Single(model.Rules, r => r.Synthetic && interner.Get(r.NameTextId).StartsWith("__syn_guard", StringComparison.Ordinal));
        Assert.Contains(group.Id.Value, analysis.RequiredGuardRuleIds);
        Assert.DoesNotContain(group.Id.Value, analysis.ReachableRuleIds);
        var plan = new PlanBuilder(model, analysis, interner, new DiagSink()).Build();
        Assert.DoesNotContain(plan.Functions, function => function.Rule == group.Id);
        Assert.Contains(plan.GuardGrammarRules, rule => rule.Rule == group.Id);
    }

#pragma verifies RDPG-ANALYSIS-007(1), RDPG-ANALYSIS-007(2), RDPG-ANALYSIS-008(2)
    [Fact]
    public void ReachabilityPrunesEmissionButNotAnalyzedRecoveryFacts()
    {
        var (model, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze("""
            @tokens { Main { A: A; B: B; } }
            Start @start = Live; Live = $A; Dead = $B;
            """);
        Assert.Equal(3, model.Rules.Count);
        Assert.Equal(3, analysis.RuleTokenSets.Length);
        Assert.Equal(2, analysis.ReachableRuleIds.Length);
        var dead = Assert.Single(Enumerable.Range(0, model.Rules.Count).Except(analysis.ReachableRuleIds));
        Assert.Contains(analysis.RuleTokenSets, set => set.Rule.Value == dead);
        var plan = new PlanBuilder(model, analysis, interner, new DiagSink()).Build();
        Assert.DoesNotContain(plan.Functions, function => function.Rule.Value == dead);
        Assert.DoesNotContain(plan.RecoveryRuleSets, set => set.Rule.Value == dead);
        Assert.Empty(analysis.RequiredGuardPlanIds);
        Assert.Empty(analysis.RequiredGuardPatternIds);
        Assert.Empty(analysis.RequiredGuardRuleIds);
        Assert.Empty(plan.GuardPlans);
    }

#pragma verifies RDPG-ANALYSIS-007(3)
    [Fact]
    public void WithoutAStartRuleAllRulesRemainReachable()
    {
        var (model, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze("""
            @tokens { Main { A: A; B: B; } }
            First = $A; Second = $B;
            """);
        Assert.Equal(2, analysis.ReachableRuleIds.Length);
        var plan = new PlanBuilder(model, analysis, interner, new DiagSink()).Build();
        Assert.Equal(analysis.ReachableRuleIds.Order(), plan.Functions.Select(f => f.Rule.Value).Order());
    }

#pragma verifies RDPG-ANALYSIS-010
    [Theory]
    [InlineData("First = $A;", "NO_START", DiagSeverity.Warn)]
    [InlineData("First @start = $A; Second @start = $A;", "DUPLICATE_START", DiagSeverity.Error)]
    public void StructuralStartValidationAlwaysRuns(string rules, string code, DiagSeverity severity)
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        var source = ("@tokens { Main { A: A; } } " + rules).AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(source, interner)), source, diagnostics, interner);
        var model = new GrammarPipeline(interner, diagnostics).Lower(parser.Parse());
        new AnalysisPipeline(interner, diagnostics).Analyze(model);
        Assert.Contains(diagnostics.Items, diagnostic => diagnostic.Code == code && diagnostic.Severity == severity);
    }

#pragma verifies RDPG-ANALYSIS-012(1), RDPG-ANALYSIS-012(2)
    [Fact]
    public void FinalizationClosesEveryMutationGateway()
    {
        var model = new GrammarModel();
        var builder = model.CreateBuilder();
        var span = SourceSpan.Empty;
        var guard = new GuardAndExpr([], span);
        builder.AddGuardPlan(1, guard, span);
        builder.AddGuardPlan(2, guard, span);
        model.RuleGuardPlans.Set(0, 1);
        model.ReplaceGuardRequiredPlans([1]);
        var interner = new StringInterner();
        var ownerName = interner.Intern("Owner");
        var synth = new SynthFactory(interner, model);
        RuleId GetSynth(int source) => synth.GetOrCreateSynth(default, ownerName, SynthKind.Group,
            source, span);
        var existing = GetSynth(0);
        var ownedSets = model.GuardRequiredPlans;
        var ownedRules = model.Rules;
        var ownedMap = model.RuleGuardPlans;
        var sourceBits = new BitSet(64);
        var sourceMap = new Dictionary<int, BitSet> { [1] = sourceBits };
        model.SetLLSets(sourceBits, [sourceBits], [sourceBits], [sourceMap]);
        var tokens = new List<int> { 1 };
        model.RuleTokenSets.Add(new(default, tokens, tokens, tokens));
        model.ResetLLDecisionStorage();
        model.FinalizeForEmission();
        Assert.True(model.IsFinalized);
        Assert.Throws<InvalidOperationException>(() => model.CreateBuilder());
        Assert.Throws<InvalidOperationException>(() => model.ReplaceGuardStorage([]));
        Assert.Throws<InvalidOperationException>(() => model.ReplaceGuardRequiredPlans([]));
        Assert.Throws<InvalidOperationException>(model.ResetLLDecisionStorage);
        Assert.Throws<InvalidOperationException>(model.FinalizeForEmission);
        Assert.Throws<InvalidOperationException>(() => builder.AddGuardPlan(3, guard, span));
        Assert.Throws<InvalidOperationException>(() => builder.AddBnfRule(existing, [], span));
        Assert.Throws<InvalidOperationException>(() => new GuardCompactor().Optimize(model));
        Assert.Equal(1, model.RuleGuardPlans[0]);
        Assert.Equal(2, model.GuardPlans.Count);
        Assert.Throws<InvalidOperationException>(() => new AnalysisResult().HydrateAnalyzedFactsInto(model));
        Assert.Contains(1, model.GuardRequiredPlans);
        Assert.Equal(existing, GetSynth(0));
        Assert.Throws<InvalidOperationException>(() => GetSynth(1));
        Assert.Single(model.Rules);
        Assert.Throws<InvalidOperationException>(() => ownedRules.Clear());
        Assert.Throws<InvalidOperationException>(() => ownedSets.Add(2));
        Assert.Throws<InvalidOperationException>(() => ownedMap.Set(1, 2));
        Assert.Throws<NotSupportedException>(() => ((IList<RuleSymbol>)ownedRules).Clear());
        Assert.Throws<NotSupportedException>(() => ((IDictionary<int, int>)ownedMap).Clear());
        tokens.Clear();
        Assert.Equal([1], model.RuleTokenSets[0].Expected);
        var savedTokens = (IList<int>)model.RuleTokenSets[0].Expected;
        Assert.Throws<NotSupportedException>(savedTokens.Clear);
        sourceBits.Add(3);
        sourceMap.Clear();
        Assert.False(model.Nullable.Contains(3));
        Assert.False(model.First[0].Contains(3));
        Assert.False(model.Follow[0].Contains(3));
        Assert.False(model.Follow2[0][1].Contains(3));
        Assert.Throws<InvalidOperationException>(() => model.Follow2[0][1].Add(3));
    }
}
