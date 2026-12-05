using Rdpg.Core.Text;
using Rdpg.Core.Diag;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Rdpg.Planning.Grammar.Recovery;

namespace Rdpg.Planning.Plan;

public sealed class PlanBuilder(GrammarModel grammarProgram, AnalysisResult analysisResult, IInterner interner, DiagSink diags)
{
    public ParserPlan Build()
    {
        analysisResult.HydrateAnalyzedFactsInto(grammarProgram);

        // Planning stage owns executable dispatch/recovery/guard shaping.
        new ConflictPlanner(grammarProgram, diags, interner, emitDiagnostics: false).BuildDecisionPlans();
        new RecoveryPlanner().BuildRecoveryEmissionSets(grammarProgram);
        new GuardCompactor().Optimize(grammarProgram);
        new GuardDispatchPlanner().Compute(grammarProgram);

        var context = new PlanBuildContext(grammarProgram, analysisResult, interner);
        var startSetBuilder = new StartSetBuilder();
        var initializer = new PlanInitializer(startSetBuilder);
        var decisionLowerer = new PlanDecisionLowerer();
        var specialRuleBuilder = new PlanSpecialRuleBuilder(context, startSetBuilder);
        var functionBuilder = new PlanFunctionBuilder(decisionLowerer, specialRuleBuilder);
        var prattBuilder = new PlanPrattBuilder();
        var programFinalizer = new PlanProgramFinalizer();

        initializer.Plan(context);
        functionBuilder.Plan(context);
        prattBuilder.Plan(context);
        var program = programFinalizer.Plan(context);

        PlanDispatchCaseValidator.Validate(program);
        return program;
    }
}



