using System.Runtime.CompilerServices;
using Rdpg.Core.Ast;
using Rdpg.Core.Emit;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitGuardsSectionBuilder(EmitBuildContext context)
{
    private readonly List<EmitGuardNode> flattenedGuardNodes = [];
    private readonly List<EmitGuardAtom> flattenedGuardAtoms = [];
    private readonly Dictionary<GuardExpr, int> guardNodeIndexByExpr = new(new ReferenceComparer<GuardExpr>());
    private readonly Dictionary<GuardAtomPlan, int> guardAtomIndexByAtom = new(new ReferenceComparer<GuardAtomPlan>());
    private readonly Dictionary<int, int> guardPlanRootById = [];
    private bool guardsFlattened;

    public EmitGuardsTable Build()
    {
        var guardNodes = BuildGuardNodes();
        var guardAtoms = BuildGuardAtoms();
        var guardPatternDispatch = context.ParserPlan.GuardPatternDispatch
            .Select(p => new EmitGuardPatternDispatch(p.Pattern.Value, p.Rule.Value))
            .ToList();
        var guardRules = BuildGuardRulePayloads();
        var guardPlans = CollectGuardPlans();
        return new EmitGuardsTable(guardPlans, guardNodes, guardAtoms, guardPatternDispatch, guardRules);
    }

    private IReadOnlyList<EmitGuardNode> BuildGuardNodes()
    {
        EnsureGuardsFlattened();
        return flattenedGuardNodes;
    }

    private IReadOnlyList<EmitGuardAtom> BuildGuardAtoms()
    {
        EnsureGuardsFlattened();
        return flattenedGuardAtoms;
    }

    private void EnsureGuardsFlattened()
    {
        if (guardsFlattened)
        {
            return;
        }

        for (var planId = 0; planId < context.ParserPlan.GuardPlans.Length; planId++)
        {
            var rootIndex = FlattenGuardExpr(context.ParserPlan.GuardPlans[planId].Root);
            guardPlanRootById[planId] = rootIndex;
        }

        guardsFlattened = true;
    }

    private int FlattenGuardExpr(GuardExpr expr)
    {
        if (guardNodeIndexByExpr.TryGetValue(expr, out var existing))
        {
            return existing;
        }

        // Recursively flatten children first (this grows the list),
        // then add this node and compute its index.
        EmitGuardNode node = expr switch
        {
            GuardOrExpr orExpr => new EmitGuardNode(EmitGuardNodeKind.Or, [.. orExpr.Children.Select(FlattenGuardExpr)], -1),
            GuardAndExpr andExpr => new EmitGuardNode(EmitGuardNodeKind.And, [.. andExpr.Children.Select(FlattenGuardExpr)], -1),
            GuardNotExpr notExpr => new EmitGuardNode(EmitGuardNodeKind.Not, [FlattenGuardExpr(notExpr.Child)], -1),
            GuardSplitExpr splitExpr => new EmitGuardNode(EmitGuardNodeKind.Split, [FlattenGuardExpr(splitExpr.Child)], -1, splitExpr.SplitModeId.Value),
            GuardAtomExpr atomExpr => new EmitGuardNode(EmitGuardNodeKind.Atom, Array.Empty<int>(), FlattenGuardAtom(atomExpr.Atom)),
            _ => new EmitGuardNode(EmitGuardNodeKind.Atom, Array.Empty<int>(), -1)
        };

        var nodeIndex = flattenedGuardNodes.Count;
        guardNodeIndexByExpr[expr] = nodeIndex;
        flattenedGuardNodes.Add(node);
        return nodeIndex;
    }

    private int FlattenGuardAtom(GuardAtomPlan atom)
    {
        if (guardAtomIndexByAtom.TryGetValue(atom, out var existing))
        {
            return existing;
        }

        var atomIndex = flattenedGuardAtoms.Count;
        guardAtomIndexByAtom[atom] = atomIndex;

        var args = atom.Args
            .Select(arg => new EmitGuardArg(
                arg.Kind == GuardArgKind.Token ? EmitGuardArgKind.Token : EmitGuardArgKind.Pattern,
                arg.Id))
            .ToArray();

        flattenedGuardAtoms.Add(new EmitGuardAtom(atom.Kind switch
        {
            AstGuardAtomKind.Any => EmitGuardAtomKind.Any,
            AstGuardAtomKind.Sequence => EmitGuardAtomKind.Sequence,
            AstGuardAtomKind.Newline => EmitGuardAtomKind.Newline,
            AstGuardAtomKind.Level => EmitGuardAtomKind.Level,
            _ => EmitGuardAtomKind.Try
        }, args, atom.Level));

        return atomIndex;
    }

    private IReadOnlyList<EmitGuardRulePayload> BuildGuardRulePayloads()
    {
        var guardRules = new List<EmitGuardRulePayload>(context.ParserPlan.GuardGrammarRules.Length);
        foreach (var grammarRule in context.ParserPlan.GuardGrammarRules)
        {
            var productions = new List<EmitGuardProduction>(grammarRule.Productions.Length);
            foreach (var production in grammarRule.Productions)
            {
                var symbols = new List<EmitGuardProductionSymbol>(production.Symbols.Length);
                foreach (var symbol in production.Symbols)
                {
                    switch (symbol.Kind)
                    {
                        case PlanGrammarSymbolKind.Terminal:
                            symbols.Add(new EmitGuardProductionSymbol(EmitGuardSymbolKind.Terminal, symbol.Id));
                            break;
                        case PlanGrammarSymbolKind.NonTerminal:
                            symbols.Add(new EmitGuardProductionSymbol(EmitGuardSymbolKind.NonTerminal, symbol.Id));
                            break;
                        default:
                            symbols.Add(new EmitGuardProductionSymbol(EmitGuardSymbolKind.Epsilon, -1));
                            break;
                    }
                }

                productions.Add(new EmitGuardProduction(symbols));
            }

            guardRules.Add(new EmitGuardRulePayload(
                grammarRule.Rule.Value,
                productions,
                grammarRule.Decision is { } decision ? EmitDecisionsSectionBuilder.ToEmitDecision(-1, decision) : null,
                grammarRule.SplitModeId,
                grammarRule.Sealed,
                grammarRule.SealLevel));
        }

        return guardRules;
    }

    private IReadOnlyList<EmitGuardPlan> CollectGuardPlans()
    {
        EnsureGuardsFlattened();
        var selectedPlanIds = new SortedSet<int>();

        foreach (var expr in context.ParserPlan.PrattExprs)
        {
            if (!context.ParserPlan.ReachableRuleIds.Contains(expr.Rule.Value))
            {
                continue;
            }

            foreach (var suffix in expr.VirtualSuffixes)
            {
                if (suffix.GuardPlanIndex >= 0)
                {
                    selectedPlanIds.Add(suffix.GuardPlanIndex);
                }
            }
        }

        foreach (var planId in context.ParserPlan.RequiredGuardPlanIds)
        {
            if (planId >= 0)
            {
                selectedPlanIds.Add(planId);
            }
        }

        var plans = new List<EmitGuardPlan>();
        foreach (var planId in selectedPlanIds)
        {
            if (planId < 0 || planId >= context.ParserPlan.GuardPlans.Length)
            {
                continue;
            }

            var plan = context.ParserPlan.GuardPlans[planId];
            if (!guardPlanRootById.TryGetValue(planId, out var rootNode))
            {
                continue;
            }

            plans.Add(new EmitGuardPlan(planId, plan.Limit, rootNode));
        }

        return plans;
    }

    private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
    {
        public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
