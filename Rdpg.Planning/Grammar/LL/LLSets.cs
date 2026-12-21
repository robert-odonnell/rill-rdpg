using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public sealed class LLSets
{
    public required BitSet Nullable;
    public required BitSet[] First;
    public required BitSet[] Follow;
    public required Dictionary<int, BitSet>[] Follow2;
}

public class LLSetComputer
{
    private readonly ILLComputeSet[] computers = 
    [
        new ComputeNullableSet(),
        new ComputeFirstSet(),
        new ComputeFollowSet()
    ];

    public void Compute(GrammarModel grammarModel)
    {
        var ruleIndex = new Dictionary<int, int>(grammarModel.BnfRules.Count);
        for (var i = 0; i < grammarModel.BnfRules.Count; i++)
        {
            ruleIndex[grammarModel.BnfRules[i].Rule.Value] = i;
        }
        var symbolMap = ruleIndex.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
        var nullable = new BitSet(grammarModel.BnfRules.Count);
        var first = new BitSet[grammarModel.BnfRules.Count];
        var follow = new BitSet[grammarModel.BnfRules.Count];
        for (var i = 0; i < grammarModel.BnfRules.Count; i++)
        {
            first[i] = new(grammarModel.Tokens.Count);
            follow[i] = new(grammarModel.Tokens.Count);
        }
        foreach (var analyzer in computers)
        {
            analyzer.Compute(grammarModel, symbolMap, nullable, first, follow);
        }
        var maxRuleId = Math.Max(grammarModel.BnfRules.Select(r => r.Rule.Value + 1).DefaultIfEmpty(0).Max(), grammarModel.Rules.Count);
        var nullableMap = new BitSet(maxRuleId);
        var firstMap = new BitSet[maxRuleId];
        var followMap = new BitSet[maxRuleId];
        for (var i = 0; i < maxRuleId; i++)
        {
            firstMap[i] = new(grammarModel.Tokens.Count);
            followMap[i] = new(grammarModel.Tokens.Count);
        }
        for (var i = 0; i < grammarModel.BnfRules.Count; i++)
        {
            var ruleId = grammarModel.BnfRules[i].Rule.Value;
            if (nullable.Contains(i))
            {
                nullableMap.Add(ruleId);
            }
            firstMap[ruleId].UnionWith(first[i]);
            followMap[ruleId].UnionWith(follow[i]);
        }

        // Inject @first override tokens for rules that have no BNF entries
        // (e.g., Pratt/OP rules). This populates firstMap so LL rules that reference
        // them get correct FIRST sets.
        foreach (var policy in grammarModel.RulePolicies)
        {
            if (policy.FirstTokens.Count == 0)
                continue;
            var ruleId = policy.Rule.Value;
            if (ruleId < 0 || ruleId >= maxRuleId)
                continue;
            foreach (var ft in policy.FirstTokens)
                firstMap[ruleId].Add(ft.Token.Value);
            SplitEntry.AddComposites(grammarModel, ruleId, firstMap[ruleId]);
        }

        AddOperatorEntryStarts(grammarModel, nullableMap, firstMap, maxRuleId);

        // Propagate: for BNF rules whose productions reference non-BNF rules
        // (e.g., ExprStmt -> Expr where Expr is a Pratt rule), union the injected
        // FIRST tokens from the non-BNF rule into the BNF rule's FIRST set.
        var propagated = true;
        while (propagated)
        {
            propagated = false;

            for (var i = 0; i < grammarModel.BnfRules.Count; i++)
            {
                var rule = grammarModel.BnfRules[i];
                var ruleId = rule.Rule.Value;
                foreach (var prod in rule.Productions)
                {
                    var prefixNullable = true;
                    for (var si = 0; si < prod.Symbols.Count && prefixNullable; si++)
                    {
                        var sym = prod.Symbols[si];
                        if (sym.Kind == SymbolKind.Terminal)
                        {
                            prefixNullable = false;
                        }
                        else if (sym.Kind == SymbolKind.NonTerminal)
                        {
                            if (sym.Id >= 0 && sym.Id < maxRuleId)
                                propagated |= firstMap[ruleId].UnionWith(firstMap[sym.Id]);
                            prefixNullable = ruleId < maxRuleId && nullableMap.Contains(sym.Id);
                        }
                        else
                        {
                            break;
                        }
                    }
                }
            }
        }

        PropagateFollowThroughOperatorTables(grammarModel, nullableMap, firstMap, followMap, maxRuleId);

        var follow2Map = ComputeFollow2(grammarModel, followMap, firstMap, symbolMap);

        grammarModel.SetLLSets(nullableMap, firstMap, followMap, follow2Map);
    }

