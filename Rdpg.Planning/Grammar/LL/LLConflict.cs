using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.LL;

public readonly record struct LLConflict(
    RuleId Rule,
    TokenId Lookahead,
    IReadOnlyList<int> CandidateProdIndices,
    SourceSpan Span
);
