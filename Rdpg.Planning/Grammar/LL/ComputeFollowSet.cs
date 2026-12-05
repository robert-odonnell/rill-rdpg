using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public class ComputeFollowSet : ComputeSet
{
    protected override bool Step(GrammarModel grammarModel, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, BitSet[] follow)
    {
        var changed = false;
        for (var ri = 0; ri < grammarModel.BnfRules.Count; ri++)
        {
            var r = grammarModel.BnfRules[ri];
            var followLhs = follow[ri];
            foreach (var p in r.Productions)
            {
                var seq = p.Symbols as BnfProductionSymbol[] ?? [.. p.Symbols];
                for (var si = 0; si < seq.Length; si++)
                {
                    var symA = seq[si];
                    if (symA.Kind != SymbolKind.NonTerminal)
                    {
                        continue;
                    }
                    if (!symbolMap.TryGetValue(symA.Id, out var symAIdx) || symAIdx == -1)
                    {
                        continue;
                    }
                    // FIRST(beta) where beta = seq[(si+1)..]
                    var beta = seq.AsSpan(si + 1);
                    var betaNullable = AddFirstOfSequence(
                        beta,
                        follow[symAIdx],
                        symbolMap,
                        nullable,
                        first,
                        ref changed);
                    if (betaNullable)
                    {
                        changed |= follow[symAIdx].UnionWith(followLhs);
                    }
                }
            }
        }
        return changed;
    }
}


