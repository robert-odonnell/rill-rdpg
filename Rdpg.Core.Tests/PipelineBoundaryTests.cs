using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Plan;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

#pragma verifies RDPG-CONFORM-001(1)
public sealed class PipelineBoundaryTests
{
    private const string GrammarSource = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
          }
        }

        Start @start = $A | $B;
        """;

#pragma verifies RDPG-CONFORM-001(2)
    [SnapshotGuardFact]
    public void GrammarStage_DoesNotPopulatePlanningArtifacts()
    {
        var (grammarProgram, _, _) = ParseLowerAndAnalyze(GrammarSource, runAnalysis: false);

        Assert.Empty(grammarProgram.LLDecisionPlans);
        Assert.Empty(grammarProgram.RecoveryRuleSets);
        Assert.Empty(grammarProgram.GuardPatternDispatchTable);
    }

#pragma verifies RDPG-ANALYSIS-001(1), RDPG-ANALYSIS-001(2), RDPG-CONFORM-001(3)
    [SnapshotGuardFact]
    public void AnalyseStage_ProducesFactsWithoutDispatchPlans()
    {
        var (grammarProgram, analysis, _) = ParseLowerAndAnalyze(GrammarSource, runAnalysis: true);

        Assert.NotEmpty(analysis.First);
        Assert.NotEmpty(analysis.Follow);
        Assert.NotEmpty(analysis.ReachableRuleIds);
        Assert.Empty(grammarProgram.LLDecisionPlans);
        Assert.Empty(grammarProgram.RecoveryRuleSets);
    }

#pragma verifies RDPG-ANALYSIS-001(2), RDPG-CONFORM-001(4)
    [SnapshotGuardFact]
    public void PlanStage_ProducesExecutableDispatch()
    {
        var (grammarProgram, analysis, interner) = ParseLowerAndAnalyze(GrammarSource, runAnalysis: true);
        var diags = new DiagSink();

        var parserPlan = new PlanBuilder(grammarProgram, analysis, interner, diags).Build();
        Assert.Contains(parserPlan.Functions, f => f.Ops.OfType<PlanDispatch>().Any());
    }

    private static (GrammarModel GrammarModel, AnalysisResult Analysis, StringInterner Interner) ParseLowerAndAnalyze(string source, bool runAnalysis)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var ast = parser.Parse();
        var grammarProgram = new GrammarPipeline(interner, diags).Lower(ast);
        var analysis = runAnalysis
            ? new AnalysisPipeline(interner, diags).Analyze(grammarProgram)
            : AnalysisResult.Capture(grammarProgram);

        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        return (grammarProgram, analysis, interner);
    }
}

