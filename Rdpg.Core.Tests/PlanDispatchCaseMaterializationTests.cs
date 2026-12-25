using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class PlanDispatchCaseMaterializationTests
{
#pragma verifies RDPG-ANALYSIS-011
    [SnapshotGuardFact]
    public void NeedsImplicitTerminator_Returns_Expected_Values()
    {
        Assert.True(PlanCaseActionPipeline.NeedsImplicitTerminator([]));
        Assert.True(PlanCaseActionPipeline.NeedsImplicitTerminator([new PlanExpectTok(new TokenId(0))]));
        Assert.False(PlanCaseActionPipeline.NeedsImplicitTerminator([new PlanCaseTransfer()]));
        Assert.False(PlanCaseActionPipeline.NeedsImplicitTerminator([new PlanLoopContinue()]));
        Assert.False(PlanCaseActionPipeline.NeedsImplicitTerminator([new PlanReturn()]));
    }

#pragma verifies RDPG-ANALYSIS-011
    [SnapshotGuardFact]
    public void GetImplicitTerminator_Uses_Context_Specific_Terminal()
    {
        Assert.IsType<PlanCaseTransfer>(PlanCaseActionPipeline.GetImplicitTerminator(PlanCaseContext.DispatchCase));
        Assert.IsType<PlanCaseTransfer>(PlanCaseActionPipeline.GetImplicitTerminator(PlanCaseContext.OptionalCase));
        Assert.IsType<PlanLoopContinue>(PlanCaseActionPipeline.GetImplicitTerminator(PlanCaseContext.LoopCase));
    }

#pragma verifies RDPG-ANALYSIS-011
    [SnapshotGuardFact]
    public void Materialize_DispatchCase_Appends_CaseTransfer_For_Nested_Call_Case()
    {
        var actions = new List<PlanOperation>
        {
            new PlanExpectTok(new TokenId(1)),
            new PlanCallRule(new RuleId(2))
        };

        var materialized = PlanCaseActionPipeline.Materialize(actions, PlanCaseContext.DispatchCase);

        Assert.NotEmpty(materialized);
        Assert.IsType<PlanCaseTransfer>(materialized[^1]);
    }

#pragma verifies RDPG-ANALYSIS-011
    [SnapshotGuardFact]
    public void Materialize_LoopCase_Treats_NonTerminal_As_NonTerminal_And_Appends_LoopContinue()
    {
        var actions = new List<PlanOperation>
        {
            new PlanExpectTok(new TokenId(7))
        };

        var materialized = PlanCaseActionPipeline.Materialize(actions, PlanCaseContext.LoopCase);

        Assert.Equal(2, materialized.Length);
        Assert.IsType<PlanExpectTok>(materialized[0]);
        Assert.IsType<PlanLoopContinue>(materialized[1]);
    }

#pragma verifies RDPG-ANALYSIS-011, RDPG-CONFORM-005(2)
    [SnapshotGuardFact]
    public void Validator_Rejects_Dispatch_Case_Ending_In_NonTerminal_Only()
    {
        var invalidCase = new PlanDecisionCase(0, [new PlanExpectTok(new TokenId(0))]);
        var function = new PlanFunction(
            new RuleId(0),
            [
                new PlanDispatch(
                    new PlanDispatchPlan(PlanDispatchKind.Switch1, 1, [new PlanDecisionEntry(new TokenId(0), 0)], [], [0], -1, -1, []),
                    [invalidCase],
                    new PlanNoMatchPlan(PlanNoMatchActionKind.Sync, new RuleId(0)))
            ]);

        var program = CreateProgram(function);

        var ex = Assert.Throws<InvalidOperationException>(() => PlanDispatchCaseValidator.Validate(program));
        Assert.Contains("must end with Return or CaseTransfer", ex.Message);
    }

#pragma verifies RDPG-ANALYSIS-011, RDPG-CONFORM-005(1)
    [SnapshotGuardFact]
    public void Validator_Accepts_Dispatch_Loop_And_Optional_Cases_With_Explicit_Terminal_Behavior()
    {
        var dispatchCase = new PlanDecisionCase(0, PlanCaseActionPipeline.Materialize([
            new PlanExpectTok(new TokenId(0)),
            new PlanCallRule(new RuleId(1))
        ], PlanCaseContext.DispatchCase));

        var loopCase = new PlanDecisionCase(0, PlanCaseActionPipeline.Materialize([
            new PlanExpectTok(new TokenId(2)),
            new PlanCallRule(new RuleId(3))
        ], PlanCaseContext.LoopCase));

        var optionalCase = new PlanDecisionCase(0, PlanCaseActionPipeline.Materialize([
            new PlanCallRule(new RuleId(4))
        ], PlanCaseContext.OptionalCase));

        var function = new PlanFunction(
            new RuleId(0),
            [
                new PlanDispatch(
                    new PlanDispatchPlan(PlanDispatchKind.Switch1, 1, [new PlanDecisionEntry(new TokenId(0), 0)], [], [0], -1, -1, []),
                    [dispatchCase],
                    new PlanNoMatchPlan(PlanNoMatchActionKind.Sync, new RuleId(0))),
                new PlanLoop(
                    new RuleId(0),
                    [new PlanDecisionEntry(new TokenId(1), 0)],
                    [],
                    [],
                    [loopCase],
                    -1),
                new PlanOptionalTokens(new RuleId(0), -1, [new PlanDecisionEntry(new TokenId(2), 0)], [optionalCase])
            ]);

        var program = CreateProgram(function);

        PlanDispatchCaseValidator.Validate(program);
    }

#pragma verifies RDPG-ANALYSIS-011, RDPG-CONFORM-005(2)
    [SnapshotGuardFact]
    public void Validator_Rejects_Dispatch_Case_Ending_In_LoopContinue()
    {
        var invalidCase = new PlanDecisionCase(0, [new PlanLoopContinue()]);
        var function = new PlanFunction(
            new RuleId(0),
            [
                new PlanDispatch(
                    new PlanDispatchPlan(PlanDispatchKind.Switch1, 1, [new PlanDecisionEntry(new TokenId(0), 0)], [], [0], -1, -1, []),
                    [invalidCase],
                    new PlanNoMatchPlan(PlanNoMatchActionKind.Sync, new RuleId(0)))
            ]);

        var program = CreateProgram(function);

        var ex = Assert.Throws<InvalidOperationException>(() => PlanDispatchCaseValidator.Validate(program));
        Assert.Contains("must end with Return or CaseTransfer", ex.Message);
    }

#pragma verifies RDPG-ANALYSIS-011, RDPG-CONFORM-005(2)
    [SnapshotGuardFact]
    public void Validator_Rejects_Loop_Case_Ending_In_CaseTransfer()
    {
        var invalidCase = new PlanDecisionCase(0, [new PlanCaseTransfer()]);
        var function = new PlanFunction(
            new RuleId(0),
            [
                new PlanLoop(
                    new RuleId(0),
                    [new PlanDecisionEntry(new TokenId(0), 0)],
                    [],
                    [],
                    [invalidCase],
                    -1)
            ]);

        var program = CreateProgram(function);

        var ex = Assert.Throws<InvalidOperationException>(() => PlanDispatchCaseValidator.Validate(program));
        Assert.Contains("must end with Return or LoopContinue", ex.Message);
    }

#pragma verifies RDPG-CONFORM-005(3)
    [Fact]
    public void Validator_Rejects_A_Loop_Case_Nested_In_Another_Case()
    {
        var loop = new PlanLoop(
            new RuleId(1),
            [new PlanDecisionEntry(new TokenId(0), 0)],
            [],
            [],
            [new PlanDecisionCase(0, [new PlanCaseTransfer()])],
            -1);
        var function = new PlanFunction(
            new RuleId(0),
            [
                new PlanDispatch(
                    new PlanDispatchPlan(PlanDispatchKind.Switch1, 1, [new PlanDecisionEntry(new TokenId(0), 0)], [], [0], -1, -1, []),
                    [new PlanDecisionCase(0, [loop, new PlanReturn()])],
                    new PlanNoMatchPlan(PlanNoMatchActionKind.Sync, new RuleId(0)))
            ]);

        var ex = Assert.Throws<InvalidOperationException>(() => PlanDispatchCaseValidator.Validate(CreateProgram(function)));
        Assert.Contains("must end with Return or LoopContinue", ex.Message);
    }

    private static ParserPlan CreateProgram(PlanFunction function)
        => new(
            [function],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            StartRule: -1);
}

