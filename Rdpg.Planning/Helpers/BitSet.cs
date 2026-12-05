namespace Rdpg.Planning.Helpers;

public sealed class BitSet(int bitCount)
{
    public static readonly BitSet Empty = new BitSet(0).AsReadOnly();

    private readonly ulong[] words = new ulong[bitCount + 63 >> 6];
    private bool readOnly;
    public ReadOnlySpan<ulong> Words => words;

    public BitSet Clone()
    {
        var copy = new BitSet(words.Length * 64);
        Array.Copy(words, copy.words, words.Length);
        return copy;
    }

    // RDPG-ANALYSIS-012: a published LL set cannot be changed by its producer or consumer.
    internal BitSet AsReadOnly()
    {
        if (readOnly)
            return this;
        var copy = Clone();
        copy.readOnly = true;
        return copy;
    }

    private void ThrowIfReadOnly()
    {
        if (readOnly)
            throw new InvalidOperationException("Cannot change a published LL set.");
    }

    public bool Add(int bit)
    {
        ThrowIfReadOnly();
        var w = bit >> 6;
        var mask = 1UL << (bit & 63);
        var before = Words[w];
        words[w] = before | mask;
        return before != Words[w];
    }

    public bool UnionWith(BitSet other)
    {
        ThrowIfReadOnly();
        var changed = false;
        for (var i = 0; i < Words.Length; i++)
        {
            var before = Words[i];
            var after = before | other.Words[i];
            words[i] = after;
            changed |= before != after;
        }
        return changed;
    }

    public bool Contains(int bit) => bit >= 0 && (Words[bit >> 6] & 1UL << (bit & 63)) != 0;
}