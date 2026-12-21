namespace Rdpg.Planning.Grammar;

public class ReachabilityOptimizer
{
    public void Optimize(GrammarModel grammarModel)
    {
        grammarModel.ReachableRules.Clear();

        var startRules = new HashSet<int>();
        foreach (var policy in grammarModel.RulePolicies)
        {
            if (policy.IsStart)
            {
                startRules.Add(policy.Rule.Value);
            }
        }

        if (startRules.Count == 0)
        {
            for (var i = 0; i < grammarModel.Rules.Count; i++)
            {
                grammarModel.ReachableRules.Add(i);
            }
            return;
        }

        var bnfByRule = new Dictionary<int, BnfRule>();
        foreach (var bnfRule in grammarModel.BnfRules)
        {
            bnfByRule[bnfRule.Rule.Value] = bnfRule;
        }

        var opLocalBySpec = new Dictionary<int, List<int>>();
        for (var i = 0; i < grammarModel.Rules.Count; i++)
        {
            var rule = grammarModel.Rules[i];
            if (rule.Scope != RuleScope.OPLocal)
            {
                continue;
            }

            if (!opLocalBySpec.TryGetValue(rule.OPScope.Value, out var list))
            {
                list = [];
                opLocalBySpec[rule.OPScope.Value] = list;
            }
            list.Add(rule.Id.Value);
        }

        var plansByTarget = new Dictionary<int, List<PrattPlan>>();
        foreach (var plan in grammarModel.PrattPlans)
        {
            if (!plansByTarget.TryGetValue(plan.TargetRule.Value, out var list))
            {
                list = [];
                plansByTarget[plan.TargetRule.Value] = list;
            }
            list.Add(plan);
        }

        var expandedPrattTargets = new HashSet<int>();

        var queue = new Queue<int>(startRules);
        while (queue.Count > 0)
        {
            var ruleId = queue.Dequeue();
            if (!grammarModel.ReachableRules.Add(ruleId))
            {
                continue;
            }

            if (plansByTarget.TryGetValue(ruleId, out var plans) && expandedPrattTargets.Add(ruleId))
            {
                foreach (var plan in plans)
                {
                    if (plan.AtomRule.Value >= 0)
                    {
                        queue.Enqueue(plan.AtomRule.Value);
                    }

                    if (opLocalBySpec.TryGetValue(plan.Spec.Value, out var locals))
                    {
                        foreach (var localRule in locals)
                        {
                            queue.Enqueue(localRule);
                        }
                    }

                    for (var i = 0; i < plan.SuffixOps.Count; i++)
                    {
                        var suffix = plan.SuffixOps[i];
                        if (suffix.Kind == SuffixKind.Token)
                        {
                            // A token suffix's rule is a shared top-level rule that only the plan calls.
                            if (suffix.SuffixRule.Value >= 0 && suffix.SuffixRule.Value < grammarModel.Rules.Count)
                            {
                                queue.Enqueue(suffix.SuffixRule.Value);
                            }
                            continue;
                        }

                        if (suffix.TokenOrPatternId < 0 || suffix.TokenOrPatternId >= grammarModel.Patterns.Count)
                        {
                            continue;
                        }

                        var backingRule = grammarModel.Patterns[suffix.TokenOrPatternId].BackingRule.Value;
                        if (backingRule >= 0 && backingRule < grammarModel.Rules.Count)
                        {
                            queue.Enqueue(backingRule);
                        }
                    }
                }
            }

            if (!bnfByRule.TryGetValue(ruleId, out var bnfRule))
            {
                continue;
            }

            foreach (var prod in bnfRule.Productions)
            {
                foreach (var sym in prod.Symbols)
                {
                    if (sym.Kind == SymbolKind.NonTerminal)
                    {
                        queue.Enqueue(sym.Id);
                    }
                }
            }
        }

        if (grammarModel.ReachableRules.Count == 0)
        {
            for (var i = 0; i < grammarModel.Rules.Count; i++)
            {
                grammarModel.ReachableRules.Add(i);
            }
        }
    }
}



