using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;

namespace Rdpg.Planning.Plan;

public sealed class PlanFunctionBuilder(PlanDecisionLowerer decisionLowerer, PlanSpecialRuleBuilder specialRuleBuilder)
{
    public void Plan(PlanBuildContext ctx)
    {
        var reachable = ctx.GrammarModel.ReachableRules;
        var emitter = new PlanProductionOperationEmitter(ctx, specialRuleBuilder);

        foreach (var bnfRule in ctx.GrammarModel.BnfRules)
        {
            var ruleId = bnfRule.Rule.Value;
            if (reachable.Count > 0 && !reachable.Contains(ruleId))
            {
                continue;
            }

            // Optionals and repeats are inlined at each use, except those that
            // guards decide, which keep a function of their own.
            var isOptionalOrRepeat = ctx.RepeatRules.Contains(ruleId) || ctx.OptionalRules.Contains(ruleId);
            if (isOptionalOrRepeat &&
                !(ctx.DecisionByRule.TryGetValue(ruleId, out var decision) && decision.Kind == LLDecisionKind.Guarded))
            {
                continue;
            }

            var rule = ctx.GrammarModel.Rules[ruleId];
            var kind = rule.Scope == RuleScope.OPLocal ? PlanFunctionKind.OPLocalRule : PlanFunctionKind.LLRule;
            var ops = new List<PlanOperation>();
            var attached = ctx.GrammarModel.RuleLevels.TryGetValue(ruleId, out var level);
            if (attached)
            {
                // RDPG-ANALYSIS-021(1): a decision asks the level only where it has
                // another production to choose, so the rule checks it on every path.
                ops.Add(new PlanRequireLevel(level));
            }

            ops.Add(new PlanMarkNode(rule.Id));
            if (ctx.GrammarModel.RuleDiagnostics.TryGetValue(ruleId, out var diagnostic))
            {
                // The grammar lexer decodes escapes and keeps the enclosing quotes.
                var message = ctx.Interner.Get(diagnostic.MessageTextId)[1..^1];
                ops.Add(new PlanRuleDiagnostic(diagnostic.Code, message, diagnostic.Reject));
            }

            if (ctx.GrammarModel.RuleSplitScopes.TryGetValue(ruleId, out var splitMode) && splitMode.Value >= 0)
            {
                ops.Add(new PlanBeginSplit(splitMode.Value));
            }

            if (bnfRule.Productions.Count == 1)
            {
                var prod = bnfRule.Productions[0];
                ops.AddRange(emitter.Build(prod));
            }
            else if (specialRuleBuilder.TryBuildOptional(bnfRule, out var optional))
            {
                ops.Add(optional);
            }
            else
            {
                // Choosing no production of an optional or a repeat is how it
                // matches nothing, not an error to recover from.
                ops.AddRange(decisionLowerer.Lower(ctx, bnfRule, emitter).Select(op =>
                    isOptionalOrRepeat && op is PlanDispatch dispatch
                        ? dispatch with { NoMatch = new PlanNoMatchPlan(PlanNoMatchActionKind.None, bnfRule.Rule) }
                        : op));
            }

            if (ctx.GrammarModel.RuleSplitScopes.TryGetValue(ruleId, out splitMode) && splitMode.Value >= 0)
            {
                ops.Add(new PlanEndSplit());
            }
            ops.Add(new PlanCommitNode(rule.Id));
            // A rule both `@sealed` and `@attach`ed is sealed: no operator continues
            // it, which includes every operator tighter than its level.
            if (ctx.GrammarModel.SealedRules.Contains(ruleId))
            {
                ops.Add(new PlanSeal());
            }
            else if (attached)
            {
                // RDPG-RECOVERY-022: no operator tighter than the rule's level continues it.
                ops.Add(new PlanSealAt(level));
            }
            ops.Add(new PlanReturn());
            ctx.Functions.Add(new(kind, rule.Id, [.. ops]));
        }
    }
}