    // RDPG-GRAMMAR-016(5): an operator entry has no productions of its own. It
    // begins with its operand's starting tokens and with each prefix operator it
    // selects. A rule's starting tokens are the tokens its @first lists, where it
    // declares one; otherwise what its productions begin with, read the same way.
    private static void AddOperatorEntryStarts(GrammarModel grammarModel, BitSet nullableMap, BitSet[] firstMap, int maxRuleId)
    {
        if (grammarModel.PrattPlans.Count == 0)
        {
            return;
        }

        bool InRange(int ruleId) => ruleId >= 0 && ruleId < maxRuleId;
        var starts = new BitSet[maxRuleId];
        var declared = new BitSet(maxRuleId);
        for (var i = 0; i < maxRuleId; i++)
        {
            starts[i] = new(grammarModel.Tokens.Count);
        }

        foreach (var policy in grammarModel.RulePolicies)
        {
            if (policy.FirstTokens.Count > 0 && InRange(policy.Rule.Value))
            {
                declared.Add(policy.Rule.Value);
                foreach (var token in policy.FirstTokens)
                    starts[policy.Rule.Value].Add(token.Token.Value);
                SplitEntry.AddComposites(grammarModel, policy.Rule.Value, starts[policy.Rule.Value]);
            }
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var rule in grammarModel.BnfRules)
            {
                var ruleId = rule.Rule.Value;
                if (!InRange(ruleId) || declared.Contains(ruleId))
                    continue;
                foreach (var production in rule.Productions)
                {
                    foreach (var symbol in production.Symbols)
                    {
                        if (symbol.Kind == SymbolKind.Epsilon)
                            continue;
                        if (symbol.Kind == SymbolKind.Terminal)
                        {
                            changed |= starts[ruleId].Add(symbol.Id);
                            break;
                        }

                        if (!InRange(symbol.Id))
                            break;
                        changed |= starts[ruleId].UnionWith(starts[symbol.Id]);
                        if (!nullableMap.Contains(symbol.Id))
                            break;
                    }
                }

                changed |= SplitEntry.AddComposites(grammarModel, ruleId, starts[ruleId]);
            }

            foreach (var plan in grammarModel.PrattPlans)
            {
                var target = plan.TargetRule.Value;
                if (!InRange(target) || declared.Contains(target))
                    continue;
                if (InRange(plan.AtomRule.Value))
                    changed |= starts[target].UnionWith(starts[plan.AtomRule.Value]);
                foreach (var op in plan.PrefixOps)
                    changed |= starts[target].Add(op.Token.Value);
            }
        }

