using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Rdpg.Runtime;

// Where a Pratt loop stood before it parsed a left operand: the open node, how
// many children it had, and where the operand starts (RDPG-CONTRACT-013(2)).
public readonly record struct NodeMark(int Node, int FirstChild, int Start);

// The base of every generated parser (RDPG-CONTRACT-009). It reads tokens
// through @split views and guard cursors, accepts soft tokens where their base
// is expected, recovers, and reports the parse to a sink as it goes. The
// generated subclass supplies the grammar: its decisions, rules and tables.
public abstract class Parser<TToken, TNode>
    where TToken : unmanaged, Enum
    where TNode : unmanaged, Enum
{
    // A guard cursor packs a physical token offset from the parser's position
    // and a part within that token, so cursors order as the tokens do.
    private const int CursorPartBits = 3;

    private readonly TokenBuffer tokens;
    private readonly IParseSink sink;
    private readonly ParserTables tables;
    private OpenNode[] open = new OpenNode[32];
    private int openCount;
    private readonly List<ushort> splitModes = [];
    private int rootChildren;
    private int nextNode = 1;
    private int nextRun;
    private int guardDepth;
    private int lastConsumedEnd;
    private int failures;
    private bool endConsumed;

    // Set when a `@sealed` rule finishes (to FullySealed) or an `@attach` rule
    // does (to its level), and cleared by the next token the parser, or a trial
    // parse, takes (RDPG-RECOVERY-019, RDPG-RECOVERY-022). While it is set, no
    // operator binding tighter than it continues the operand.
    private const int Unsealed = int.MaxValue;
    private const int FullySealed = int.MinValue;
    private int sealedAt = Unsealed;
    private int guardSealedAt = Unsealed;

    // Where the operand a leveled table is reading begins, and the binding
    // power it is read at, for the `@attach` rules a decision there asks
    // (RDPG-ANALYSIS-021). The parser's and the trial parses' are kept apart.
    private const long NoOperand = -1;
    private long operandAt = NoOperand;
    private int operandFloor;
    private long guardOperandAt = NoOperand;
    private int guardOperandFloor;
    private long work;
    private Dictionary<GuardMemoKey, bool>? guardMemo;
    private long guardMemoHits;

    // The parser's position: a physical token, and when a split has begun
    // presenting that token in parts, the part it has reached.
    private int position;
    private SplitMapping? pending;
    private int partIndex;

    // Whether every token reads as itself: no split is in force, and none has
    // begun to present the current token in parts. Nearly every read is one of
    // these, and needs no view.
    private bool Whole => pending is null && splitModes.Count == 0;

    protected Parser(TokenBuffer tokens, IParseSink sink, ParserTables tables)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(tables);
        if (Unsafe.SizeOf<TToken>() != sizeof(ushort) || Unsafe.SizeOf<TNode>() != sizeof(ushort))
            throw new InvalidOperationException("Generated token and node enums must have underlying type ushort.");
        if (tokens.EndOfInput != tables.EndOfInput)
            throw new ArgumentException("The token buffer ends with another EndOfInput kind than the grammar's.", nameof(tokens));

        this.tokens = tokens;
        this.sink = sink;
        this.tables = tables;
        WorkLimit = ParseLimits.WorkFor(tokens.Count);
    }

    // Open nodes plus active guard trial parses may not reach this
    // (RDPG-RECOVERY-017).
    public int NestingLimit { get; init; } = 512;

    // The steps this parser may take, counted over everything it does: nodes
    // opened, tokens consumed or skipped, and every step of every guard trial
    // parse, whether or not the trial held (RDPG-RECOVERY-020). Zero or less
    // is no limit. The default is ParseLimits.WorkFor the buffer's tokens.
    public long WorkLimit { get; init; }


    // The steps taken so far. It only grows.
    public long Work => work;

    // Whether a guard's answer is kept and given again when the same guard is
    // asked at the same place (RDPG-RECOVERY-021).
    public bool MemoizeGuards { get; init; } = true;

    // The answers kept at most. Past it a guard is evaluated each time it is
    // asked, as it is without the memo.
    public int GuardMemoLimit { get; init; } = 1 << 18;

    // Answers kept, and guards answered from them, so far.
    public int GuardMemoEntries => guardMemo?.Count ?? 0;

    public long GuardMemoHits => guardMemoHits;

    // The physical token the parser stands at.
    public int Position => position;

    // Null by default. Ordinary generated parsers contain no observation calls.
    public IParseObserver? Observer { get; init; }

    protected int ObserveChoice(int rule, int alternative, bool speculative = false, int cursor = 0)
    {
        if (Observer is { } observer)
        {
            var view = speculative ? GuardView(cursor) : Peek(0);
            observer.Observe(new ParseObservation("choice", rule, alternative, -1, alternative >= 0,
                speculative, Event(view, view.Kind)));
        }
        return alternative;
    }

    protected bool ObserveGuard(int guard, bool result, bool speculative = false, int cursor = 0)
    {
        if (Observer is { } observer)
        {
            var view = speculative ? GuardView(cursor) : Peek(0);
            observer.Observe(new ParseObservation("guard", -1, -1, guard, result,
                speculative, Event(view, view.Kind)));
        }
        return result;
    }

    // The splits in force.
    public int SplitDepth => splitModes.Count;

    // True while the parser is part-way through a composite token.
    public bool InsidePart => pending is not null;

    private ushort EndOfInput => tables.EndOfInput;

    // ---- token views (RDPG-RECOVERY-012) --------------------------------

    protected TToken PeekKind(int lookahead = 0) =>
        AsToken(Whole ? tokens.At(position + lookahead).Kind : Peek(lookahead).Kind);

    protected bool Accepts(TToken expected, TToken actual) => Accepts(Raw(expected), Raw(actual));

    protected bool InSet(TToken kind, TToken[] set) => InSet(Raw(kind), set);

    // ---- structure (RDPG-RECOVERY-015) ----------------------------------

    protected void Enter(TNode kind)
    {
        Charge();
        CheckDepth();
        var start = CurrentStart;
        AddChild();
        Open(Raw(kind), start, 0);
        sink.StartNode(Raw(kind), start);
    }

    protected NodeMark Mark() =>
        openCount == 0
            ? new NodeMark(0, rootChildren, CurrentStart)
            : new NodeMark(open[openCount - 1].Id, open[openCount - 1].Children, CurrentStart);

    // Opens a node over the children the open node gained since `mark`: the
    // left operand an operator has just bound.
    protected void EnterAt(NodeMark mark, TNode kind)
    {
        Charge();
        CheckDepth();
        var (node, children) = openCount == 0 ? (0, rootChildren) : (open[openCount - 1].Id, open[openCount - 1].Children);
        if (mark.Node != node || mark.FirstChild > children)
            throw new InvalidOperationException("A node mark was used outside the node it was taken in.");

        if (openCount == 0)
            rootChildren = mark.FirstChild + 1;
        else
            open[openCount - 1].Children = mark.FirstChild + 1;
        Open(Raw(kind), mark.Start, children - mark.FirstChild);
        sink.StartNodeAt(mark.FirstChild, Raw(kind), mark.Start);
    }

    // Called by the consuming parser only. Probing a guarded alternative does
    // not open nodes and cannot publish a rejection from a speculative match.
