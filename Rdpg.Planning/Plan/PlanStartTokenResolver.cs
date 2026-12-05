using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class PlanStartTokenResolver(PlanBuildContext context, PlanDecisionPlanner decisionPlanner)
{
    private PlanBuildContext Context { get; } = context;
    private PlanDecisionPlanner DecisionPlanner { get; } = decisionPlanner;

    public TokenId[] GetRuleStartTokens(int ruleId)
    {
        if (Context.FirstTokensByRule.TryGetValue(ruleId, out var tokens))
        {
            var declared = tokens.ToList();
            AddSplitComposites(ruleId, declared);
            return declared.Count == tokens.Count ? [..tokens] : Context.TokenSets.NormalizeTokens(declared);
        }
        if (Context.DecisionByRule.TryGetValue(ruleId, out var plan) && Context.BnfByRule.TryGetValue(ruleId, out var bnfRule))
        {
            var entries = DecisionPlanner.ExtractDecisionEntries(plan);
            var epsIndex = FindEpsilonProdIndex(bnfRule);
            var startTokens = entries.Where(e => e.ProdIndex != epsIndex).Select(e => e.Lookahead).ToList();

            // A token only a guarded candidate claims still starts the rule: the
            // rule's own decision consults the guard once the rule is entered.
            startTokens.AddRange((plan.GuardEntries ?? [])
                .Where(e => e.ProdIndex != epsIndex && e.Lookahead.Value >= 0)
                .Select(e => e.Lookahead));
            // The rule's own decision is made inside its split, on parts. Its
            // callers stand outside it and see the composite (RDPG-ANALYSIS-018).
            AddSplitComposites(ruleId, startTokens);

            return Context.TokenSets.NormalizeTokens(startTokens);
        }
        return [];
    }

    private void AddSplitComposites(int ruleId, List<TokenId> startTokens)
    {
        if (!Context.GrammarModel.RuleSplitScopes.TryGetValue(ruleId, out var mode))
        {
            return;
        }

        foreach (var mapping in Context.GrammarModel.SplitMappings)
        {
            if (mapping.Mode.Value == mode.Value && startTokens.Any(token => token.Value == mapping.Parts[0].Value))
            {
                startTokens.Add(mapping.CompositeToken);
            }
        }
    }

    public TokenId[] GetProdStartTokens(BnfProduction production)
    {
        var tokens = new List<TokenId>();
        for (var si = 0; si < production.Symbols.Count; si++)
        {
            var sym = production.Symbols[si];
            if (sym.Kind == SymbolKind.Epsilon)
            {
                continue;
            }
            if (sym.Kind == SymbolKind.Terminal)
            {
                tokens.Add(new(sym.Id));
                break;
            }
            if (sym.Kind == SymbolKind.NonTerminal)
            {
                var first = GetRuleStartTokens(sym.Id);
                tokens.AddRange(first);
                if (first.Length > 0)
                {
                    break;
                }
            }
        }
        return Context.TokenSets.NormalizeTokens(tokens);
    }

    public TokenId[] CollectStartTokensFromBodies(BnfRule bnfRule, int epsIndex)
    {
        var tokens = new List<TokenId>();
        for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
        {
            if (pi == epsIndex)
            {
                continue;
            }

            var prod = bnfRule.Productions[pi];
            tokens.AddRange(GetProdStartTokens(prod));
        }
        return Context.TokenSets.NormalizeTokens(tokens);
    }

    public int FindEpsilonProdIndex(BnfRule bnfRule)
    {
        for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
        {
            var prod = bnfRule.Productions[pi];
            if (PlanProductionFacts.IsEpsilonProd(Context.GrammarModel, prod))
            {
                return pi;
            }
        }
        return -1;
    }
}



