using Rdpg.Core.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class EmitStructuredStatementBuilderTests
{
#pragma verifies RDPG-RECOVERY-007(1)
    [SnapshotGuardFact]
    public void Build_NestedRegions_ProducesStructuredTree()
    {
        var instructions = new EmitInstruction[]
        {
            new EmitBeginDispatch(7, new EmitNoMatchPlan([])),
            new EmitBeginCaseRegion(0),
            new EmitBeginLoop(3, [new EmitDecisionEntry(0, 0)], [], []),
            new EmitBeginCaseRegion(0),
            new EmitBeginOptionalTokens(5, []),
            new EmitBeginCaseRegion(0),
            new EmitExpectToken(0),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitEndOptionalTokens(),
            new EmitLoopContinue(),
            new EmitEndCaseRegion(),
            new EmitEndLoop(),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitEndDispatch()
        };

        var statements = EmitStructuredStatementBuilder.Build(instructions);
        var dispatch = Assert.IsType<EmitStructuredDispatch>(Assert.Single(statements));
        Assert.Equal(7, dispatch.PlanId);

        var dispatchCase = Assert.Single(dispatch.Cases);
        Assert.Equal(2, dispatchCase.Body.Count);
        var loop = Assert.IsType<EmitStructuredLoop>(dispatchCase.Body[0]);
        Assert.IsType<EmitStructuredOperation>(dispatchCase.Body[1]);
        Assert.Equal(3, loop.StopSetId);

        var loopCase = Assert.Single(loop.Cases);
        Assert.Equal(2, loopCase.Body.Count);
        Assert.IsType<EmitStructuredOptionalTokens>(loopCase.Body[0]);
        Assert.IsType<EmitStructuredOperation>(loopCase.Body[1]);
    }

#pragma verifies RDPG-RECOVERY-007(2)
    [SnapshotGuardFact]
    public void Build_EndCaseWithoutActiveCase_Throws()
    {
        var instructions = new EmitInstruction[]
        {
            new EmitEndCaseRegion()
        };

        var ex = Assert.Throws<InvalidOperationException>(() => EmitStructuredStatementBuilder.Build(instructions));
        Assert.Contains("EmitEndCaseRegion encountered outside any region", ex.Message);
    }

#pragma verifies RDPG-RECOVERY-007(2)
    [SnapshotGuardFact]
    public void Build_MismatchedRegionEnd_Throws()
    {
        var instructions = new EmitInstruction[]
        {
            new EmitBeginDispatch(1, new EmitNoMatchPlan([])),
            new EmitEndLoop()
        };

        var ex = Assert.Throws<InvalidOperationException>(() => EmitStructuredStatementBuilder.Build(instructions));
        Assert.Contains("Mismatched emit region end", ex.Message);
    }

#pragma verifies RDPG-RECOVERY-007(2)
    [SnapshotGuardFact]
    public void Build_OperationInsideRegionOutsideCase_Throws()
    {
        var instructions = new EmitInstruction[]
        {
            new EmitBeginDispatch(1, new EmitNoMatchPlan([])),
            new EmitExpectToken(0)
        };

        var ex = Assert.Throws<InvalidOperationException>(() => EmitStructuredStatementBuilder.Build(instructions));
        Assert.Contains("outside any case", ex.Message);
    }
}
