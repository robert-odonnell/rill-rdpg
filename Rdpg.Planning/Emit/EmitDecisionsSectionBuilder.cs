using System.Runtime.CompilerServices;
using Rdpg.Core.Emit;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitDecisionsSectionBuilder(EmitBuildContext context)
{
    public EmitDecisionsBuildResult Build()
    {
        var planIndex = new DispatchPlanIndex();
        CollectDispatchPlans(planIndex);

        var decisions = BuildDecisions(planIndex);
        var decisionFunctions = BuildDecisionFunctions(planIndex);
        var table = new EmitDecisionsTable(decisions, decisionFunctions);
        return new EmitDecisionsBuildResult(table, planIndex);
    }

    private void CollectDispatchPlans(DispatchPlanIndex planIndex)
    {
        foreach (var function in context.ParserPlan.Functions)
        {
            CollectDispatchPlans(function.Ops, planIndex);
        }
    }

    private void CollectDispatchPlans(IReadOnlyList<PlanOperation> actions, DispatchPlanIndex planIndex)
    {
        foreach (var action in actions)
        {
            switch (action)
            {
                case PlanDispatch dispatch:
                    planIndex.GetId(dispatch.Plan);
                    foreach (var decisionCase in dispatch.Cases)
                    {
                        CollectDispatchPlans(decisionCase.Actions, planIndex);
                    }
                    break;
                case PlanLoop loop:
                    foreach (var decisionCase in loop.BodyCases)
                    {
                        CollectDispatchPlans(decisionCase.Actions, planIndex);
                    }
                    break;
                case PlanOptionalTokens optional:
                    foreach (var decisionCase in optional.BodyCases)
                    {
                        CollectDispatchPlans(decisionCase.Actions, planIndex);
                    }
                    break;
            }
        }
    }

    private IReadOnlyList<EmitDecisionPlan> BuildDecisions(DispatchPlanIndex planIndex)
    {
        var decisions = new List<EmitDecisionPlan>(planIndex.Plans.Count);
        for (var i = 0; i < planIndex.Plans.Count; i++)
        {
            decisions.Add(ToEmitDecision(i, planIndex.Plans[i]));
        }

        return decisions;
    }

    internal static EmitDecisionPlan ToEmitDecision(int planId, PlanDispatchPlan plan) =>
        new(
                planId,
                plan.Kind switch
                {
                    PlanDispatchKind.Switch1 => EmitDispatchKind.Switch1,
                    PlanDispatchKind.IfChain1 => EmitDispatchKind.IfChain1,
                    PlanDispatchKind.SwitchK => EmitDispatchKind.SwitchK,
                    PlanDispatchKind.GuardedDispatch => EmitDispatchKind.GuardedDispatch,
                    PlanDispatchKind.Guarded => EmitDispatchKind.Guarded,
                    _ => EmitDispatchKind.Fallback
                },
                plan.LookaheadDepth,
                [.. plan.Entries.Select(e => new EmitDecisionEntry(e.Lookahead.Value, e.ProdIndex))],
                [.. plan.LookaheadEntries.Select(e => new EmitDecisionLookaheadEntry([.. e.Lookahead.Select(token => token.Value)], e.ProdIndex))],
                [.. plan.OrderedCases],
                plan.DefaultProdIndex,
                plan.CoverageSet,
                [.. plan.GateSets],
                [.. (plan.GuardEntries ?? []).Select(e => new EmitDecisionGuardEntry(
                    e.Lookahead.Value,
                    e.GuardPlanIndex,
                    e.ProdIndex,
                    e.Continuations?.Select(continuation => (IReadOnlyList<int>)[.. continuation.Select(token => token.Value)]).ToArray()))]);

    private IReadOnlyList<EmitDecisionFunction> BuildDecisionFunctions(DispatchPlanIndex planIndex)
    {
        var functions = new List<EmitDecisionFunction>();
        var emitted = new HashSet<int>();
        foreach (var function in context.ParserPlan.Functions)
        {
            var hasDispatch = function.Ops.Any(static op => op is PlanDispatch);
            if (!hasDispatch)
            {
                continue;
            }

            if (!emitted.Add(function.Rule.Value))
            {
                continue;
            }

            var firstDispatch = function.Ops.OfType<PlanDispatch>().First();
            var planId = planIndex.GetId(firstDispatch.Plan);
            functions.Add(new EmitDecisionFunction(function.Rule.Value, planId));
        }

        return functions;
    }
}

internal sealed record EmitDecisionsBuildResult(EmitDecisionsTable Table, DispatchPlanIndex PlanIndex);

internal sealed class DispatchPlanIndex
{
    private readonly Dictionary<PlanDispatchPlan, int> planIds = new(new ReferenceComparer<PlanDispatchPlan>());
    private readonly List<PlanDispatchPlan> plans = [];

    public IReadOnlyList<PlanDispatchPlan> Plans => plans;

    public int GetId(PlanDispatchPlan plan)
    {
        if (!planIds.TryGetValue(plan, out var id))
        {
            id = plans.Count;
            plans.Add(plan);
            planIds.Add(plan, id);
        }

        return id;
    }

    private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
    {
        public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
