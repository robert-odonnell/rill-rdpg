using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public interface ILLComputeSet
{
    void Compute(GrammarModel grammarModel, IReadOnlyDictionary<int, int> symbolMap, BitSet nullable, BitSet[] first, BitSet[] follow);
}

