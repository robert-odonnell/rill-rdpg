namespace Rdpg.Planning.Plan;

public sealed class PlanInitializer(StartSetBuilder startSetBuilder)
{
    public void Plan(PlanBuildContext ctx)
    {
        ctx.DecisionByRule = ctx.GrammarModel.LLDecisionPlans
            .Select(plan => (plan, plan.Rule.Value))
            .ToDictionary(p => p.Value, p => p.plan);
        ctx.OptionalRules = [.. ctx.GrammarModel.OptionalRules];
        ctx.RepeatRules = [.. ctx.GrammarModel.RepeatRules];
        ctx.BnfByRule = ctx.GrammarModel.BnfRules.ToDictionary(r => r.Rule.Value);
        ctx.FirstTokensByRule = startSetBuilder.BuildFirstTokenMap(ctx.GrammarModel);
        ctx.RuleStartSetIds = startSetBuilder.BuildRuleStartSetIds(ctx.TokenSets, ctx.FirstTokensByRule);
    }
}