#pragma implements RDPG-RECOVERY-023(1), RDPG-RECOVERY-023(3)
    protected void SetDiagnostic(int code, string message, bool reject)
    {
        var view = Peek(0);
        open[openCount - 1].Diagnostic = new(code, message, reject, Event(view, view.Kind), failures);
    }

    // Preserve the expected token or set even when a grammar supplies the
    // wording of a direct expectation (RDPG-RECOVERY-016(1), (3)).
    private void ReportFailure(ParseProblem problem)
    {
        failures++;
#pragma implements RDPG-RECOVERY-023(1)
        if (openCount > 0 && open[openCount - 1].Diagnostic is { Reject: false } diagnostic)
            problem = problem with { Code = diagnostic.Code, Message = diagnostic.Message };
        sink.Problem(problem);
    }

    protected void Exit(TNode kind)
    {
        if (openCount == 0 || open[openCount - 1].Kind != Raw(kind))
            throw new InvalidOperationException($"The parser exited node kind {Raw(kind)} without entering it.");

        ref readonly var node = ref open[--openCount];
        // A rule that needed recovery did not match the rejected form.
#pragma implements RDPG-RECOVERY-023(1), RDPG-RECOVERY-023(3)
        if (node.Diagnostic is { Reject: true } diagnostic && diagnostic.FailuresAtEntry == failures)
        {
            // An empty match diagnoses the lookahead (or the zero-width EOF).
            var first = diagnostic.First;
            sink.Problem(new ParseProblem(ProblemKind.Rejected, [], first)
            {
                Code = diagnostic.Code,
                Message = diagnostic.Message,
                Length = lastConsumedEnd > first.Start ? lastConsumedEnd - first.Start : first.Length
            });
        }
        sink.FinishNode(Math.Max(node.Start, lastConsumedEnd));
    }

    // ---- consuming (RDPG-RECOVERY-014, RDPG-RECOVERY-016) -----------------

    protected void Expect(TToken kind)
    {
        if (Match(kind))
            return;

        var expected = Raw(kind);
        var view = Peek(0);
        ReportFailure(new ParseProblem(ProblemKind.ExpectedToken, [expected], Event(view, view.Kind)));
        if (expected == EndOfInput)
        {
            // What follows the start rule is skipped so every token is reported.
            var run = -1;
            for (var rest = Peek(0); rest.Kind != EndOfInput; rest = Peek(0))
            {
                if (run < 0)
                    run = nextRun++;
                Skip(rest, run, SkipKind.TrailingInput);
            }

            Consume(Peek(0), expected);
            return;
        }

        sink.Missing(MissingKind.Token, [expected], view.Start);
        AddChild();
    }

    protected bool Match(TToken kind)
    {
        var expected = Raw(kind);
        if (Whole)
        {
            ref readonly var token = ref tokens.At(position);
            if (!Accepts(expected, token.Kind))
                return false;

            Consume(new View(token.Kind, position, -1, token.Start, token.End, token.NewlineBefore, null), expected);
            return true;
        }

        var view = Peek(0);
        if (!Accepts(expected, view.Kind))
            return false;

        Consume(view, expected);
        return true;
    }

    // ---- sealed rules (RDPG-RECOVERY-019) --------------------------------

    protected void Seal() => sealedAt = FullySealed;

    protected bool Sealed => sealedAt != Unsealed;

    protected void GuardSeal() => guardSealedAt = FullySealed;

    protected bool GuardSealed => guardSealedAt != Unsealed;

    // ---- binding levels (RDPG-ANALYSIS-021, RDPG-RECOVERY-022) ------------

    // An `@attach` rule finished: no operator binding tighter than `level`
    // continues it until the next token is taken.
    protected void SealAt(int level) => sealedAt = Math.Min(sealedAt, level);

    // The loosest binding power an operator may have while the parser is
    // sealed; FullySealed after a `@sealed` rule.
    protected int SealLevel => sealedAt;

    protected void GuardSealAt(int level) => guardSealedAt = Math.Min(guardSealedAt, level);

    protected int GuardSealLevel => guardSealedAt;

    // A leveled table is about to read its operand at minimum binding power
    // `floor`. A table entered where an enclosing table's operand begins reads
    // that operand, so the enclosing floor stands.
    protected void BeginOperand(int floor)
    {
        var here = CaptureRecoveryPosition();
        if (operandAt == here)
            return;

        operandAt = here;
        operandFloor = floor;
    }

    protected void EndOperand() => operandAt = NoOperand;

    protected void GuardBeginOperand(int cursor, int floor)
    {
        var here = Tag(GuardState(cursor));
        if (guardOperandAt == here)
            return;

        guardOperandAt = here;
        guardOperandFloor = floor;
    }

    protected void GuardEndOperand() => guardOperandAt = NoOperand;

    // Whether a rule at binding level `level` may stand at the cursor: where no
    // operand begins it may; where one does, only if the operand is read at no
    // tighter a binding power than the level. A decision of the parser asks the
    // parser's operand, one inside a trial the trial's.
    protected bool OperandAllows(int cursor, int level) => OperandFloorAt(Tag(GuardState(cursor))) <= level;

    // An `@attach` rule's parse checks its level itself, where it begins, as its
    // trial parse does: a decision asks the level only where it has another
    // production to choose, so a rule reached through a rule with one production,
    // or as the only claim on its token, would otherwise stand at any level. Read
    // where its operand is bound tighter than the level, no production applies
    // there: that is reported, and the form is read as written (RDPG-ANALYSIS-021(1)).
    protected void RequireLevel(int level)
    {
        if (OperandAllows(0, level))
            return;

        var view = Peek(0);
        ReportFailure(new ParseProblem(ProblemKind.NoAlternative, [], Event(view, view.Kind)));
    }

    private int OperandFloorAt(long here) =>
        guardDepth == 0
            ? operandAt == here ? operandFloor : int.MinValue
            : guardOperandAt == here ? guardOperandFloor : int.MinValue;

    // A position as CaptureRecoveryPosition packs it.
    private static long Tag((int Position, SplitMapping? Mapping, int Part) state) =>
        ((long)state.Position << 32) | (uint)(state.Mapping is null ? 0 : state.Part + 1);

    // ---- guard memo (RDPG-RECOVERY-021) ----------------------------------

    // Everything a guard's answer depends on: the guard, the token and part it
    // starts at, the split that part was reached in, the split in force, and
    // where its lookahead ends. Positions are the buffer's, so an answer found
    // during a trial parse serves the parser when it arrives there.
    protected GuardMemoKey GuardKey(int plan, int cursor, int limitCursor)
    {
        Charge();
        // A guard the parser asks starts its trials with the parser's operand
        // open, so a table a trial enters where that operand begins reads it at
        // the floor the parse reads it at (RDPG-ANALYSIS-021(4)). The key's floor
        // below is that operand's, so an answer is kept per floor.
        if (guardDepth == 0)
        {
            guardOperandAt = operandAt;
            guardOperandFloor = operandFloor;
        }
        var (at, mapping, part) = GuardState(cursor);
        var limit = limitCursor == int.MaxValue
            ? long.MaxValue
            : ((long)(position + (limitCursor >> CursorPartBits)) << CursorPartBits) | (uint)(limitCursor & ((1 << CursorPartBits) - 1));
        return new GuardMemoKey(
            plan,
            at,
            part,
            mapping?.Mode ?? -1,
            splitModes.Count == 0 ? -1 : splitModes[^1],
            limit,
            guardSealedAt,
            OperandFloorAt(Tag((at, mapping, part))))
        {
            WasOperandAt = guardOperandAt,
            WasOperandFloor = guardOperandFloor
        };
    }

    protected bool GuardRecall(in GuardMemoKey key, out bool held)
    {
        held = false;
        if (guardMemo is null || !guardMemo.TryGetValue(key, out held))
            return false;

        guardMemoHits++;
        return true;
    }

    // A guard is a question, so asking it leaves a trial parse as sealed or
    // unsealed as it was. An answer is kept only when the guard finished: a
    // limit that stops the parse throws past this.
    protected bool GuardRemember(in GuardMemoKey key, bool held)
    {
        guardSealedAt = key.WasSealedAt;
        guardOperandAt = key.WasOperandAt;
        guardOperandFloor = key.WasOperandFloor;
        if (MemoizeGuards && (guardMemo ??= []).Count < GuardMemoLimit)
            guardMemo[key] = held;
        return held;
    }

    // A guard that takes tokens without the memo leaves a trial parse as sealed
    // as it found it, as GuardRemember does for one with it.
    protected bool GuardKeepSeal(bool wasSealed, bool held)
    {
        guardSealedAt = wasSealed ? FullySealed : Unsealed;
        return held;
    }

    // As above, in a grammar with `@attach` rules, whose seals have levels.
    protected bool GuardKeepSeal(int wasSealedAt, bool held)
    {
        guardSealedAt = wasSealedAt;
        return held;
    }

    // ---- recovery (RDPG-RECOVERY-016) -----------------------------------

    // A decision found no production for the token at the parser's position.
    protected void SetExpected(TToken[] expected)
    {
        var kinds = Raw(expected);
        var view = Peek(0);
        ReportFailure(new ParseProblem(ProblemKind.NoAlternative, kinds, Event(view, view.Kind)));
        sink.Missing(MissingKind.Production, kinds, view.Start);
        AddChild();
    }

    // Skips as one run up to a token `follow` accepts, which stays, or through
    // a token `sync` accepts.
    protected void Recover(TToken[] sync, TToken[] follow)
    {
        var run = -1;
        while (true)
        {
            var view = Peek(0);
            if (view.Kind == EndOfInput || InSet(view.Kind, follow))
                return;

            if (run < 0)
                run = nextRun++;
            Skip(view, run, SkipKind.Recovery);
            if (InSet(view.Kind, sync))
                return;
        }
    }

    protected long CaptureRecoveryPosition() =>
        ((long)position << 32) | (uint)(pending is null ? 0 : partIndex + 1);

    // Skips one token when the parser has not moved since `checkpoint`.
    protected void EnsureRecoveryProgress(long checkpoint)
    {
        if (CaptureRecoveryPosition() != checkpoint)
            return;

        var view = Peek(0);
        if (view.Kind != EndOfInput)
            Skip(view, nextRun++, SkipKind.Progress);
    }

    // ---- scopes ---------------------------------------------------------

    protected SplitScope SplitOn(ushort mode)
    {
        if (!tables.HasSplitMode(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "The grammar declares no split in this mode.");

        splitModes.Add(mode);
        return new SplitScope(this, splitModes.Count);
    }

    // Evaluates part of a guard with `mode` in force (RDPG-RECOVERY-018(4)).
    protected bool GuardInSplit(ushort mode, Func<bool> test)
    {
        ArgumentNullException.ThrowIfNull(test);
        using var scope = SplitOn(mode);
        return test();
    }

    // A guard trial parse counts toward the nesting limit (RDPG-RECOVERY-017).
    protected GuardScope EnterGuard()
    {
        Charge();
        CheckDepth();
        guardDepth++;
        return new GuardScope(this);
    }

    public readonly struct SplitScope : IDisposable
    {
        private readonly Parser<TToken, TNode> parser;
        private readonly int depth;

        internal SplitScope(Parser<TToken, TNode> parser, int depth)
        {
            this.parser = parser;
            this.depth = depth;
        }

        public void Dispose()
        {
            if (parser.splitModes.Count != depth)
                throw new InvalidOperationException("Split scopes must close in the order they opened.");
            parser.splitModes.RemoveAt(depth - 1);
        }
    }

    public readonly struct GuardScope : IDisposable
    {
        private readonly Parser<TToken, TNode> parser;

        internal GuardScope(Parser<TToken, TNode> parser) => this.parser = parser;

        public void Dispose() => parser.guardDepth--;
    }

    // ---- guard cursors (RDPG-RECOVERY-013): never consume, never report ----

    protected TToken GuardPeek(int cursor, int limitCursor) =>
        AsToken(cursor >= limitCursor ? EndOfInput : GuardKind(cursor));

    protected TToken GuardPeekAhead(int cursor, int ahead, int limitCursor)
    {
        for (var index = 0; index < ahead; index++)
            cursor = CursorAfter(cursor);
        return GuardPeek(cursor, limitCursor);
    }

    protected bool GuardExpect(ref int cursor, int limitCursor, TToken kind)
    {
        Charge();
        if (cursor >= limitCursor || !Accepts(Raw(kind), GuardKind(cursor)))
            return false;

        guardSealedAt = Unsealed;
        cursor = CursorAfter(cursor);
        return true;
    }

    // Takes the token at the cursor, as a trial parse does.
    protected int GuardAdvance(int cursor)
    {
        Charge();
        guardSealedAt = Unsealed;
        return CursorAfter(cursor);
    }

    // Whether the cursor stands at a whole token that no split presents.
    private bool WholeAt(int cursor) => (cursor & ((1 << CursorPartBits) - 1)) == 0 && Whole;

    private ushort GuardKind(int cursor) =>
        WholeAt(cursor) ? tokens.At(position + (cursor >> CursorPartBits)).Kind : GuardView(cursor).Kind;

    private int CursorAfter(int cursor)
    {
        if (WholeAt(cursor))
            return cursor + (1 << CursorPartBits);

        var (at, mapping, part) = GuardState(cursor);
        Advance(ref at, ref mapping, ref part, Create(at, mapping, part));
        var offset = at - position;
        var packedPart = mapping is null ? 0 : offset == 0 && pending is not null ? part - partIndex : part;
        return (offset << CursorPartBits) | packedPart;
    }

    // `count` whole physical tokens past the cursor. A count that no cursor can reach sets no limit of its own.
    protected static int GuardLimit(int cursor, int count) =>
        (int)Math.Min(int.MaxValue, ((long)(cursor >> CursorPartBits) + count) << CursorPartBits);

    // A part after the first never has a line terminator before it.
    protected bool GuardNewlineBefore(int cursor) => GuardView(cursor).NewlineBefore;

    private View GuardView(int cursor)
    {
        var (at, mapping, part) = GuardState(cursor);
        return Create(at, mapping, part);
    }

    private (int Position, SplitMapping? Mapping, int Part) GuardState(int cursor)
    {
        var offset = cursor >> CursorPartBits;
        var part = cursor & ((1 << CursorPartBits) - 1);
        var at = position + offset;
        if (offset == 0 && pending is not null)
            return (at, pending, partIndex + part);
        if (part == 0)
            return (at, null, 0);

        // Inside a composite: the mapping the split in force declares for it,
        // or failing that, whichever does.
        var composite = tokens.At(at).Kind;
        var mapping = (splitModes.Count == 0 ? null : tables.SplitOf(splitModes[^1], composite))
            ?? tables.AnySplitOf(composite)
            ?? throw new InvalidOperationException($"A guard cursor is inside token {composite}, which no split declares.");
        return (at, mapping, part);
    }

    // ---- internals ------------------------------------------------------

    private View Peek(int lookahead)
    {
        if (pending is null && splitModes.Count == 0)
            return Create(position + lookahead, null, 0);

        var at = position;
        var mapping = pending;
        var part = partIndex;
        var current = Create(at, mapping, part);
        for (var offset = 0; offset < lookahead; offset++)
        {
            Advance(ref at, ref mapping, ref part, current);
            current = Create(at, mapping, part);
        }

        return current;
    }

    private View Create(int at, SplitMapping? mapping, int part)
    {
        var index = Math.Min(at, tokens.Count - 1);
        ref readonly var physical = ref tokens.At(index);
        if (mapping is null && splitModes.Count > 0)
        {
            mapping = tables.SplitOf(splitModes[^1], physical.Kind);
            part = 0;
        }

        if (mapping is null)
            return new View(physical.Kind, index, -1, physical.Start, physical.End, physical.NewlineBefore, null);

        var start = physical.Start;
        var width = 0;
        for (var each = 0; each < mapping.PartWidths.Length; each++)
        {
            if (each < part)
                start += mapping.PartWidths[each];
            width += mapping.PartWidths[each];
        }

        if (width != physical.Length)
            throw new InvalidOperationException($"Token {physical.Kind} at {physical.Start} does not have the width its split declares.");

        return new View(
            mapping.Parts[part],
            index,
            part,
            start,
            start + mapping.PartWidths[part],
            part == 0 && physical.NewlineBefore,
            mapping);
    }

    private static void Advance(ref int at, ref SplitMapping? mapping, ref int part, in View view)
    {
        if (view.Mapping is { } split && view.Part + 1 < split.Parts.Length)
        {
            mapping = split;
            part = view.Part + 1;
            return;
        }

        mapping = null;
        part = 0;
        at++;
    }

    private void Consume(in View view, ushort accepted)
    {
        Charge();
        if (view.Kind == EndOfInput)
        {
            // EndOfInput is not source text: it is reported once and moves no
            // node's end.
            if (endConsumed)
                return;
            endConsumed = true;
            sink.Token(Event(view, accepted));
            AddChild();
            return;
        }

        sink.Token(Event(view, accepted));
        AddChild();
        lastConsumedEnd = Math.Max(lastConsumedEnd, view.End);
        sealedAt = Unsealed;
        guardSealedAt = Unsealed;
        Advance(ref position, ref pending, ref partIndex, view);
    }

    private void Skip(in View view, int run, SkipKind kind)
    {
        Charge();
        sink.Skipped(Event(view, view.Kind), run, kind);
        AddChild();
        lastConsumedEnd = Math.Max(lastConsumedEnd, view.End);
        sealedAt = Unsealed;
        guardSealedAt = Unsealed;
        Advance(ref position, ref pending, ref partIndex, view);
    }

    private bool Accepts(ushort expected, ushort actual) =>
        expected == actual || tables.BaseOf(actual) == expected;

    private bool InSet(ushort kind, TToken[] set)
    {
        var kinds = MemoryMarshal.Cast<TToken, ushort>(set.AsSpan());
        if (kinds.Contains(kind))
            return true;
        var soft = tables.BaseOf(kind);
        return soft != kind && kinds.Contains(soft);
    }

    private void CheckDepth()
    {
        if (openCount + guardDepth < NestingLimit)
            return;

        var view = Peek(0);
        sink.Problem(new ParseProblem(ProblemKind.NestingLimit, [], Event(view, view.Kind)));
        throw new NestingLimitException($"The parse nested past its limit of {NestingLimit}.");
    }

    // One step of work. The count is never given back: a trial that fails, a
    // guard that is asked again and a recovery that skips all pay like any
    // other step. Once the budget is spent every further step throws, so a
    // caller that catches the exception cannot go on with the parse.
    private void Charge()
    {
        if (WorkLimit <= 0 || work < WorkLimit)
        {
            work++;
            return;
        }

        if (!workLimitReported)
        {
            // The token the parser stands at, read whole: a trial that holds a
            // split must not make it a part.
            ref readonly var token = ref tokens.At(position);
            var found = new TokenEvent(Math.Min(position, tokens.Count - 1), -1, token.Kind, token.Kind, token.Start, token.Length, token.NewlineBefore);
            workLimitReported = true;
            sink.Problem(new ParseProblem(ProblemKind.WorkLimit, [], found));
        }

        throw new WorkLimitException($"The parse spent its work limit of {WorkLimit} steps.");
    }

    private bool workLimitReported;

    // Where the token the parser stands at begins.
    private int CurrentStart => Whole ? tokens.At(position).Start : Peek(0).Start;

    private void AddChild()
    {
        if (openCount == 0)
            rootChildren++;
        else
            open[openCount - 1].Children++;
    }

    private void Open(ushort kind, int start, int children)
    {
        if (openCount == open.Length)
            Array.Resize(ref open, openCount * 2);
        open[openCount++] = new OpenNode { Kind = kind, Start = start, Children = children, Id = nextNode++ };
    }

    private static TokenEvent Event(in View view, ushort accepted) =>
        new(view.Index, view.Part, view.Kind, accepted, view.Start, view.End - view.Start, view.NewlineBefore);

    private static ushort Raw(TToken kind) => Unsafe.BitCast<TToken, ushort>(kind);

    private static ushort Raw(TNode kind) => Unsafe.BitCast<TNode, ushort>(kind);

    private static ushort[] Raw(TToken[] kinds) => MemoryMarshal.Cast<TToken, ushort>(kinds.AsSpan()).ToArray();

    private static TToken AsToken(ushort kind) => Unsafe.BitCast<ushort, TToken>(kind);

    // A token as the parser reads it: whole, or one part of a composite, which
    // then carries the mapping that split it.
    private readonly record struct View(
        ushort Kind,
        int Index,
        int Part,
        int Start,
        int End,
        bool NewlineBefore,
        SplitMapping? Mapping);

    private sealed record RuleDiagnostic(int Code, string Message, bool Reject, TokenEvent First, int FailuresAtEntry);

    private struct OpenNode
    {
        public ushort Kind;
        public int Start;
        public int Children;
        public int Id;
        public RuleDiagnostic? Diagnostic;
    }
}
