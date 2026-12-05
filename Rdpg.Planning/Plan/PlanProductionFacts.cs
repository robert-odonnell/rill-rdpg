using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public static class PlanProductionFacts
{
    public static bool IsEpsilonProd(GrammarModel GrammarModel, BnfProduction production)
    {
        if (production.Symbols.Count != 1)
        {
            return false;
        }
        var symbol = production.Symbols[0];
        return symbol.Kind == SymbolKind.Epsilon;
    }

    public static bool EndsWithSelfCall(GrammarModel GrammarModel, BnfProduction production, int ruleId)
    {
        if (production.Symbols.Count == 0)
        {
            return false;
        }
        var symbol = production.Symbols[production.Symbols.Count - 1];
        return symbol.Kind == SymbolKind.NonTerminal && symbol.Id == ruleId;
    }

    public static bool TryGetSingleNonTerminal(GrammarModel GrammarModel, BnfProduction production, out int ruleId)
    {
        ruleId = -1;
        if (production.Symbols.Count != 1)
        {
            return false;
        }
        var sym = production.Symbols[0];
        if (sym.Kind != SymbolKind.NonTerminal)
        {
            return false;
        }
        ruleId = sym.Id;
        return true;
    }

    public static List<TokenId> PruneStopTokens(IEnumerable<TokenId> stopTokens, IEnumerable<TokenId> startTokens)
    {
        var stop = new HashSet<int>(stopTokens.Select(t => t.Value));
        foreach (var tok in startTokens)
        {
            stop.Remove(tok.Value);
        }
        return [.. stop
            .Select(v => new TokenId(v))
            .GroupBy(t => t.Value)
            .Select(g => new TokenId(g.Key))
            .OrderBy(t => t.Value)];
    }
}


