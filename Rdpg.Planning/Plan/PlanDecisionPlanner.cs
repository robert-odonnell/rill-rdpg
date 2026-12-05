using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;

namespace Rdpg.Planning.Plan;

public sealed class PlanDecisionPlanner(PlanBuildContext context)
{
    private PlanBuildContext Context { get; } = context;

    public List<PlanDecisionEntry> ExtractDecisionEntries(LLDecisionPlan plan)
    {
        if (plan.Kind == LLDecisionKind.PeekK)
        {
            return [];
        }

        return [.. plan.Entries.Select(e => new PlanDecisionEntry(e.Lookahead, e.ProdIndex))];
    }

    public List<PlanDecisionLookaheadEntry> ExtractDecisionLookaheadEntries(LLDecisionPlan plan)
    {
        if (plan.Kind != LLDecisionKind.PeekK)
            return [];

        return BuildDecisionLookaheadEntries(plan);
    }

    public PlanOperation BuildDecisionOp(LLDecisionPlan plan, List<PlanDecisionCase> cases)
    {
        var orderedCases = cases.Select(c => c.ProdIndex).OrderBy(i => i).ToList();
        var noMatch = new PlanNoMatchPlan(PlanNoMatchActionKind.Sync, plan.Rule);
        if (plan.Kind == LLDecisionKind.PeekK)
        {
            var lookaheadEntries = BuildDecisionLookaheadEntries(plan);
            var depth = lookaheadEntries.Max(entry => entry.Lookahead.Length);
            return new PlanDispatch(
                new PlanDispatchPlan(PlanDispatchKind.SwitchK, depth, [], [.. lookaheadEntries], [.. orderedCases], -1, -1, []),
                [.. cases],
                noMatch);
        }

        var entries = ExtractDecisionEntries(plan);
        if (plan.Kind == LLDecisionKind.Guarded)
        {
            var guardEntries = (plan.GuardEntries ?? [])
                .Select(e => new PlanDecisionGuardEntry(e.Lookahead, e.GuardPlanIndex, e.ProdIndex, e.Continuations?.Select(path => path.ToArray()).ToArray()))
                .ToArray();
            return new PlanDispatch(
                new PlanDispatchPlan(PlanDispatchKind.Guarded, 1, [.. entries], [], [.. orderedCases], plan.Extra, -1, [], guardEntries),
                [.. cases],
                noMatch);
        }

        if (plan.Kind == LLDecisionKind.Fallback)
        {
            var coverageSet = entries.Count > 0 ? Context.TokenSets.Intern(entries.Select(e => e.Lookahead)) : -1;
            return new PlanDispatch(
                new PlanDispatchPlan(PlanDispatchKind.Fallback, 1, [.. entries], [], [.. orderedCases], plan.Extra, coverageSet, coverageSet >= 0 ? [coverageSet] : []),
                [.. cases],
                noMatch);
        }

        if (entries.Count == 0)
        {
            return new PlanDispatch(
                new PlanDispatchPlan(PlanDispatchKind.Switch1, 1, [.. entries], [], [.. orderedCases], -1, -1, []),
                [.. cases],
                noMatch);
        }

        if (plan.Kind == LLDecisionKind.Switch)
        {
            if (entries.Count <= 2)
            {
                return new PlanDispatch(
                    new PlanDispatchPlan(PlanDispatchKind.IfChain1, 1, [.. entries], [], [.. orderedCases], -1, -1, []),
                    [.. cases],
                    noMatch);
            }

            var counts = new int[cases.Count];
            foreach (var entry in entries)
            {
                counts[entry.ProdIndex]++;
            }

            var zeroProds = new List<int>();
            for (var i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0)
                {
                    zeroProds.Add(i);
                }
            }

            if (zeroProds.Count == 1)
            {
                var defaultProd = zeroProds[0];
                var coverageSet = Context.TokenSets.Intern(entries.Select(e => e.Lookahead));
                return new PlanDispatch(
                    new PlanDispatchPlan(PlanDispatchKind.GuardedDispatch, 1, [.. entries], [], [.. orderedCases], defaultProd, coverageSet, [coverageSet]),
                    [.. cases],
                    noMatch);
            }
        }

        return new PlanDispatch(
            new PlanDispatchPlan(PlanDispatchKind.Switch1, 1, [.. entries], [], [.. orderedCases], -1, -1, []),
            [.. cases],
            noMatch);
    }

    public List<PlanDecisionEntry> BuildFallbackEntriesFromFirstTokens(BnfRule bnfRule, int epsIndex, PlanStartTokenResolver startTokenResolver)
    {
        var entries = new List<PlanDecisionEntry>();
        var seen = new HashSet<int>();
        for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
        {
            if (pi == epsIndex)
            {
                continue;
            }

            var prod = bnfRule.Productions[pi];
            for (var si = 0; si < prod.Symbols.Count; si++)
            {
                var sym = prod.Symbols[si];
                if (sym.Kind == SymbolKind.Epsilon)
                {
                    continue;
                }

                if (sym.Kind == SymbolKind.Terminal)
                {
                    if (seen.Add(sym.Id))
                    {
                        entries.Add(new(new(sym.Id), pi));
                    }
                    break;
                }

                if (sym.Kind == SymbolKind.NonTerminal)
                {
                    var tokens = startTokenResolver.GetRuleStartTokens(sym.Id);
                    foreach (var tok in tokens)
                    {
                        if (seen.Add(tok.Value))
                        {
                            entries.Add(new(tok, pi));
                        }
                    }
                    break;
                }
            }
        }

        return entries;
    }

    private List<PlanDecisionLookaheadEntry> BuildDecisionLookaheadEntries(LLDecisionPlan plan)
    {
        return [.. plan.LookaheadEntries.Select(e => new PlanDecisionLookaheadEntry([.. e.Lookahead], e.ProdIndex))];
    }
}



