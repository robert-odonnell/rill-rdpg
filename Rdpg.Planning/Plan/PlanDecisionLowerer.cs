using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class PlanDecisionLowerer
{
    public List<PlanOperation> Lower(PlanBuildContext ctx, BnfRule bnfRule, PlanProductionOperationEmitter emitter)
    {
        List<PlanDecisionCase> cases = [];
        for (var i = 0; i < bnfRule.Productions.Count; i++)
        {
            var prod = bnfRule.Productions[i];
            cases.Add(new(i, PlanCaseActionPipeline.Materialize(emitter.Build(prod), PlanCaseContext.DispatchCase)));
        }
        ctx.DecisionByRule.TryGetValue(bnfRule.Rule.Value, out var plan);
        if (plan is null)
        {
            return [];
        }

        var decision = ctx.DecisionPlanner.BuildDecisionOp(plan, cases);
        return [decision];
    }
}



