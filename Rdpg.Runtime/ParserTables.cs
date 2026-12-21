namespace Rdpg.Runtime;

// A token that is also its base token wherever the grammar expects the base
// (RDPG-GRAMMAR-004(3)).
public readonly record struct SoftToken(ushort Token, ushort Base);

// While `Mode` is in force, a `Composite` token reads as `Parts`, whose widths
// sum to the composite's length (RDPG-RECOVERY-012).
public sealed record SplitMapping(ushort Mode, ushort Composite, ushort[] Parts, int[] PartWidths);

// What a guard's answer is kept under (RDPG-RECOVERY-021). `WasSealedAt` rides
// along and is no part of the key. `Floor` is how tightly an operand that begins
// where the guard is asked is bound, which an `@attach` rule's guard reads
// (RDPG-ANALYSIS-021(4)); with no such operand it is int.MinValue.
public readonly struct GuardMemoKey(int plan, int token, int part, int partMode, int splitMode, long limit, int wasSealedAt, int floor = int.MinValue)
    : IEquatable<GuardMemoKey>
{
    private readonly int plan = plan;
    private readonly int token = token;
    private readonly int part = part;
    private readonly int partMode = partMode;
    private readonly int splitMode = splitMode;
    private readonly long limit = limit;
    private readonly int floor = floor;

    internal int WasSealedAt { get; } = wasSealedAt;

    // The trial's open operand when the guard was asked, restored after it, as
    // WasSealedAt is: no part of the key.
    internal long WasOperandAt { get; init; }

    internal int WasOperandFloor { get; init; }

    public bool Equals(GuardMemoKey other) =>
        plan == other.plan && token == other.token && part == other.part &&
        partMode == other.partMode && splitMode == other.splitMode && limit == other.limit &&
        floor == other.floor;

    public override bool Equals(object? obj) => obj is GuardMemoKey other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = plan;
            hash = (hash * 397) ^ token;
            hash = (hash * 397) ^ part;
            hash = (hash * 397) ^ partMode;
            hash = (hash * 397) ^ splitMode;
            hash = (hash * 397) ^ limit.GetHashCode();
            hash = (hash * 397) ^ floor;
            return hash;
        }
    }

    public static bool operator ==(GuardMemoKey left, GuardMemoKey right) => left.Equals(right);

    public static bool operator !=(GuardMemoKey left, GuardMemoKey right) => !left.Equals(right);
}

// The grammar facts a generated parser hands the runtime (RDPG-CONTRACT-009(5)).
// Built only through a contract version such as ContractV1.
public sealed class ParserTables
{
    private readonly ushort[] softBase;
    private readonly Dictionary<int, SplitMapping> splitByModeAndComposite = [];
    private readonly Dictionary<ushort, SplitMapping> firstSplitByComposite = [];
    private readonly HashSet<ushort> splitModes = [];

    internal ParserTables(ushort endOfInput, int tokenCount, SoftToken[] softTokens, SplitMapping[] splits)
    {
        ArgumentNullException.ThrowIfNull(softTokens);
        ArgumentNullException.ThrowIfNull(splits);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tokenCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(endOfInput, tokenCount);

        EndOfInput = endOfInput;
        softBase = new ushort[tokenCount];
        for (var kind = 0; kind < tokenCount; kind++)
            softBase[kind] = (ushort)kind;
        foreach (var soft in softTokens)
        {
            if (soft.Token >= tokenCount || soft.Base >= tokenCount || soft.Token == soft.Base)
                throw new ArgumentException($"Soft token {soft.Token} of {soft.Base} is invalid.", nameof(softTokens));
            softBase[soft.Token] = soft.Base;
        }

        foreach (var split in splits)
        {
            if (split.Parts.Length < 2 ||
                split.Parts.Length != split.PartWidths.Length ||
                split.PartWidths.Any(static width => width <= 0))
            {
                throw new ArgumentException($"The split mapping of token {split.Composite} is invalid.", nameof(splits));
            }

            if (!splitByModeAndComposite.TryAdd(Key(split.Mode, split.Composite), split))
                throw new ArgumentException($"Token {split.Composite} is split twice in mode {split.Mode}.", nameof(splits));
            firstSplitByComposite.TryAdd(split.Composite, split);
            splitModes.Add(split.Mode);
        }
    }

    public ushort EndOfInput { get; }

    public int TokenCount => softBase.Length;

    // The token a kind stands in for: its base when it is a soft token,
    // otherwise itself.
    public ushort BaseOf(ushort kind) => kind < softBase.Length ? softBase[kind] : kind;

    internal bool HasSplitMode(ushort mode) => splitModes.Contains(mode);

    internal SplitMapping? SplitOf(ushort mode, ushort composite) =>
        splitByModeAndComposite.GetValueOrDefault(Key(mode, composite));

    // The mapping that split a composite a cursor is already inside of, when
    // the split in force does not declare it: the first mapping that does.
    internal SplitMapping? AnySplitOf(ushort composite) =>
        firstSplitByComposite.GetValueOrDefault(composite);

    private static int Key(ushort mode, ushort composite) => (mode << 16) | composite;
}

// Version 1 of the contract between generated parsers and this runtime
// (RDPG-CONTRACT-009(4)). A generated file builds its tables through it, so a
// file generated for another contract fails to compile.
public static class ContractV1
{
    public static ParserTables Tables(
        ushort endOfInput,
        int tokenCount,
        SoftToken[] softTokens,
        SplitMapping[] splits) =>
        new(endOfInput, tokenCount, softTokens, splits);

    // The tables of a generated lexer (RDPG-LEX-016(2)).
    public static LexerTables Lexer(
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
        ushort[]? newlineClasses) =>
        new(endOfInput, error, tokenCount, asciiClasses, ranges, classCount, transitions,
            acceptOffsets, accepts, alternatives, modes, aheadSets, afterSets, newlineClasses);
}
