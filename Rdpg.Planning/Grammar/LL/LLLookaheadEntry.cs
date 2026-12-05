namespace Rdpg.Planning.Grammar.LL;

// Selects ProdIndex when Lookahead is the longest entry prefix of the upcoming
// tokens. An entry whose prefix other entries extend is the choice once none of
// those longer entries matches.
public readonly record struct LLLookaheadEntry(
    IReadOnlyList<TokenId> Lookahead,
    int ProdIndex
);
