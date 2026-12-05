namespace Rdpg.Planning.Grammar;

public sealed class GuardOptimizer
{
    public void Optimize(GrammarModel grammarModel)
    {
        grammarModel.GuardRequiredPlans.Clear();
        grammarModel.GuardRequiredPatterns.Clear();
        grammarModel.GuardRequiredRules.Clear();

        if (grammarModel.GuardPlans.Count == 0)
        {
            return;
        }

        var usedPlans = new HashSet<int>();

        // A rule-level guard is live whenever its rule is reachable; it is
        // consulted from the LL decision of every rule that can select it.
        foreach (var (ruleId, guardPlanIndex) in grammarModel.RuleGuardPlans)
        {
            if (grammarModel.ReachableRules.Count > 0 && !grammarModel.ReachableRules.Contains(ruleId))
            {
                continue;
            }

            if (guardPlanIndex >= 0 && guardPlanIndex < grammarModel.GuardPlans.Count)
            {
                usedPlans.Add(guardPlanIndex);
            }
        }

        foreach (var plan in grammarModel.PrattPlans)
        {
            if (grammarModel.ReachableRules.Count > 0 && !grammarModel.ReachableRules.Contains(plan.TargetRule.Value))
            {
                continue;
            }

            foreach (var suffix in plan.SuffixOps)
            {
                if (suffix.GuardPlanIndex >= 0 && suffix.GuardPlanIndex < grammarModel.GuardPlans.Count)
                {
                    usedPlans.Add(suffix.GuardPlanIndex);
                }
            }
        }

        if (usedPlans.Count == 0)
        {
            return;
        }

        grammarModel.GuardRequiredPlans.UnionWith(usedPlans);

        foreach (var planIndex in usedPlans)
        {
            var guardPlan = grammarModel.GuardPlans[planIndex];
            VisitExpr(guardPlan.Root, grammarModel.GuardRequiredPatterns.Add);
        }

        var bnfByRule = grammarModel.BnfRules.ToDictionary(rule => rule.Rule.Value);
        var queue = new Queue<int>();

        foreach (var patternId in grammarModel.GuardRequiredPatterns)
        {
            if (patternId < 0 || patternId >= grammarModel.Patterns.Count)
            {
                continue;
            }

            var backingRule = grammarModel.Patterns[patternId].BackingRule.Value;
            if (backingRule >= 0 && backingRule < grammarModel.Rules.Count)
            {
                queue.Enqueue(backingRule);
            }
        }

        var prattByTarget = grammarModel.PrattPlans.ToDictionary(plan => plan.TargetRule.Value);

        while (queue.Count > 0)
        {
            var ruleId = queue.Dequeue();
            if (!grammarModel.GuardRequiredRules.Add(ruleId))
            {
                continue;
            }

            // A rule a trial parse reaches may carry a guard of its own, which the
            // trial copy of a decision consults (RDPG-ANALYSIS-016(1)). That guard
            // is live although no production the start rule reaches names its
            // rule, and so is everything it requires in turn.
            if (grammarModel.RuleGuardPlans.TryGetValue(ruleId, out var ownGuard)
                && ownGuard >= 0 && ownGuard < grammarModel.GuardPlans.Count
                && grammarModel.GuardRequiredPlans.Add(ownGuard))
            {
                var patterns = new HashSet<int>();
                VisitExpr(grammarModel.GuardPlans[ownGuard].Root, patterns.Add);
                foreach (var patternId in patterns)
                {
                    if (!grammarModel.GuardRequiredPatterns.Add(patternId)
                        || patternId < 0 || patternId >= grammarModel.Patterns.Count)
                    {
                        continue;
                    }

                    var backing = grammarModel.Patterns[patternId].BackingRule.Value;
                    if (backing >= 0 && backing < grammarModel.Rules.Count)
                    {
                        queue.Enqueue(backing);
                    }
                }
            }

            // A Pratt rule carries no productions; a guard walking into one needs
            // its atom and every suffix rule its operator table can reach.
            if (prattByTarget.TryGetValue(ruleId, out var prattPlan))
            {
                queue.Enqueue(prattPlan.AtomRule.Value);
                foreach (var suffix in prattPlan.SuffixOps)
                {
                    // A token suffix names its rule directly; a virtual one
                    // reaches it through the pattern its guard selects.
                    if (suffix.Kind == SuffixKind.Virtual)
                    {
                        if (suffix.TokenOrPatternId >= 0 && suffix.TokenOrPatternId < grammarModel.Patterns.Count)
                        {
                            queue.Enqueue(grammarModel.Patterns[suffix.TokenOrPatternId].BackingRule.Value);
                        }

                        continue;
                    }

                    queue.Enqueue(suffix.SuffixRule.Value);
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
    }

    private static void VisitExpr(GuardExpr expr, Func<int, bool> addPattern)
    {
        switch (expr)
        {
            case GuardOrExpr orExpr:
                foreach (var child in orExpr.Children)
                {
                    VisitExpr(child, addPattern);
                }
                break;

            case GuardAndExpr andExpr:
                foreach (var child in andExpr.Children)
                {
                    VisitExpr(child, addPattern);
                }
                break;

            case GuardNotExpr notExpr:
                VisitExpr(notExpr.Child, addPattern);
                break;

            case GuardSplitExpr splitExpr:
                VisitExpr(splitExpr.Child, addPattern);
                break;

            case GuardAtomExpr atomExpr:
                foreach (var arg in atomExpr.Atom.Args)
                {
                    if (arg.Kind == GuardArgKind.Pattern)
                    {
                        addPattern(arg.Id);
                    }
                }
                break;
        }
    }
}


