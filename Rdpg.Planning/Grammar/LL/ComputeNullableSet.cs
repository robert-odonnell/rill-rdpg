using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public class ComputeNullableSet : ComputeSet
{
    protected override bool Step(GrammarModel grammarModel, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, BitSet[] follow)
    {
        var changed = false;
        for (var ri = 0; ri < grammarModel.BnfRules.Count; ri++)
        {
            if (nullable.Contains(ri))
            {
                continue;
            }
            var r = grammarModel.BnfRules[ri];
            foreach (var p in r.Productions)
            {
                var isNullable = true;
                foreach (var s in p.Symbols)
                {
                    if (s.Kind == SymbolKind.Epsilon)
                    {
                        continue;
                    }
                    if (s.Kind == SymbolKind.Terminal)
                    {
                        isNullable = false;
                        break;
                    }
                    if (!symbolMap.TryGetValue(s.Id, out var ntIdx) || ntIdx == -1 || !nullable.Contains(ntIdx))
                    {
                        isNullable = false;
                        break;
                    }
                }
                if (isNullable)
                {
                    nullable.Add(ri);
                    changed = true;
                    break;
                }
            }
        }
        return changed;
    }
}


