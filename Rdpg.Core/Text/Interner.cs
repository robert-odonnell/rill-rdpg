namespace Rdpg.Core.Text;

public interface IInterner
{
    int Intern(ReadOnlySpan<char> text);
    string Get(int id);
}

public static class InternerExtensions
{
    public static IEnumerable<string> Get(this IInterner interner, IEnumerable<int> ids) => ids.Select(interner.Get);
}

public sealed class StringInterner : IInterner
{
    private readonly List<string?> pool = [null];

    public int Intern(ReadOnlySpan<char> span)
    {
        if (span == "EndOfFile")
        {
            return 0;
        }

        var s = span.ToString();
        for (var i = 0; i < pool.Count; i++)
        {
            if (s.Equals(pool[i], StringComparison.Ordinal))
            {
                return i;
            }
        }
        var index = pool.Count;
        pool.Add(s);
        return index;
    }

    public string Get(int index)
    {
        return pool[index] ?? "";
    }
}
