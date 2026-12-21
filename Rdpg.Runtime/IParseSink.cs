namespace Rdpg.Runtime;

// A token as the parser saw it: a physical token, or one part of a composite a
// split presented in parts (RDPG-RECOVERY-012). `Part` is -1 for a whole
// token. `Accepted` is the kind the parser took it as, which differs from
// `Kind` when a soft token stood in for its base.
public readonly record struct TokenEvent(
    int Index,
    int Part,
    ushort Kind,
    ushort Accepted,
    int Start,
    int Length,
    bool NewlineBefore)
{
    public int End => Start + Length;

    public bool IsPart => Part >= 0;
}

public enum ProblemKind : byte
{
    // Expect found another token.
    ExpectedToken,

    // A decision found no production that applies.
    NoAlternative,

    // The parse nested past its limit and stopped (RDPG-RECOVERY-017).
    NestingLimit,

    // The parse spent its work budget and stopped (RDPG-RECOVERY-020).
    WorkLimit,

    // The grammar explicitly rejects this matched form.
    Rejected
}

// A parse failure as data. The host words it unless a rule supplies a diagnostic.
// Found is the first token of a rejected form, otherwise the unexpected token.
public readonly record struct ParseProblem(ProblemKind Kind, ushort[] Expected, TokenEvent Found)
{
    public int Code { get; init; }
    public string? Message { get; init; }
    public int Start => Found.Start;
    public int Length { get; init; } = Found.Length;
}

public enum MissingKind : byte
{
    Token,
    Production
}

public enum SkipKind : byte
{
    // Skipped by a rule's recovery.
    Recovery,

    // Skipped because the parser had not moved since its checkpoint.
    Progress,

    // Input left after the start rule, skipped to reach EndOfInput.
    TrailingInput
}

// Where a parse goes, event by event, as the parser decides each one
// (RDPG-RECOVERY-015). Kinds are the generated enums' numbers.
public interface IParseSink
{
    void StartNode(ushort kind, int start);

    // Opens a node that takes the open node's children from `firstChild` on;
    // an operator that binds wraps the operand already built this way.
    void StartNodeAt(int firstChild, ushort kind, int start);

    void FinishNode(int endOffset);

    void Token(in TokenEvent token);

    // Tokens one recovery skips together share a run number.
    void Skipped(in TokenEvent token, int run, SkipKind kind);

    void Missing(MissingKind kind, ushort[] expected, int position);

    void Problem(in ParseProblem problem);
}

// Thrown when a parse reaches its nesting limit, after the sink has received
// the NestingLimit problem.
public sealed class NestingLimitException : Exception
{
    public NestingLimitException()
        : base("The parser's nesting limit was reached.")
    {
    }

    public NestingLimitException(string message)
        : base(message)
    {
    }

    public NestingLimitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

// Thrown when a parse has spent its work budget, after the sink has received
// the WorkLimit problem (RDPG-RECOVERY-020). It is a refusal to go on, not a
// verdict on the input: the parse it ends has no result.
public sealed class WorkLimitException : Exception
{
    public WorkLimitException()
        : base("The parser's work limit was reached.")
    {
    }

    public WorkLimitException(string message)
        : base(message)
    {
    }

    public WorkLimitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public static class ParseLimits
{
    // The default work limit for a buffer of `tokenCount` tokens
    // (RDPG-RECOVERY-020(3)): a million steps and 256 more for each token.
    // Work grows with the tokens, a few steps for each, as measured over large
    // TypeScript corpora.
    public static long WorkFor(int tokenCount) => 1_000_000 + 256L * Math.Max(0, tokenCount);
}
