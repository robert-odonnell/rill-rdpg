namespace Rdpg.Planning.Grammar.LL;

public sealed record LLDecisionPlan(
    RuleId Rule,
    LLDecisionKind Kind,
    IReadOnlyList<LLDecisionEntry> Entries,
    IReadOnlyList<LLLookaheadEntry> LookaheadEntries,
    int Extra,
    IReadOnlyList<LLGuardEntry>? GuardEntries = null
);
