namespace Rdpg.Runtime;

// The conditions an alternative carries beyond its sets (RDPG-LEX-011).
[Flags]
public enum LexConditions : byte
{
    None = 0,
    // @ahead(!C) rather than @ahead(C).
    NotAhead = 1,
    // @after(!Set) rather than @after(Set).
    NotAfter = 2,
    DepthZero = 4,
    Bof = 8,
}

// One alternative a lexer state can accept. Keywords, Ahead, and After are -1
// when absent; Error is 0 for none. Kind is unused for trivia.
public readonly record struct LexAlternative(
    ushort Kind,
    ushort Error,
    short Keywords,
    short Ahead,
    short After,
    LexConditions Conditions,
    ushort[]? Actions)
{
    public ushort Validation { get; init; }
}

// A mode's trivia and token start states, 0 when it has none, and the error
// end of input reports while a frame of the mode is open, 0 for none.
public readonly record struct LexMode(ushort Trivia, ushort Tokens, ushort EofError);

// The encoding of actions (RDPG-LEX-009): any other value pushes that mode.
public static class LexActions
{
    public const ushort Pop = 0xFFFF;
    public const ushort Open = 0xFFFE;
    public const ushort Close = 0xFFFD;
}

// Generated error codes or host validator codes and the text each covers
// (RDPG-LEX-014(4)). A host without a validator cannot certify the token.
public readonly record struct LexError(ushort Code, int Start, int Length)
{
    public bool RequiresValidator { get; init; }
}

// The tables a generated lexer hands the runtime (RDPG-LEX-016(3)). Built only
// through a contract version such as ContractV1.
public sealed class LexerTables
{
    // The error an unmatched code point carries (RDPG-LEX-012(3)).
    public const ushort InvalidCharacter = 1;

    private readonly ushort[] asciiClasses;
    private readonly ushort[] rangeLows;
    private readonly ushort[] rangeHighs;
    private readonly ushort[] rangeClasses;
    private readonly bool[][] aheadSets;
    private readonly bool[][] afterSets;
    private readonly bool[]? newlineClasses;

