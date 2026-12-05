using Rdpg.Planning.Grammar.Guard;

namespace Rdpg.Planning.Grammar;

public sealed class GuardCompactor()
{
    public void Optimize(GrammarModel grammarModel)
    {
        if (grammarModel.GuardRequiredPlans.Count == 0 || grammarModel.GuardPlans.Count == 0)
        {
            return;
        }

        var reduced = GuardPlanReducer.Reduce(grammarModel, grammarModel.GuardRequiredPlans);
        if (reduced == null || reduced.Plans.Count == 0)
        {
            return;
        }

        // RDPG-ANALYSIS-012: the model remaps all references under its finalization check.
        grammarModel.ApplyGuardCompaction(reduced);
    }
}



