using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public class ComputeFirstSet : ComputeSet
{
    protected override bool Step(GrammarModel grammarModel, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, BitSet[] follow)
    {
        var changed = false;
        for (var ri = 0; ri < grammarModel.BnfRules.Count; ri++)
        {
            var r = grammarModel.BnfRules[ri];
            var setA = first[ri];
            foreach (var p in r.Productions)
            {
                var symbols = p.Symbols as BnfProductionSymbol[] ?? [.. p.Symbols];
                AddFirstOfSequence(symbols, setA, symbolMap, nullable, first, ref changed);
            }
            changed |= SplitEntry.AddComposites(grammarModel, r.Rule.Value, setA);
        }
        return changed;
    }
}


