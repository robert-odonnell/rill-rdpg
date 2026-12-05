namespace Rdpg.Planning.Grammar.LL;

// One step of a lookahead token's guarded candidate chain. A non-negative
// GuardPlanIndex tests that guard and takes ProdIndex when it holds; -1 marks
// the chain's unconditional terminal, which is the LL(1) choice left once every
// guard above it has failed. A Lookahead of -1 is a `@virtual` production's
// guard, tried for any token that no other entry claims.
//
// With GuardPlanIndex -1 and Continuations set, the entry instead takes
// ProdIndex when the tokens after Lookahead begin one of the continuations: the
// test a leading `@ll(k)` rule contributes.
public readonly record struct LLGuardEntry(
    TokenId Lookahead,
    int GuardPlanIndex,
    int ProdIndex,
    IReadOnlyList<IReadOnlyList<TokenId>>? Continuations = null
);
