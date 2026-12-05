using Rdpg.Core.Ast;
using Rdpg.Core.Emit;
using Rdpg.Emit.CSharp;
using Rdpg.Planning.Plan;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class ControlFlowEmissionTests
{
    // spec: RDPG-RECOVERY-006(3)
    [Fact]
    public void OrdinaryDispatchSyncIsOneShotAndHasNoProgressWrapper()
    {
        var function = BuildFunction([
            new EmitBeginDispatch(0, new EmitNoMatchPlan([new EmitNoMatchSync(0)])),
            new EmitEndDispatch(), new EmitReturn()
        ]);
        var body = RenderFunction(function);
        Assert.Equal(["Sync_Start();", "break;"], body.SkipWhile(line => line != "Sync_Start();").Take(2));
        Assert.DoesNotContain(body, line => line.Contains("Recovery", StringComparison.Ordinal));
    }

    // spec: RDPG-RECOVERY-007(3)
    [SnapshotGuardFact]
    public void OptionalInlineCaseTransfer_EmitsNoTransfer()
    {
        var function = BuildFunction([
            new EmitBeginNode(0),
            new EmitBeginOptionalTokens(0, []),
            new EmitBeginCaseRegion(0),
            new EmitExpectToken(0),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitEndOptionalTokens(),
            new EmitEndNode(0),
            new EmitReturn()
        ]);

        var body = RenderFunction(function);

        Assert.Equal(0, Count(body, "break;"));
        Assert.Equal(0, Count(body, "continue;"));
    }

    // spec: RDPG-RECOVERY-007(3)
    [SnapshotGuardFact]
    public void DispatchCaseCaseTransfer_EmitsBreak()
    {
        var function = BuildFunction([
            new EmitBeginNode(0),
            new EmitBeginDispatch(0, new EmitNoMatchPlan([])),
            new EmitBeginCaseRegion(0),
            new EmitExpectToken(0),
            new EmitCaseTransfer(),
            new EmitEndCaseRegion(),
            new EmitEndDispatch(),
            new EmitEndNode(0),
            new EmitReturn()
        ]);

        var body = RenderFunction(function);

        Assert.Equal(2, Count(body, "break;"));
        Assert.Equal(0, Count(body, "continue;"));
    }

    // spec: RDPG-RECOVERY-007(3)
    [SnapshotGuardFact]
    public void LoopCaseLoopContinue_EmitsContinue()
    {
        var function = BuildFunction([
            new EmitBeginNode(0),
            new EmitBeginLoop(0, [new EmitDecisionEntry(0, 0)], [], []),
            new EmitBeginCaseRegion(0),
            new EmitExpectToken(0),
            new EmitLoopContinue(),
            new EmitEndCaseRegion(),
            new EmitEndLoop(),
            new EmitEndNode(0),
            new EmitReturn()
        ]);

        var body = RenderFunction(function);

        Assert.Equal(1, Count(body, "continue;"));
    }

    // spec: RDPG-RECOVERY-005(1), RDPG-RECOVERY-006(1)
    [SnapshotGuardFact]
    public void RecoverableRepeat_EmitsStopAwareProgressCheckedFallback()
    {
        const string grammar = """
            @tokens
            {
              Special
              {
                EndOfInput: EndOfInput;
                Error: Error;
              }
              Main
              {
                "a": A;
                "b": B;
              }
            }

            @ll
            {
              Start @start @recover($EndOfInput)
                = { Item }@loop, $EndOfInput;
              Item @recover("b", $EndOfInput) = "a";
            }
            """;

        var parser = TestPipelineHelpers.GenerateParserProgramCSharp(grammar);

        Assert.Contains("if (InSet(PeekKind(0),", parser, StringComparison.Ordinal);
        Assert.Contains("var recoveryCheckpoint = CaptureRecoveryPosition();", parser, StringComparison.Ordinal);
        Assert.Contains("Parse_Item();", parser, StringComparison.Ordinal);
        Assert.Contains("EnsureRecoveryProgress(recoveryCheckpoint);", parser, StringComparison.Ordinal);
    }

    // spec: RDPG-RECOVERY-008(2)
    [SnapshotGuardFact]
    public void RecoverableRepeat_AlwaysStopsAtEndOfInput()
    {
        const string grammar = """
            @tokens
            {
              Special
              {
                EndOfInput: EndOfInput;
                Error: Error;
              }
              Main
              {
                "a": A;
                "{": LeftBrace;
                "}": RightBrace;
              }
            }

            @ll
            {
              Start @start = "{", { Item }@loop, "}", $EndOfInput;
              Item @recover("}") = "a";
            }
            """;

        var (model, plan, _, interner) =
            TestPipelineHelpers.BuildParserProgramFromGrammar(grammar);
        var loop = Assert.Single(
            plan.Functions.SelectMany(static function => function.Ops.OfType<PlanLoop>()));
        var stopNames = plan.TokenSets[loop.StopSet].Tokens
            .Select(token => model.Tokens[token.Value].Key)
            .OfType<AstTokenIdentKey>()
            .Select(key => interner.Get(key.Identifier.TextId))
            .ToArray();

        Assert.Contains("EndOfInput", stopNames, StringComparer.Ordinal);
    }

    // spec: RDPG-RECOVERY-007(3)
    [SnapshotGuardFact]
    public void NoMatchLoopContinue_OutsideLoop_Throws()
    {
        var function = BuildFunction([
            new EmitBeginNode(0),
            new EmitBeginDispatch(0, new EmitNoMatchPlan([new EmitNoMatchLoopContinue()])),
            new EmitEndDispatch(),
            new EmitEndNode(0),
            new EmitReturn()
        ]);

        var ex = Assert.Throws<InvalidOperationException>(() => RenderFunction(function));
        Assert.Contains("No-match LoopContinue action requires an enclosing loop context", ex.Message, StringComparison.Ordinal);
    }

    // spec: RDPG-RECOVERY-007(3)
    [SnapshotGuardFact]
    public void CaseTransferOutsideStructuredRegion_Throws()
    {
        var function = BuildFunction([
            new EmitBeginNode(0),
            new EmitCaseTransfer(),
            new EmitEndNode(0),
            new EmitReturn()
        ]);

        var ex = Assert.Throws<InvalidOperationException>(() => RenderFunction(function));
        Assert.Contains("EmitCaseTransfer cannot be emitted outside dispatch/optional-case contexts", ex.Message, StringComparison.Ordinal);
    }

    // spec: RDPG-RECOVERY-007(3)
    [SnapshotGuardFact]
    public void LoopContinueOutsideStructuredRegion_Throws()
    {
        var function = BuildFunction([
            new EmitBeginNode(0),
            new EmitLoopContinue(),
            new EmitEndNode(0),
            new EmitReturn()
        ]);

        var ex = Assert.Throws<InvalidOperationException>(() => RenderFunction(function));
        Assert.Contains("EmitLoopContinue can only be emitted inside loop-case contexts", ex.Message, StringComparison.Ordinal);
    }

    private static EmitParserFunction BuildFunction(IReadOnlyList<EmitInstruction> ops)
        => new(EmitParserFunctionKind.LLRule, 0, new EmitCallRef(0, EmitCallKind.GlobalRule, -1), 0, ops);

    // The function's body lines, trimmed, from a program holding just that function.
    private static string[] RenderFunction(EmitParserFunction function)
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(
        [
            new EmitTokensTable([new EmitToken(0, "A")]),
            new EmitNameTable([new EmitRuleName(0, "Start")], []),
            new EmitTokenSetsTable([new EmitTokenSet(0, [0])]),
            new EmitGuardsTable([], [], [], [], []),
            new EmitDecisionsTable([], []),
            new EmitRecoveryTable([]),
            new EmitPrattTable([]),
            function
        ]);
        var lines = text.Split('\n');
        var header = Array.IndexOf(lines, "    public void Parse_Start()");
        Assert.True(header >= 0, text);
        var end = Array.IndexOf(lines, "    }", header);
        return lines[(header + 2)..end].Select(line => line.Trim()).ToArray();
    }

    private static int Count(string[] body, string line) => body.Count(candidate => candidate == line);
}
