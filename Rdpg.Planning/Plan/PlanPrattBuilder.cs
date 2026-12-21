using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class PlanPrattBuilder
{
    public void Plan(PlanBuildContext ctx)
    {
        var emitter = new PlanPrattEmitter(ctx.GrammarModel, ctx.BnfByRule);
        emitter.EmitInto(ctx.PrattTables, ctx.PrattExprs);
    }
}

public sealed class PlanPrattEmitter(GrammarModel GrammarModel, IReadOnlyDictionary<int, BnfRule> bnfByRule)
{
    public void EmitInto(List<PlanPrattTable> prattTables, List<PlanPrattExpr> prattExprs)
    {
        var tokCount = GrammarModel.Tokens.Count + 2;
        var reachable = GrammarModel.ReachableRules;
        for (var planIndex = 0; planIndex < GrammarModel.PrattPlans.Count; planIndex++)
        {
            var plan = GrammarModel.PrattPlans[planIndex];
            if (reachable.Count > 0 && !reachable.Contains(plan.TargetRule.Value))
            {
                continue;
            }

            var tableIndex = prattTables.Count;
            prattTables.Add(MaterializeTable(planIndex, tokCount, plan));

            ExtractSuffixesAndPrefixes(plan, out var prefixOps, out var tokenSuffixes, out var virtualSuffixes);
            prattExprs.Add(new(
                plan.TargetRule,
                planIndex,
                tableIndex,
                plan.AtomRule,
                ResolveCallKind(plan.AtomRule, plan.Spec),
                GrammarModel.Rules[plan.AtomRule.Value].OPScope,
                BuildProductionPayload(plan.AtomRule, plan.Spec),
                [..prefixOps],
                [..tokenSuffixes],
                [..virtualSuffixes],
                [..BuildLocalRules(plan)],
                GrammarModel.LeveledRules.Contains(plan.TargetRule.Value),
                [.. plan.InfixOps.Where(op => op.Over > 0).Select(op => (op.Token.Value, op.Over))],
                GrammarModel.LeveledEntries.TryGetValue(plan.TargetRule.Value, out var entry) ? entry : 0,
                // A grammar with no `@attach` rule keeps the loop it had (RDPG-ANALYSIS-021(5)).
                GrammarModel.LeveledRules.Contains(plan.TargetRule.Value) && GrammarModel.RuleLevels.Count > 0));
        }
    }

    private PlanPrattTable MaterializeTable(int planIndex, int tokCount, PrattPlan plan)
    {
        var infixBp = Enumerable.Repeat((short)-1, tokCount).ToArray();
        var infixRight = new byte[tokCount];
        for (var i = 0; i < plan.InfixOps.Count; i++)
        {
            var op = plan.InfixOps[i];
            var idx = op.Token.Value + 2;
            infixBp[idx] = (short)op.Prec;
            infixRight[idx] = op.Fixity == PrattFixity.InfixR ? (byte)1 : (byte)0;
        }

        var postfixBp = Enumerable.Repeat((short)-1, tokCount).ToArray();
        for (var i = 0; i < plan.PostfixOps.Count; i++)
        {
            var op = plan.PostfixOps[i];
            var idx = op.Token.Value + 2;
            postfixBp[idx] = (short)op.Prec;
        }

        return new(planIndex, infixBp, infixRight, postfixBp);
    }

    private void ExtractSuffixesAndPrefixes(
        PrattPlan plan,
        out List<PlanPrefixOp> prefixOps,
        out List<PlanTokenSuffixRule> tokenSuffixes,
        out List<PlanVirtualSuffix> virtualSuffixes)
    {
        prefixOps = [];
        tokenSuffixes = [];
        virtualSuffixes = [];

        for (var i = 0; i < plan.PrefixOps.Count; i++)
        {
            var op = plan.PrefixOps[i];
            prefixOps.Add(new(op.Token, op.Prec));
        }

        for (var i = 0; i < plan.SuffixOps.Count; i++)
        {
            var suffix = plan.SuffixOps[i];
            if (suffix.Kind == SuffixKind.Token)
            {
                tokenSuffixes.Add(new(new(suffix.TokenOrPatternId), suffix.Prec, suffix.SuffixRule));
                continue;
            }

            var backingRule = ResolveVirtualSuffixRule(plan, suffix);
            if (backingRule.Value < 0)
            {
                continue;
            }

            var rule = GrammarModel.Rules[backingRule.Value];
            virtualSuffixes.Add(new(
                backingRule,
                suffix.Prec,
                suffix.GuardPlanIndex,
                ResolveCallKind(backingRule, plan.Spec),
                rule.OPScope));
        }
    }

