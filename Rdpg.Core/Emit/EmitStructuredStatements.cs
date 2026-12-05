namespace Rdpg.Core.Emit;

public abstract record EmitStructuredStatement;

public sealed record EmitStructuredOperation(EmitInstruction Op) : EmitStructuredStatement;

public sealed record EmitStructuredCase(int ProdIndex, IReadOnlyList<EmitStructuredStatement> Body);

public sealed record EmitStructuredDispatch(
    int PlanId,
    EmitNoMatchPlan NoMatch,
    IReadOnlyList<EmitStructuredCase> Cases) : EmitStructuredStatement;

public sealed record EmitStructuredLoop(
    int StopSetId,
    IReadOnlyList<EmitDecisionEntry> Entries,
    IReadOnlyList<EmitDecisionLookaheadEntry> BodyLookaheadEntries,
    IReadOnlyList<EmitDecisionLookaheadEntry> ExitLookaheadEntries,
    IReadOnlyList<EmitStructuredCase> Cases,
    EmitCallRef? RecoveryCall) : EmitStructuredStatement;

public sealed record EmitStructuredOptionalTokens(
    int StartSetId,
    IReadOnlyList<EmitDecisionEntry> Entries,
    IReadOnlyList<EmitStructuredCase> Cases) : EmitStructuredStatement;

public static class EmitStructuredStatementBuilder
{
    private enum RegionKind
    {
        Dispatch,
        Loop,
        OptionalTokens
    }

    public static IReadOnlyList<EmitStructuredStatement> Build(IReadOnlyList<EmitInstruction> instructions)
    {
        var root = new List<EmitStructuredStatement>();
        var stack = new Stack<RegionFrame>();

        foreach (var instruction in instructions)
        {
            switch (instruction)
            {
                case EmitBeginDispatch beginDispatch:
                    stack.Push(RegionFrame.Dispatch(beginDispatch.PlanId, beginDispatch.NoMatch));
                    break;
                case EmitBeginLoop beginLoop:
                    stack.Push(RegionFrame.Loop(
                        beginLoop.StopSetId,
                        beginLoop.Entries,
                        beginLoop.BodyLookaheadEntries,
                        beginLoop.ExitLookaheadEntries,
                        beginLoop.RecoveryCall));
                    break;
                case EmitBeginOptionalTokens beginOptional:
                    stack.Push(RegionFrame.Optional(beginOptional.StartSetId, beginOptional.Entries));
                    break;
                case EmitBeginCaseRegion beginCase:
                    BeginCase(stack, beginCase.ProdIndex);
                    break;
                case EmitEndCaseRegion:
                    EndCase(stack);
                    break;
                case EmitEndDispatch:
                    EndRegion(stack, RegionKind.Dispatch, root);
                    break;
                case EmitEndLoop:
                    EndRegion(stack, RegionKind.Loop, root);
                    break;
                case EmitEndOptionalTokens:
                    EndRegion(stack, RegionKind.OptionalTokens, root);
                    break;
                default:
                    AddOperation(stack, root, instruction);
                    break;
            }
        }

        if (stack.Count > 0)
        {
            throw new InvalidOperationException("Unterminated emit region while building structured statements.");
        }

        return root;
    }

    private static void BeginCase(Stack<RegionFrame> stack, int prodIndex)
    {
        if (stack.Count == 0)
        {
            throw new InvalidOperationException("EmitBeginCaseRegion encountered outside any region.");
        }

        var frame = stack.Peek();
        if (frame.CurrentCaseBody is not null)
        {
            throw new InvalidOperationException("Nested EmitBeginCaseRegion encountered before EmitEndCaseRegion.");
        }

        frame.CurrentCaseProdIndex = prodIndex;
        frame.CurrentCaseBody = [];
    }

    private static void EndCase(Stack<RegionFrame> stack)
    {
        if (stack.Count == 0)
        {
            throw new InvalidOperationException("EmitEndCaseRegion encountered outside any region.");
        }

        var frame = stack.Peek();
        if (frame.CurrentCaseBody is null)
        {
            throw new InvalidOperationException("EmitEndCaseRegion encountered without an active case.");
        }

        frame.Cases.Add(new EmitStructuredCase(frame.CurrentCaseProdIndex, frame.CurrentCaseBody));
        frame.CurrentCaseProdIndex = -1;
        frame.CurrentCaseBody = null;
    }

