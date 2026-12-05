namespace Rdpg.Planning.Grammar;

public sealed class GuardDispatchPlanner
{
    public void Compute(GrammarModel grammarModel)
    {
        grammarModel.GuardPatternDispatchTable.Clear();

        for (var i = 0; i < grammarModel.Patterns.Count; i++)
        {
            if (grammarModel.GuardRequiredPatterns.Count > 0 && !grammarModel.GuardRequiredPatterns.Contains(i))
            {
                continue;
            }

            var pattern = grammarModel.Patterns[i];
            var backingRule = pattern.BackingRule.Value;
            if (backingRule < 0 || backingRule >= grammarModel.Rules.Count)
            {
                continue;
            }

            if (grammarModel.GuardRequiredRules.Count > 0 && !grammarModel.GuardRequiredRules.Contains(backingRule))
            {
                continue;
            }

            grammarModel.GuardPatternDispatchTable.Add(new(new(i), new(backingRule)));
        }
    }
}