    private List<PlanPrattLocalRule> BuildLocalRules(PrattPlan plan)
    {
        if (plan.Spec.Value < 0 || plan.Spec.Value >= GrammarModel.OPLocalRuleGroups.Count)
        {
            return [];
        }

        var localRuleIds = GrammarModel.OPLocalRuleGroups[plan.Spec.Value];
        var localRules = new List<PlanPrattLocalRule>(localRuleIds.Count);
        for (var i = 0; i < localRuleIds.Count; i++)
        {
            var ruleId = localRuleIds[i];
            localRules.Add(new PlanPrattLocalRule(ruleId, BuildProductionPayload(ruleId, plan.Spec)));
        }

        return localRules;
    }

    private PlanPrattProductionPayload BuildProductionPayload(RuleId ruleId, OPSpecId currentSpec)
    {
        if (!bnfByRule.TryGetValue(ruleId.Value, out var bnfRule))
        {
            return new([], []);
        }

        var productionIndices = Enumerable.Range(0, bnfRule.Productions.Count).ToList();
        var productionCases = new List<PlanDecisionCase>(productionIndices.Count);
        for (var i = 0; i < productionIndices.Count; i++)
        {
            var productionIndex = productionIndices[i];
            var production = bnfRule.Productions[productionIndex];
            var ops = BuildProductionOps(production, currentSpec);
            productionCases.Add(new PlanDecisionCase(i, PlanCaseActionPipeline.Materialize(ops, PlanCaseContext.DispatchCase)));
        }

        return new([.. productionIndices], [.. productionCases]);
    }

    private List<PlanOperation> BuildProductionOps(BnfProduction production, OPSpecId currentSpec)
    {
        var ops = new List<PlanOperation>();
        for (var i = 0; i < production.Symbols.Count; i++)
        {
            var symbol = production.Symbols[i];
            switch (symbol.Kind)
            {
                case SymbolKind.Terminal:
                    ops.Add(new PlanExpectTok(new(symbol.Id)));
                    break;
                case SymbolKind.NonTerminal:
                    {
                        var ruleId = new RuleId(symbol.Id);
                        var rule = GrammarModel.Rules[ruleId.Value];
                        var kind = ResolveCallKind(ruleId, currentSpec);
                        ops.Add(new PlanCallRule(ruleId, kind, rule.OPScope));
                        break;
                    }
                case SymbolKind.Epsilon:
                    break;
            }
        }

        return ops;
    }

    private RuleId ResolveVirtualSuffixRule(PrattPlan plan, PrattSuffix suffix)
    {
        if (suffix.TokenOrPatternId < 0 || suffix.TokenOrPatternId >= GrammarModel.Patterns.Count)
        {
            return new(-1);
        }

        var pattern = GrammarModel.Patterns[suffix.TokenOrPatternId];
        var backingRule = pattern.BackingRule;
        if (backingRule.Value >= 0 && backingRule.Value < GrammarModel.Rules.Count)
        {
            return backingRule;
        }

        return new(-1);
    }

    private PlanCallKind ResolveCallKind(RuleId ruleId, OPSpecId currentSpec)
    {
        var rule = GrammarModel.Rules[ruleId.Value];
        return rule.Scope == RuleScope.OPLocal && rule.OPScope == currentSpec
            ? PlanCallKind.OPLocalRule
            : PlanCallKind.GlobalRule;
    }
}



