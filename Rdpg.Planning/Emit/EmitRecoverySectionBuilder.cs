using Rdpg.Core.Emit;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitRecoverySectionBuilder(EmitBuildContext context)
{
    public EmitRecoveryTable Build()
    {
        var recoveryFuncs = BuildRecoveryFuncs();
        return new EmitRecoveryTable(recoveryFuncs);
    }

    private IReadOnlyList<EmitRecoveryFunc> BuildRecoveryFuncs()
    {
        var usedRules = CollectRecoveryRules();
        if (usedRules.Count == 0 || context.ParserPlan.RecoveryRuleSets.Length == 0)
        {
            return [];
        }

        return [.. context.ParserPlan.RecoveryRuleSets
            .Where(p => usedRules.Contains(p.Rule))
            .OrderBy(p => context.RuleName(p.Rule), StringComparer.Ordinal)
            .ThenBy(p => p.Rule.Value)
            .Select(payload => new EmitRecoveryFunc(
                payload.Rule.Value,
                context.MapRecoveryTokenSetId(payload.FollowSet),
                context.MapRecoveryTokenSetId(payload.SyncSet),
                context.MapRecoveryTokenSetId(payload.ExpectedSet)))];
    }

    private HashSet<RuleId> CollectRecoveryRules()
    {
        var used = new HashSet<RuleId>();
        foreach (var function in context.ParserPlan.Functions)
        {
            if (function.Ops.OfType<PlanDispatch>().Any(HasSyncOnNoMatch))
            {
                used.Add(function.Rule);
            }
        }

        foreach (var expr in context.ParserPlan.PrattExprs)
        {
            if ((expr.AtomProductions?.ProductionCases?.Length ?? 0) > 1)
            {
                used.Add(expr.AtomRule);
            }

            foreach (var localRule in expr.LocalRules)
            {
                if ((localRule.Productions?.ProductionCases?.Length ?? 0) > 1)
                {
                    used.Add(localRule.Rule);
                }
            }
        }

        return used;
    }

    private static bool HasSyncOnNoMatch(PlanDispatch dispatch)
        => dispatch.NoMatch.Kind == PlanNoMatchActionKind.Sync;
}
