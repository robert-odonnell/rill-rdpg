namespace Rdpg.Planning.Plan;

public enum PlanCaseContext : byte
{
    DispatchCase,
    LoopCase,
    OptionalCase
}

public static class PlanCaseActionPipeline
{
    public static PlanOperation[] Materialize(List<PlanOperation> actions, PlanCaseContext context)
    {
        if (NeedsImplicitTerminator(actions))
        {
            actions.Add(GetImplicitTerminator(context));
        }
        return [.. actions];
    }

    public static bool NeedsImplicitTerminator(IReadOnlyList<PlanOperation> actions)
        => actions.Count == 0 || !HasExplicitTerminal(actions[^1]);

    public static PlanOperation GetImplicitTerminator(PlanCaseContext context)
        => CreateImplicitTerminator(context);

    public static bool HasExplicitTerminal(PlanOperation op) => op is PlanReturn or PlanCaseTransfer or PlanLoopContinue;

    private static PlanOperation CreateImplicitTerminator(PlanCaseContext context)
    {
        return context switch
        {
            PlanCaseContext.DispatchCase => new PlanCaseTransfer(),
            PlanCaseContext.OptionalCase => new PlanCaseTransfer(),
            PlanCaseContext.LoopCase => new PlanLoopContinue(),
            _ => throw new InvalidOperationException($"Unsupported case context {context}.")
        };
    }
}


