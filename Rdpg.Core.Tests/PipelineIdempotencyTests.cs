using Rdpg.Core.Diag;
using Rdpg.Core.Emit;
using Rdpg.Planning.Emit;
using Rdpg.Planning.Plan;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class PipelineIdempotencyTests
{
    private const string Grammar = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
          }
        }

        @ll
        {
          Start @start = $A | $B;
        }
        """;

    // spec: RDPG-ANALYSIS-002(2), RDPG-CONFORM-002(1), RDPG-CONFORM-002(3)
    [SnapshotGuardFact]
    public void AnalysisThenPlan_DoubleBuild_IsDeterministicAndResidueFree()
    {
        var (grammarModel, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(Grammar);

        var diags1 = new DiagSink();
        var plan1 = new PlanBuilder(grammarModel, analysis, interner, diags1).Build();
        var llDecisionCountAfterFirstBuild = grammarModel.LLDecisionPlans.Count;

        var diags2 = new DiagSink();
        var plan2 = new PlanBuilder(grammarModel, analysis, interner, diags2).Build();

        Assert.Equal(llDecisionCountAfterFirstBuild, grammarModel.LLDecisionPlans.Count);
        Assert.DoesNotContain(diags1.Items, d => d.Severity == DiagSeverity.Error);
        Assert.DoesNotContain(diags2.Items, d => d.Severity == DiagSeverity.Error);

        var emit1 = new EmitParserProgramBuilder(plan1, interner).Build();
        var emit2 = new EmitParserProgramBuilder(plan2, interner).Build();
        var dsl1 = ParserDslPrettyPrinter.Print(ParserDslProgram.Build(emit1));
        var dsl2 = ParserDslPrettyPrinter.Print(ParserDslProgram.Build(emit2));

        Assert.Equal(TestPipelineHelpers.Normalize(dsl1), TestPipelineHelpers.Normalize(dsl2));
    }
}