    private static void EndRegion(Stack<RegionFrame> stack, RegionKind expected, List<EmitStructuredStatement> root)
    {
        if (stack.Count == 0)
        {
            throw new InvalidOperationException($"EmitEnd{expected} encountered without matching begin.");
        }

        var frame = stack.Pop();
        if (frame.Kind != expected)
        {
            throw new InvalidOperationException($"Mismatched emit region end. Expected {frame.Kind}, got {expected}.");
        }

        if (frame.CurrentCaseBody is not null)
        {
            throw new InvalidOperationException($"Region {expected} ended before closing its current case.");
        }

        EmitStructuredStatement statement = frame.Kind switch
        {
            RegionKind.Dispatch => new EmitStructuredDispatch(frame.PlanId, frame.NoMatch, frame.Cases),
            RegionKind.Loop => new EmitStructuredLoop(
                frame.StopSetId,
                frame.Entries,
                frame.BodyLookaheadEntries,
                frame.ExitLookaheadEntries,
                frame.Cases,
                frame.RecoveryCall),
            RegionKind.OptionalTokens => new EmitStructuredOptionalTokens(frame.StartSetId, frame.Entries, frame.Cases),
            _ => throw new InvalidOperationException($"Unexpected region kind {frame.Kind}.")
        };

        AddStatement(stack, root, statement);
    }

    private static void AddOperation(Stack<RegionFrame> stack, List<EmitStructuredStatement> root, EmitInstruction instruction)
        => AddStatement(stack, root, new EmitStructuredOperation(instruction));

    private static void AddStatement(
        Stack<RegionFrame> stack,
        List<EmitStructuredStatement> root,
        EmitStructuredStatement statement)
    {
        if (stack.Count == 0)
        {
            root.Add(statement);
            return;
        }

        var frame = stack.Peek();
        if (frame.CurrentCaseBody is null)
        {
            throw new InvalidOperationException($"Operation {statement.GetType().Name} encountered inside {frame.Kind} outside any case.");
        }

        frame.CurrentCaseBody.Add(statement);
    }

    private sealed class RegionFrame
    {
        private RegionFrame(RegionKind kind)
        {
            Kind = kind;
        }

        public RegionKind Kind { get; }
        public int PlanId { get; private set; } = -1;
        public EmitNoMatchPlan NoMatch { get; private set; } = new([]);
        public int StopSetId { get; private set; } = -1;
        public int StartSetId { get; private set; } = -1;
        public IReadOnlyList<EmitDecisionEntry> Entries { get; private set; } = [];
        public IReadOnlyList<EmitDecisionLookaheadEntry> BodyLookaheadEntries { get; private set; } = [];
        public IReadOnlyList<EmitDecisionLookaheadEntry> ExitLookaheadEntries { get; private set; } = [];
        public EmitCallRef? RecoveryCall { get; private set; }
        public List<EmitStructuredCase> Cases { get; } = [];
        public int CurrentCaseProdIndex { get; set; } = -1;
        public List<EmitStructuredStatement>? CurrentCaseBody { get; set; }

        public static RegionFrame Dispatch(int planId, EmitNoMatchPlan noMatch)
            => new(RegionKind.Dispatch)
            {
                PlanId = planId,
                NoMatch = noMatch
            };

        public static RegionFrame Loop(
            int stopSetId,
            IReadOnlyList<EmitDecisionEntry> entries,
            IReadOnlyList<EmitDecisionLookaheadEntry> bodyLookaheadEntries,
            IReadOnlyList<EmitDecisionLookaheadEntry> exitLookaheadEntries,
            EmitCallRef? recoveryCall)
            => new(RegionKind.Loop)
            {
                StopSetId = stopSetId,
                Entries = entries,
                BodyLookaheadEntries = bodyLookaheadEntries,
                ExitLookaheadEntries = exitLookaheadEntries,
                RecoveryCall = recoveryCall
            };

        public static RegionFrame Optional(int startSetId, IReadOnlyList<EmitDecisionEntry> entries)
            => new(RegionKind.OptionalTokens)
            {
                StartSetId = startSetId,
                Entries = entries
            };
    }
}
