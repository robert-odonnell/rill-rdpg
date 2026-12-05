namespace Rdpg.Planning.Grammar.Guard;

public sealed record GuardReducedData(
    List<GuardPlan> Plans,
    Dictionary<int, int> PlanMap);

public static class GuardPlanReducer
{
    public static GuardReducedData? Reduce(GrammarModel program, IEnumerable<int> requiredPlans)
    {
        if (program.GuardPlans.Count == 0)
        {
            return null;
        }

        var planList = requiredPlans
            .Where(id => id >= 0 && id < program.GuardPlans.Count)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        if (planList.Count == 0)
        {
            return null;
        }

        var planMap = new Dictionary<int, int>(planList.Count);
        var plans = new List<GuardPlan>(planList.Count);
        for (var i = 0; i < planList.Count; i++)
        {
            var originalIndex = planList[i];
            planMap[originalIndex] = i;
            plans.Add(program.GuardPlans[originalIndex]);
        }

        return new(plans, planMap);
    }
}