    internal LexerTables(
        ushort endOfInput,
        ushort error,
        int tokenCount,
        ushort[] asciiClasses,
        ushort[] ranges,
        int classCount,
        ushort[] transitions,
        ushort[] acceptOffsets,
        ushort[] accepts,
        LexAlternative[] alternatives,
        LexMode[] modes,
        ushort[][] aheadSets,
        ushort[][] afterSets,
        ushort[]? newlineClasses)
    {
        ArgumentNullException.ThrowIfNull(asciiClasses);
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(acceptOffsets);
        ArgumentNullException.ThrowIfNull(accepts);
        ArgumentNullException.ThrowIfNull(alternatives);
        ArgumentNullException.ThrowIfNull(modes);
        ArgumentNullException.ThrowIfNull(aheadSets);
        ArgumentNullException.ThrowIfNull(afterSets);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(classCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(endOfInput, tokenCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(error, tokenCount);
        if (asciiClasses.Length != 128 || asciiClasses.Any(classId => classId >= classCount))
            throw new ArgumentException("The ASCII class table must map all 128 ASCII code units to classes.", nameof(asciiClasses));
        if (ranges.Length % 3 != 0)
            throw new ArgumentException("Class ranges come in (low, high, class) triples.", nameof(ranges));
        if (transitions.Length == 0 || transitions.Length % classCount != 0)
            throw new ArgumentException("The transition table must hold one row of classes per state.", nameof(transitions));

        StateCount = transitions.Length / classCount;
        if (!AllBelow(transitions, StateCount))
            throw new ArgumentException("A transition names a state the table does not have.", nameof(transitions));
        if (acceptOffsets.Length != StateCount + 1 || acceptOffsets[^1] != accepts.Length)
            throw new ArgumentException("Accept offsets must bound every state's accept list.", nameof(acceptOffsets));
        if (accepts.Any(alternative => alternative >= alternatives.Length))
            throw new ArgumentException("An accept list names an alternative the table does not have.", nameof(accepts));
        if (modes.Length == 0 || modes.Any(mode => mode.Trivia >= StateCount || mode.Tokens >= StateCount))
            throw new ArgumentException("Every mode must start in a state of the table.", nameof(modes));
        foreach (var alternative in alternatives)
        {
            if (alternative.Kind >= tokenCount ||
                alternative.Ahead >= aheadSets.Length ||
                alternative.After >= afterSets.Length ||
                alternative.Actions?.Any(action => action < LexActions.Close && action >= modes.Length) == true)
            {
                throw new ArgumentException("An alternative names a token, set, or mode the tables do not have.", nameof(alternatives));
            }
        }

        EndOfInput = endOfInput;
        Error = error;
        TokenCount = tokenCount;
        ClassCount = classCount;
        Transitions = transitions;
        AcceptOffsets = acceptOffsets;
        Accepts = accepts;
        Alternatives = alternatives;
        Modes = modes;
        this.asciiClasses = asciiClasses;
        rangeLows = new ushort[ranges.Length / 3];
        rangeHighs = new ushort[ranges.Length / 3];
        rangeClasses = new ushort[ranges.Length / 3];
        for (var index = 0; index < rangeLows.Length; index++)
        {
            rangeLows[index] = ranges[3 * index];
            rangeHighs[index] = ranges[3 * index + 1];
            rangeClasses[index] = ranges[3 * index + 2];
        }

        // A state whose first accepted alternative has no condition wins with
        // it outright; only the others need their conditions evaluated.
        StateWinners = new int[StateCount];
        for (var state = 0; state < StateCount; state++)
        {
            StateWinners[state] = acceptOffsets[state] == acceptOffsets[state + 1]
                ? NotAccepting
                : Unconditional(alternatives[accepts[acceptOffsets[state]]])
                    ? accepts[acceptOffsets[state]]
                    : Conditional;
        }

        this.aheadSets = [.. aheadSets.Select(set => Membership(set, classCount))];
        this.afterSets = [.. afterSets.Select(set => Membership(set, tokenCount))];
        this.newlineClasses = newlineClasses is null ? null : Membership(newlineClasses, classCount);
    }

    public ushort EndOfInput { get; }

    public ushort Error { get; }

    public int TokenCount { get; }

    public int ClassCount { get; }

    public int StateCount { get; }

    internal ushort[] Transitions { get; }

    internal ushort[] AcceptOffsets { get; }

    internal ushort[] Accepts { get; }

    internal LexAlternative[] Alternatives { get; }

    internal LexMode[] Modes { get; }

    internal const int NotAccepting = -1;
    internal const int Conditional = -2;

    // Per state: the alternative it accepts unconditionally first, or
    // NotAccepting, or Conditional when its first alternative has conditions.
    internal int[] StateWinners { get; }

    internal ushort[] AsciiClasses => asciiClasses;

    internal bool HasNewline => newlineClasses is not null;

    public int ClassOf(char codeUnit) =>
        codeUnit < 128 ? asciiClasses[codeUnit] : ClassAbove(codeUnit);

    internal int ClassAbove(char codeUnit)
    {
        var low = 0;
        var high = rangeLows.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) >> 1;
            if (codeUnit < rangeLows[middle])
                high = middle - 1;
            else if (codeUnit > rangeHighs[middle])
                low = middle + 1;
            else
                return rangeClasses[middle];
        }

        return 0;
    }

    internal bool InAhead(short set, char codeUnit) => aheadSets[set][ClassOf(codeUnit)];

    internal bool InAfter(short set, int kind) => afterSets[set][kind];

    internal bool IsNewline(char codeUnit) => newlineClasses![ClassOf(codeUnit)];

    private static bool Unconditional(in LexAlternative alternative) =>
        alternative.Ahead < 0 &&
        alternative.After < 0 &&
        (alternative.Conditions & (LexConditions.DepthZero | LexConditions.Bof)) == 0;

    // The transition table is by far the largest, and every process checks it once.
    private static bool AllBelow(ushort[] values, int limit)
    {
#if NET
        return limit > ushort.MaxValue || !values.AsSpan().ContainsAnyInRange((ushort)limit, ushort.MaxValue);
#else
        foreach (var value in values)
        {
            if (value >= limit)
                return false;
        }

        return true;
#endif
    }

    private static bool[] Membership(ushort[] members, int size)
    {
        var membership = new bool[size];
        foreach (var member in members)
        {
            if (member >= size)
                throw new ArgumentException($"Set member {member} is out of range.", nameof(members));
            membership[member] = true;
        }

        return membership;
    }
}
