namespace Rdpg.Planning.Grammar.LL;

public readonly record struct LLDecisionEntry(
    TokenId Lookahead,
    int ProdIndex
);