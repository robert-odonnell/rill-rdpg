using Rdpg.Planning.Grammar.LL;
using Rdpg.Planning.Helpers;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public sealed record SplitMappingResult(
    SplitModeId Mode,
    TokenId CompositeToken,
    TokenId[] Parts,
    int[] PartWidths);

public sealed class AnalysisResult
{
    public BitSet Nullable { get; init; } = BitSet.Empty;
    public BitSet[] First { get; init; } = [];
    public BitSet[] Follow { get; init; } = [];
    public Dictionary<int, BitSet>[] Follow2 { get; init; } = [];
    public RuleTokenSets[] RuleTokenSets { get; init; } = [];
    public int[] ReachableRuleIds { get; init; } = [];
    public int[] RequiredGuardPlanIds { get; init; } = [];
    public int[] RequiredGuardPatternIds { get; init; } = [];
    public int[] RequiredGuardRuleIds { get; init; } = [];
    public LLConflict[] Conflicts { get; init; } = [];
    public SplitMappingResult[] SplitMappings { get; init; } = [];

    public static AnalysisResult Capture(GrammarModel program)
    {
        return new AnalysisResult
        {
            Nullable = program.Nullable.Clone(),
            First = [.. program.First.Select(s => s.Clone())],
            Follow = [.. program.Follow.Select(s => s.Clone())],
            Follow2 = [.. program.Follow2.Select(map => map.ToDictionary(entry => entry.Key, entry => entry.Value.Clone()))],
            RuleTokenSets = [.. program.RuleTokenSets],
            ReachableRuleIds = [.. program.ReachableRules.OrderBy(id => id)],
            RequiredGuardPlanIds = [.. program.GuardRequiredPlans.OrderBy(id => id)],
            RequiredGuardPatternIds = [.. program.GuardRequiredPatterns.OrderBy(id => id)],
            RequiredGuardRuleIds = [.. program.GuardRequiredRules.OrderBy(id => id)],
            Conflicts = [.. program.LLConflicts],
            SplitMappings = [.. program.SplitMappings.Select(mapping =>
                new SplitMappingResult(
                    mapping.Mode,
                    mapping.CompositeToken,
                    [.. mapping.Parts],
                    [.. mapping.PartWidths]))]
        };
    }

    /// <summary>
    /// Hydrates captured analysis facts into the mutable <see cref="GrammarModel"/> before plan shaping.
    /// This mutates LL sets, rule token sets, reachable rules, and required guard plan/pattern/rule sets.
    /// </summary>
    public void HydrateAnalyzedFactsInto(GrammarModel program)
    {
        // RDPG-ANALYSIS-012: only the model replaces its analyzed facts.
        program.ReplaceAnalyzedFacts(this);
    }

}
