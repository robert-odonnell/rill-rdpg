namespace Rdpg.Runtime;

// One physical token as a lexer produced it (RDPG-RECOVERY-011). `Error` is a
// lexical error code, zero when the token is well formed.
public readonly record struct LexToken(
    ushort Kind,
    int Start,
    int Length,
    bool NewlineBefore = false,
    ushort Error = 0)
{
    public int End => Start + Length;
}

// The physical tokens a parser reads, ending in exactly one EndOfInput. Reads
// at or past the end read that last token, so lookahead never runs out.
public sealed class TokenBuffer
{
    private readonly LexToken[] tokens;

    public TokenBuffer(ReadOnlySpan<LexToken> tokens, ushort endOfInput)
    {
        if (tokens.IsEmpty || tokens[^1].Kind != endOfInput)
            throw new ArgumentException("A token buffer must end with its EndOfInput token.", nameof(tokens));
        for (var index = 0; index < tokens.Length - 1; index++)
        {
            if (tokens[index].Kind == endOfInput)
                throw new ArgumentException("Only the last token of a buffer may be EndOfInput.", nameof(tokens));
        }

        this.tokens = tokens.ToArray();
        EndOfInput = endOfInput;
    }

    public ushort EndOfInput { get; }

    public int Count => tokens.Length;

    public LexToken this[int index] => tokens[index];

    internal ref readonly LexToken At(int index) =>
        ref tokens[(uint)index < (uint)tokens.Length ? index : index < 0 ? 0 : tokens.Length - 1];
}
