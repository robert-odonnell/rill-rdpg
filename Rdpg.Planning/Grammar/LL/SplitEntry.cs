using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

// A rule that declares `@split(mode)` reads its first token in that mode, so a
// composite the mode splits begins the rule whenever its first part does
// (RDPG-ANALYSIS-018). Every decision that enters the rule is planned from
// FIRST, and so tests the token the rule will consume rather than the token
// its caller sees.
public static class SplitEntry
{
    public static bool AddComposites(GrammarModel grammarModel, int ruleId, BitSet first)
    {
        if (!grammarModel.RuleSplitScopes.TryGetValue(ruleId, out var mode))
        {
            return false;
        }

        var changed = false;
        foreach (var mapping in grammarModel.SplitMappings)
        {
            if (mapping.Mode.Value == mode.Value && mapping.Parts.Count > 0 && first.Contains(mapping.Parts[0].Value))
            {
                changed |= first.Add(mapping.CompositeToken.Value);
            }
        }

        return changed;
    }
}
