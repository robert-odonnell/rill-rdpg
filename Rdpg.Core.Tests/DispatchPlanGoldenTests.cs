using Rdpg.Core.Emit;
using Rdpg.Planning.Emit;
using System.IO;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class DispatchPlanGoldenTests
{
    // spec: RDPG-CONFORM-007(1)
    [SnapshotGuardTheory]
    [InlineData(EmitDispatchKind.Switch1, "dispatch.switch1.golden.dslfrag")]
    [InlineData(EmitDispatchKind.IfChain1, "dispatch.ifchain1.golden.dslfrag")]
    [InlineData(EmitDispatchKind.SwitchK, "dispatch.switchk.golden.dslfrag")]
    [InlineData(EmitDispatchKind.GuardedDispatch, "dispatch.guarded.golden.dslfrag")]
    [InlineData(EmitDispatchKind.Fallback, "dispatch.fallback.golden.dslfrag")]
    public void DispatchKind_EmitsStableDecisionDsl(EmitDispatchKind kind, string snapshot)
    {
        var program = BuildParserProgram(kind);
        var dsl = ParserDslProgram.Build(program);
        var actual = TestPipelineHelpers.Normalize(ParserDslPrettyPrinter.PrintSection(dsl, ParserDslSectionKind.Decisions));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", snapshot)));
        Assert.Equal(expected, actual);
    }

    public static EmitParserProgram BuildParserProgram(EmitDispatchKind kind)
    {
        var plan = BuildPlan(kind);
        var ops = new List<EmitInstruction>
        {
            new EmitBeginNode(0),
            new EmitBeginDispatch(0, new EmitNoMatchPlan([])),
            new EmitBeginCaseRegion(0),
            new EmitExpectToken(0),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitBeginCaseRegion(1),
            new EmitExpectToken(1),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitBeginCaseRegion(2),
            new EmitExpectToken(2),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitEndDispatch(),
            new EmitEndNode(0),
            new EmitReturn()
        };

        var sections = new List<EmitSection>
        {
            new EmitTokensTable([
                new EmitToken(0, "A"),
                new EmitToken(1, "B"),
                new EmitToken(2, "C")]),
            new EmitNameTable([new EmitRuleName(0, "Start")], []),
            new EmitTokenSetsTable([new EmitTokenSet(0, [0, 1, 2])]),
            new EmitGuardsTable([], [], [], [], []),
            new EmitDecisionsTable([plan], [new EmitDecisionFunction(0, 0)]),
            new EmitRecoveryTable([]),
            new EmitPrattTable([]),
            new EmitParserFunction(EmitParserFunctionKind.LLRule, 0, new EmitCallRef(0, EmitCallKind.GlobalRule, -1), 0, ops)
        };

        return new EmitParserProgram(sections);
    }

    private static EmitDecisionPlan BuildPlan(EmitDispatchKind kind)
    {
        return kind switch
        {
            EmitDispatchKind.Switch1 => new(0, kind, 1,
                [new(0, 0), new(1, 1), new(2, 2)], [], [0, 1, 2], -1, -1, []),
            EmitDispatchKind.IfChain1 => new(0, kind, 1,
                [new(0, 0), new(1, 1)], [], [0, 1, 2], 2, -1, []),
            EmitDispatchKind.SwitchK => new(0, kind, 2,
                [], [new([0, 1], 0), new([0, 2], 1), new([1, 2], 2)], [0, 1, 2], -1, -1, []),
            EmitDispatchKind.GuardedDispatch => new(0, kind, 1,
                [new(0, 0), new(1, 1)], [], [0, 1, 2], 2, 0, [0]),
            _ => new(0, kind, 1,
                [new(0, 0), new(1, 1)], [], [0, 1, 2], 2, 0, [0])
        };
    }
}
