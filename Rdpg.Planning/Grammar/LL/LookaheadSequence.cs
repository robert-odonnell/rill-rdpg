namespace Rdpg.Planning.Grammar.LL;

// A lookahead string of at most k tokens. A string shorter than k is either
// closed, meaning it is a whole derivation so input ends right after it, or
// open, meaning an opaque rule (a Pratt target, which exposes only its @first
// tokens) continues it with tokens the analysis cannot see.
public readonly struct LookaheadSequence : IEquatable<LookaheadSequence>
{
    private readonly int[] tokens;

    private LookaheadSequence(int[] tokens, bool open)
    {
        this.tokens = tokens;
        Open = open;
    }

    public static LookaheadSequence Empty { get; } = new([], open: false);

    public static LookaheadSequence OpenEmpty { get; } = new([], open: true);

    public bool Open { get; }

    public int Length => tokens.Length;

    public int this[int index] => tokens[index];

    public ReadOnlySpan<int> Tokens => tokens;

    public static LookaheadSequence Token(int token, bool open, int k) => new([token], open && k > 1);

    // Nothing appended can change the first k tokens of a saturated string.
    public bool IsSaturated(int k) => Open || tokens.Length >= k;

    // The same string beginning with another token instead.
    public LookaheadSequence WithFirst(int token)
    {
        var replaced = (int[])tokens.Clone();
        replaced[0] = token;
        return new(replaced, Open);
    }

    public LookaheadSequence Concat(LookaheadSequence next, int k)
    {
        if (IsSaturated(k) || next.Length == 0 && !next.Open)
        {
            return this;
        }

        var joined = tokens.Length + next.Length;
        var combined = new int[Math.Min(k, joined)];
        tokens.CopyTo(combined, 0);
        next.tokens.AsSpan(0, combined.Length - tokens.Length).CopyTo(combined.AsSpan(tokens.Length));
        return new(combined, next.Open && joined < k);
    }

    public bool Equals(LookaheadSequence other) =>
        Open == other.Open && tokens.AsSpan().SequenceEqual(other.tokens);

    public override bool Equals(object? obj) => obj is LookaheadSequence other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Open);
        foreach (var token in tokens)
        {
            hash.Add(token);
        }

        return hash.ToHashCode();
    }
}
