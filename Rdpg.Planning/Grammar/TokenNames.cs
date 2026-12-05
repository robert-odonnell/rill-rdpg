using Rdpg.Core.Text;
using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar;

public static class TokenNames
{
    public static List<string> FromBitSet(this GrammarModel program, IInterner interner, BitSet tokenSet)
    {
        var tokens = new List<string>();
        for (var tid = 0; tid < program.Tokens.Count; tid++)
        {
            if (tokenSet.Contains(tid))
            {
                tokens.Add(interner.Get(program.Tokens[tid].KindNameTextId));
            }
        }
        return tokens;
    }

    public static IEnumerable<string> FromTokenIds(this GrammarModel program, IInterner interner, IEnumerable<TokenId> tokenIds)
    {
        foreach (var tokenId in tokenIds)
        {
            if (tokenId.Value < 0 || tokenId.Value >= program.Tokens.Count)
            {
                yield return $"Tok#{tokenId.Value}";
            }
            else
            {
                yield return interner.Get(program.Tokens[tokenId.Value].KindNameTextId);
            }
        }
    }
}

