namespace Rdpg.Core.Text;

public readonly record struct SourceSpan(int Start, int Length)
{
    public static SourceSpan Empty => new(0, 0);
    public int End => Start + Length;
    public ReadOnlySpan<char> Slice(ReadOnlySpan<char> src) => src.Slice(Start, Length);
    public override string ToString() => $"[{Start}..{End})";
}

public readonly record struct SourceRange(int Start, int Count)
{
    public int End => Start + Count;
    public bool IsEmpty => Count == 0;
    public static SourceRange Empty => new(0, 0);
}

public readonly ref struct RangeBuilder<T>(List<T> list)
{
    private readonly int start = list.Count;
    public void Add(in T value) => list.Add(value);
    public SourceRange Finish() => new(start, list.Count - start);
}

public static class RangeUtil
{
    public static IEnumerable<T> Slice<T>(this List<T> list, SourceRange r)
    {
        for (var i = 0; i < r.Count; i++)
        {
            yield return list[r.Start + i];
        }
    }

    public static IEnumerable<T> Slice<T>(this IReadOnlyList<T> list, SourceRange r)
    {
        for (var i = 0; i < r.Count; i++)
        {
            yield return list[r.Start + i];
        }
    }
}

