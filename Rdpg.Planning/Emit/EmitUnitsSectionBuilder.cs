using Rdpg.Core.Emit;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitUnitsSectionBuilder(
    EmitBuildContext context,
    DispatchPlanIndex planIndex,
    IReadOnlyList<EmitPrattSpec> prattSpecs)
{
    public IReadOnlyList<EmitSection> Build()
    {
        var functions = BuildFunctions();
        var orderedUnits = new EmitUnitOrderBuilder().BuildUnitOrder(functions, prattSpecs);

        var units = new List<EmitSection>(orderedUnits.Count);
        foreach (var unit in orderedUnits)
        {
            units.Add(unit.Kind == EmitUnitKind.Function ? functions[unit.Index] : new EmitPrattUnit(unit.Index));
        }

        return units;
    }

    private IReadOnlyList<EmitParserFunction> BuildFunctions()
    {
        var functions = new List<EmitParserFunction>(context.ParserPlan.Functions.Length);
        var prattByRule = context.ParserPlan.PrattExprs.ToDictionary(expr => expr.Rule.Value, expr => expr);

        foreach (var function in context.ParserPlan.Functions)
        {
            var ops = new List<EmitInstruction>();
            AppendActions(ops, function.Ops, prattByRule);

            int? decisionPlanId = null;
            var dispatch = function.Ops.OfType<PlanDispatch>().FirstOrDefault();
            if (dispatch is not null)
            {
                decisionPlanId = planIndex.GetId(dispatch.Plan);
            }

            functions.Add(new EmitParserFunction(
                function.Kind == PlanFunctionKind.OPLocalRule ? EmitParserFunctionKind.OPLocalRule : EmitParserFunctionKind.LLRule,
                function.Rule.Value,
                context.BuildCallRefFromMetadata(function.Rule),
                decisionPlanId,
                ops));
        }

        return functions;
    }

    private void AppendActions(
        List<EmitInstruction> ops,
        IReadOnlyList<PlanOperation> actions,
        IReadOnlyDictionary<int, PlanPrattExpr> prattByRule)
    {
        foreach (var action in actions)
        {
            switch (action)
            {
                case PlanMarkNode begin:
                    ops.Add(new EmitBeginNode(begin.Rule.Value));
                    break;
                case PlanCommitNode end:
                    ops.Add(new EmitEndNode(end.Rule.Value));
                    break;
                case PlanRuleDiagnostic diagnostic:
                    ops.Add(new EmitRuleDiagnostic(diagnostic.Code, diagnostic.Message, diagnostic.Reject));
                    break;
                case PlanSeal:
                    ops.Add(new EmitSeal());
                    break;
                case PlanSealAt sealAt:
                    ops.Add(new EmitSealAt(sealAt.Level));
                    break;
                case PlanRequireLevel requireLevel:
                    ops.Add(new EmitRequireLevel(requireLevel.Level));
                    break;
                case PlanBeginSplit beginSplit:
                    ops.Add(new EmitBeginSplit(beginSplit.SplitModeId));
                    break;
                case PlanEndSplit:
                    ops.Add(new EmitEndSplit());
                    break;
                case PlanExpectTok expect:
                    ops.Add(new EmitExpectToken(expect.Token.Value));
                    break;
                case PlanCallRule call when prattByRule.TryGetValue(call.Rule.Value, out var expr):
                    ops.Add(new EmitPrattParse(expr.Rule.Value));
                    break;
                case PlanCallRule call:
                    ops.Add(new EmitCallRule(context.BuildCallRef(call.Rule, call.Kind, call.OpScope)));
                    break;
                case PlanReturn:
                    ops.Add(new EmitReturn());
                    break;
                case PlanCaseTransfer:
                    ops.Add(new EmitCaseTransfer());
                    break;
                case PlanLoopContinue:
                    ops.Add(new EmitLoopContinue());
                    break;
                case PlanDispatch dispatch:
                    ops.Add(new EmitBeginDispatch(planIndex.GetId(dispatch.Plan), BuildNoMatchPlan(dispatch.NoMatch)));
                    foreach (var decisionCase in dispatch.Cases)
                    {
                        ops.Add(new EmitBeginCaseRegion(decisionCase.ProdIndex));
                        AppendActions(ops, decisionCase.Actions, prattByRule);
                        AppendImplicitCaseTerminator(ops, decisionCase.Actions, PlanCaseContext.DispatchCase);
                        ops.Add(new EmitEndCaseRegion());
                    }

                    ops.Add(new EmitEndDispatch());
                    break;
                case PlanLoop loop:
                    ops.Add(new EmitBeginLoop(
                        loop.StopSet,
                        [.. loop.BodyEntries.Select(e => new EmitDecisionEntry(e.Lookahead.Value, e.ProdIndex))],
                        [.. loop.BodyLookaheadEntries.Select(ToEmitLookaheadEntry)],
                        [.. loop.ExitLookaheadEntries.Select(ToEmitLookaheadEntry)],
                        loop.RecoveryCall is { } recoveryCall
                            ? context.BuildCallRef(
                                recoveryCall.Rule,
                                recoveryCall.Kind,
                                recoveryCall.OpScope)
                            : null));
                    foreach (var bodyCase in loop.BodyCases)
                    {
                        ops.Add(new EmitBeginCaseRegion(bodyCase.ProdIndex));
                        AppendActions(ops, bodyCase.Actions, prattByRule);
                        AppendImplicitCaseTerminator(ops, bodyCase.Actions, PlanCaseContext.LoopCase);
                        ops.Add(new EmitEndCaseRegion());
                    }

                    ops.Add(new EmitEndLoop());
                    break;
                case PlanOptionalTokens optional:
                    ops.Add(new EmitBeginOptionalTokens(
                        optional.StartSet,
                        [.. optional.BodyEntries.Select(e => new EmitDecisionEntry(e.Lookahead.Value, e.ProdIndex))]));
                    foreach (var bodyCase in optional.BodyCases)
                    {
                        ops.Add(new EmitBeginCaseRegion(bodyCase.ProdIndex));
                        AppendActions(ops, bodyCase.Actions, prattByRule);
                        AppendImplicitCaseTerminator(ops, bodyCase.Actions, PlanCaseContext.OptionalCase);
                        ops.Add(new EmitEndCaseRegion());
                    }

                    ops.Add(new EmitEndOptionalTokens());
                    break;
                case PlanOptionalExpr optional:
                    ops.Add(new EmitOptionalExpr(
                        optional.StartSet,
                        context.BuildCallRef(optional.ExprRule, optional.ExprKind, optional.ExprOpScope)));
                    break;
                case PlanOptionalExprList optional:
                    ops.Add(new EmitOptionalExprList(
                        optional.StartSet,
                        context.BuildCallRef(optional.ElemRule, optional.ElemKind, optional.ElemOpScope),
                        optional.Separator.Value));
                    break;
            }
        }
    }

    private static void AppendImplicitCaseTerminator(
        List<EmitInstruction> ops,
        IReadOnlyList<PlanOperation> actions,
        PlanCaseContext context)
    {
        if (!PlanCaseActionPipeline.NeedsImplicitTerminator(actions))
        {
            return;
        }

        var terminator = PlanCaseActionPipeline.GetImplicitTerminator(context);
        switch (terminator)
        {
            case PlanCaseTransfer:
                ops.Add(new EmitCaseTransfer());
                break;
            case PlanLoopContinue:
                ops.Add(new EmitLoopContinue());
                break;
            default:
                throw new InvalidOperationException(
                    $"Unsupported implicit terminator '{terminator.GetType().Name}' for case context {context}.");
        }
    }

    private static EmitDecisionLookaheadEntry ToEmitLookaheadEntry(PlanDecisionLookaheadEntry entry) =>
        new([.. entry.Lookahead.Select(token => token.Value)], entry.ProdIndex);

    private static EmitNoMatchPlan BuildNoMatchPlan(PlanNoMatchPlan noMatch)
    {
        return noMatch.Kind switch
        {
            PlanNoMatchActionKind.Sync => new EmitNoMatchPlan([new EmitNoMatchSync(noMatch.Rule.Value)]),
            PlanNoMatchActionKind.Return => new EmitNoMatchPlan([new EmitNoMatchReturn()]),
            PlanNoMatchActionKind.LoopContinue => new EmitNoMatchPlan([new EmitNoMatchLoopContinue()]),
            PlanNoMatchActionKind.Fail => new EmitNoMatchPlan([new EmitNoMatchFail()]),
            _ => new EmitNoMatchPlan([])
        };
    }
}
