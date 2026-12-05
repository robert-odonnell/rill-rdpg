using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public abstract class ComputeSet : ILLComputeSet
{
    public void Compute(GrammarModel grammarModel, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, BitSet[] follow)
    {
        var maxIterations = Math.Max(1, grammarModel.BnfRules.Count * (grammarModel.Tokens.Count + 1) * 4);
        var iterations = 0;
        while (Step(grammarModel, symbolMap, nullable, first, follow))
        {
            iterations++;
            if (iterations > maxIterations)
            {
                throw new InvalidOperationException($"{GetType().Name} exceeded the fixed-point iteration budget ({maxIterations}).");
            }
        }
    }

    protected abstract bool Step(GrammarModel grammarModel, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, BitSet[] follow);
    
    // Adds FIRST(sequence) into 'dest'. Returns true iff the whole sequence can be epsilon.
    protected bool AddFirstOfSequence(ReadOnlySpan<BnfProductionSymbol> sequence, BitSet destination, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, ref bool changed)
    {
        var prefixNullable = true;
        for (var i = 0; i < sequence.Length && prefixNullable; i++)
        {
            var s = sequence[i];
            switch (s.Kind)
            {
                case SymbolKind.Epsilon:
                    break;
                case SymbolKind.Terminal:
                    changed |= destination.Add(s.Id);
                    prefixNullable = false;
                    break;
                case SymbolKind.NonTerminal:
                {
                    if (!symbolMap.TryGetValue(s.Id, out var ntIdx) || ntIdx == -1)
                    {
                        prefixNullable = false;
                        break;
                    }
                    changed |= destination.UnionWith(first[ntIdx]);
                    prefixNullable = nullable.Contains(ntIdx);
                    break;
                }
            }
        }
        return prefixNullable;
    }
}

