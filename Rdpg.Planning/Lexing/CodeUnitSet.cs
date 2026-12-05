namespace Rdpg.Planning.Lexing;

// A set of UTF-16 code units, as sorted, disjoint, non-adjacent inclusive
// ranges.
public sealed class CodeUnitSet : IEquatable<CodeUnitSet>
{
    public const int MaxCodeUnit = 0xFFFF;

    private readonly (int Low, int High)[] ranges;

    private CodeUnitSet((int Low, int High)[] ranges) => this.ranges = ranges;

    public static CodeUnitSet Empty { get; } = new([]);

    public static CodeUnitSet All { get; } = new([(0, MaxCodeUnit)]);

    public IReadOnlyList<(int Low, int High)> Ranges => ranges;

    public bool IsEmpty => ranges.Length == 0;

    public static CodeUnitSet Of(char codeUnit) => new([(codeUnit, codeUnit)]);

    public static CodeUnitSet Range(int low, int high) => low > high ? Empty : new([(low, high)]);

    // Builds a set from ranges in any order, overlapping or not.
    public static CodeUnitSet FromRanges(IEnumerable<(int Low, int High)> ranges)
    {
        var sorted = ranges.Where(range => range.Low <= range.High).OrderBy(range => range.Low).ToList();
        var merged = new List<(int Low, int High)>();
        foreach (var range in sorted)
        {
            if (merged.Count > 0 && range.Low <= merged[^1].High + 1)
            {
                merged[^1] = (merged[^1].Low, Math.Max(merged[^1].High, range.High));
            }
            else
            {
                merged.Add(range);
            }
        }

        return new([.. merged]);
    }

    public bool Contains(int codeUnit)
    {
        var low = 0;
        var high = ranges.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (codeUnit < ranges[middle].Low)
            {
                high = middle - 1;
            }
            else if (codeUnit > ranges[middle].High)
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    public CodeUnitSet Union(CodeUnitSet other) => FromRanges(ranges.Concat(other.ranges));

    public CodeUnitSet Complement()
    {
        var result = new List<(int Low, int High)>();
        var next = 0;
        foreach (var (low, high) in ranges)
        {
            if (low > next)
            {
                result.Add((next, low - 1));
            }

            next = high + 1;
        }

        if (next <= MaxCodeUnit)
        {
            result.Add((next, MaxCodeUnit));
        }

        return new([.. result]);
    }

    public CodeUnitSet Intersect(CodeUnitSet other) => Complement().Union(other.Complement()).Complement();

    public CodeUnitSet Except(CodeUnitSet other) => Intersect(other.Complement());

    public bool Equals(CodeUnitSet? other) => other is not null && ranges.AsSpan().SequenceEqual(other.ranges);

    public override bool Equals(object? obj) => Equals(obj as CodeUnitSet);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var range in ranges)
        {
            hash.Add(range);
        }

        return hash.ToHashCode();
    }
}
