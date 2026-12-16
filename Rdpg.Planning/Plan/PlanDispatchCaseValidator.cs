namespace Rdpg.Planning.Plan;

public static class PlanDispatchCaseValidator
{
    public static void Validate(ParserPlan program)
    {
        foreach (var function in program.Functions)
        {
            ValidateOps(function.Rule.Value, function.Ops);
        }

        foreach (var expr in program.PrattExprs)
        {
            ValidateCases(expr.Rule.Value, expr.AtomProductions.ProductionCases, PlanCaseContext.DispatchCase);
            foreach (var local in expr.LocalRules)
            {
                ValidateCases(local.Rule.Value, local.Productions.ProductionCases, PlanCaseContext.DispatchCase);
            }
        }
    }

    private static void ValidateOps(int ruleId, IReadOnlyList<PlanOperation> ops)
    {
        foreach (var op in ops)
        {
            switch (op)
            {
                case PlanDispatch dispatch:
                    ValidateCases(ruleId, dispatch.Cases, PlanCaseContext.DispatchCase);
                    break;
                case PlanLoop loop:
                    ValidateCases(ruleId, loop.BodyCases, PlanCaseContext.LoopCase);
                    break;
                case PlanOptionalTokens optional:
                    ValidateCases(ruleId, optional.BodyCases, PlanCaseContext.OptionalCase);
                    break;
            }
        }
    }

    private static void ValidateCases(int ruleId, IReadOnlyList<PlanDecisionCase> cases, PlanCaseContext context)
    {
        foreach (var decisionCase in cases)
        {
            if (decisionCase.Actions.Length == 0)
            {
                throw new InvalidOperationException($"Rule {ruleId} dispatch case {decisionCase.ProdIndex} has no executable actions.");
            }

            if (!IsValidTerminal(decisionCase.Actions[^1], context))
            {
                throw new InvalidOperationException($"Rule {ruleId} dispatch case {decisionCase.ProdIndex} must end with {ExpectedTerminalText(context)}.");
            }

            // A case's actions can hold an inlined loop, optional or dispatch of their own.
            ValidateOps(ruleId, decisionCase.Actions);
        }
    }

    private static bool IsValidTerminal(PlanOperation op, PlanCaseContext context)
    {
        return context switch
        {
            PlanCaseContext.DispatchCase => op is PlanReturn or PlanCaseTransfer,
            PlanCaseContext.OptionalCase => op is PlanReturn or PlanCaseTransfer,
            PlanCaseContext.LoopCase => op is PlanReturn or PlanLoopContinue,
            _ => false
        };
    }

    private static string ExpectedTerminalText(PlanCaseContext context)
    {
        return context switch
        {
            PlanCaseContext.DispatchCase => "Return or CaseTransfer",
            PlanCaseContext.OptionalCase => "Return or CaseTransfer",
            PlanCaseContext.LoopCase => "Return or LoopContinue",
            _ => "a terminal operation"
        };
    }
}