        foreach (var plan in grammarModel.PrattPlans)
        {
            if (InRange(plan.TargetRule.Value))
            {
                firstMap[plan.TargetRule.Value].UnionWith(starts[plan.TargetRule.Value]);
            }
        }
    }

    // FOLLOW over BNF productions alone never reaches a rule that only an
    // operator table calls, nor the operator rule itself, which has no BNF
    // productions. Whatever follows the operator rule, or any operator that can
    // continue its expression, follows its atom and each of its suffix rules;
    // and FOLLOW flows through productions that name the operator rule.
    private static void PropagateFollowThroughOperatorTables(
        GrammarModel grammarModel,
        BitSet nullableMap,
        BitSet[] firstMap,
        BitSet[] followMap,
        int maxRuleId)
    {
        if (grammarModel.PrattPlans.Count == 0)
        {
            return;
        }

        bool InRange(int ruleId) => ruleId >= 0 && ruleId < maxRuleId;

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var rule in grammarModel.BnfRules)
            {
                var lhs = rule.Rule.Value;
                foreach (var production in rule.Productions)
                {
                    for (var si = 0; si < production.Symbols.Count; si++)
                    {
                        var symbol = production.Symbols[si];
                        if (symbol.Kind != SymbolKind.NonTerminal || !InRange(symbol.Id))
                        {
                            continue;
                        }

                        var restNullable = true;
                        for (var ri = si + 1; ri < production.Symbols.Count && restNullable; ri++)
                        {
                            var next = production.Symbols[ri];
                            if (next.Kind == SymbolKind.Terminal)
                            {
                                changed |= followMap[symbol.Id].Add(next.Id);
                                restNullable = false;
                            }
                            else if (next.Kind == SymbolKind.NonTerminal && InRange(next.Id))
                            {
                                changed |= followMap[symbol.Id].UnionWith(firstMap[next.Id]);
                                restNullable = nullableMap.Contains(next.Id);
                            }
                        }

                        if (restNullable && InRange(lhs))
                        {
                            changed |= followMap[symbol.Id].UnionWith(followMap[lhs]);
                        }
                    }
                }
            }

            foreach (var plan in grammarModel.PrattPlans)
            {
                if (!InRange(plan.TargetRule.Value))
                {
                    continue;
                }

                var continuation = new BitSet(grammarModel.Tokens.Count);
                continuation.UnionWith(followMap[plan.TargetRule.Value]);
                foreach (var op in plan.InfixOps)
                {
                    continuation.Add(op.Token.Value);
                }

                foreach (var op in plan.PostfixOps)
                {
                    continuation.Add(op.Token.Value);
                }

                var called = new List<int> { plan.AtomRule.Value };
                foreach (var suffix in plan.SuffixOps)
                {
                    if (suffix.Kind == SuffixKind.Token)
                    {
                        continuation.Add(suffix.TokenOrPatternId);
                        called.Add(suffix.SuffixRule.Value);
                    }
                    else if (suffix.TokenOrPatternId >= 0 && suffix.TokenOrPatternId < grammarModel.Patterns.Count)
                    {
                        var backing = grammarModel.Patterns[suffix.TokenOrPatternId].BackingRule.Value;
                        called.Add(backing);
                        if (InRange(backing))
                        {
                            continuation.UnionWith(firstMap[backing]);
                        }
                    }
                }

                foreach (var ruleId in called)
                {
                    if (InRange(ruleId))
                    {
                        changed |= followMap[ruleId].UnionWith(continuation);
                    }
                }
            }
        }
    }

    private static Dictionary<int, BitSet>[] ComputeFollow2(
        GrammarModel grammarModel,
        BitSet[] followMap,
        BitSet[] firstMap,
        IReadOnlyDictionary<int, int> symbolMap)
    {
        var maxRuleId = followMap.Length;
        var follow2 = new Dictionary<int, BitSet>[maxRuleId];
        for (var i = 0; i < maxRuleId; i++)
        {
            follow2[i] = new();
        }

        for (var ri = 0; ri < grammarModel.BnfRules.Count; ri++)
        {
            var rule = grammarModel.BnfRules[ri];
            var ruleFollow2 = follow2[rule.Rule.Value];

            foreach (var production in rule.Productions)
            {
                if (production.Symbols.Count == 0)
                {
                    continue;
                }

                var firstSymbol = production.Symbols[0];
                if (firstSymbol.Kind != SymbolKind.Terminal)
                {
                    continue;
                }

                if (!ruleFollow2.TryGetValue(firstSymbol.Id, out var secondSet))
                {
                    secondSet = new(grammarModel.Tokens.Count);
                    ruleFollow2[firstSymbol.Id] = secondSet;
                }

                if (production.Symbols.Count > 1)
                {
                    var secondSymbol = production.Symbols[1];
                    switch (secondSymbol.Kind)
                    {
                        case SymbolKind.Terminal:
                            secondSet.Add(secondSymbol.Id);
                            break;
                        case SymbolKind.NonTerminal:
                            if (symbolMap.TryGetValue(secondSymbol.Id, out var ntIdx) && ntIdx != -1)
                            {
                                secondSet.UnionWith(firstMap[secondSymbol.Id]);
                            }
                            break;
                    }
                }

                secondSet.UnionWith(followMap[rule.Rule.Value]);
            }
        }

        return follow2;
    }

}


