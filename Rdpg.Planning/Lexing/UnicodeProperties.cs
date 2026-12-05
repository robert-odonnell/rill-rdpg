using System.Globalization;

namespace Rdpg.Planning.Lexing;

// The code-point properties `@property` names (RDPG-LEX-003(4)): the identifier
// properties ID_Start and ID_Continue of Unicode Standard Annex #31. The ranges are
// carried (UnicodeProperties.Data.g.cs), like the general categories, so the runtime
// hosting the generator never changes them. Derive renders them again: Unicode's own
// derivation (DerivedCoreProperties.txt) from the general category of every code point
// and the four PropList.txt lists below.
public static partial class UnicodeProperties
{
    // PropList.txt, Unicode 16.0. Pattern_Syntax and Pattern_White_Space are immutable;
    // Other_ID_Start and Other_ID_Continue keep identifiers stable across versions.
    internal static readonly (int Low, int High)[] OtherIdStart =
    [
        (0x1885, 0x1886), (0x2118, 0x2118), (0x212E, 0x212E), (0x309B, 0x309C),
    ];

    internal static readonly (int Low, int High)[] OtherIdContinue =
    [
        (0x00B7, 0x00B7), (0x0387, 0x0387), (0x1369, 0x1371), (0x19DA, 0x19DA),
        (0x200C, 0x200D), (0x30FB, 0x30FB), (0xFF65, 0xFF65),
    ];

    internal static readonly (int Low, int High)[] PatternSyntax =
    [
        (0x0021, 0x002F), (0x003A, 0x0040), (0x005B, 0x005E), (0x0060, 0x0060), (0x007B, 0x007E),
        (0x00A1, 0x00A7), (0x00A9, 0x00A9), (0x00AB, 0x00AC), (0x00AE, 0x00AE), (0x00B0, 0x00B1),
        (0x00B6, 0x00B6), (0x00BB, 0x00BB), (0x00BF, 0x00BF), (0x00D7, 0x00D7), (0x00F7, 0x00F7),
        (0x2010, 0x2027), (0x2030, 0x203E), (0x2041, 0x2053), (0x2055, 0x205E), (0x2190, 0x245F),
        (0x2500, 0x2775), (0x2794, 0x2BFF), (0x2E00, 0x2E7F), (0x3001, 0x3003), (0x3008, 0x3020),
        (0x3030, 0x3030), (0xFD3E, 0xFD3F), (0xFE45, 0xFE46),
    ];

    internal static readonly (int Low, int High)[] PatternWhiteSpace =
    [
        (0x0009, 0x000D), (0x0020, 0x0020), (0x0085, 0x0085), (0x200E, 0x200F), (0x2028, 0x2029),
    ];

    public const int MaxCodePoint = 0x10FFFF;

    // The code-point ranges of a property name; null for a name that is not one.
    public static IReadOnlyList<(int Low, int High)>? Named(string name) => name switch
    {
        "ID_Start" => IdStart,
        "ID_Continue" => IdContinue,
        _ => null,
    };

    // ID_Start: Lu, Ll, Lt, Lm, Lo, Nl and Other_ID_Start, less Pattern_Syntax and
    // Pattern_White_Space. ID_Continue: ID_Start, Mn, Mc, Nd, Pc and Other_ID_Continue,
    // less the same. `categoryOf` is the general category of a code point.
    public static (List<(int Low, int High)> Start, List<(int Low, int High)> Continue) Derive(Func<int, UnicodeCategory> categoryOf)
    {
        var start = new List<(int Low, int High)>();
        var @continue = new List<(int Low, int High)>();
        for (var codePoint = 0; codePoint <= MaxCodePoint; codePoint++)
        {
            if (codePoint is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            var excluded = In(PatternSyntax, codePoint) || In(PatternWhiteSpace, codePoint);
            var category = categoryOf(codePoint);
            var isStart = !excluded && (IsStartCategory(category) || In(OtherIdStart, codePoint));
            var isContinue = !excluded && (isStart || IsContinueCategory(category) || In(OtherIdContinue, codePoint));
            if (isStart)
            {
                Add(start, codePoint);
            }

            if (isContinue)
            {
                Add(@continue, codePoint);
            }
        }

        return (start, @continue);
    }

    private static bool IsStartCategory(UnicodeCategory category) => category is
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
        UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;

    private static bool IsContinueCategory(UnicodeCategory category) => category is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or
        UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;

    private static bool In((int Low, int High)[] ranges, int codePoint)
    {
        foreach (var (low, high) in ranges)
        {
            if (codePoint >= low && codePoint <= high)
            {
                return true;
            }
        }

        return false;
    }

    private static void Add(List<(int Low, int High)> ranges, int codePoint)
    {
        if (ranges.Count > 0 && ranges[^1].High == codePoint - 1)
        {
            ranges[^1] = (ranges[^1].Low, codePoint);
        }
        else
        {
            ranges.Add((codePoint, codePoint));
        }
    }

    // One code point of `ranges` as UTF-16: the code units of the Basic Multilingual
    // Plane's code points, and a surrogate pair for each supplementary one, grouped as
    // high surrogates that share their set of low surrogates.
    public static (CodeUnitSet Single, IReadOnlyList<(CodeUnitSet High, CodeUnitSet Low)> Pairs) AsCodeUnits(IEnumerable<(int Low, int High)> ranges)
    {
        var single = new List<(int Low, int High)>();
        var lowsByHigh = new SortedDictionary<int, List<(int Low, int High)>>();
        foreach (var (low, high) in ranges)
        {
            if (low <= CodeUnitSet.MaxCodeUnit)
            {
                single.Add((low, Math.Min(high, CodeUnitSet.MaxCodeUnit)));
            }

            for (var from = Math.Max(low, 0x10000); from <= high;)
            {
                var highSurrogate = 0xD800 + ((from - 0x10000) >> 10);
                var lastInBlock = 0x10000 + ((highSurrogate - 0xD800 + 1) << 10) - 1;
                var to = Math.Min(high, lastInBlock);
                if (!lowsByHigh.TryGetValue(highSurrogate, out var lows))
                {
                    lowsByHigh[highSurrogate] = lows = [];
                }

                lows.Add((0xDC00 + ((from - 0x10000) & 0x3FF), 0xDC00 + ((to - 0x10000) & 0x3FF)));
                from = to + 1;
            }
        }

        // Surrogates are never code points of their own.
        var bmp = CodeUnitSet.FromRanges(single).Except(CodeUnitSet.Range(0xD800, 0xDFFF));
        var groups = new List<(List<(int Low, int High)> Highs, CodeUnitSet Low)>();
        foreach (var (highSurrogate, lows) in lowsByHigh)
        {
            var lowSet = CodeUnitSet.FromRanges(lows);
            var group = groups.FindIndex(existing => existing.Low.Equals(lowSet));
            if (group < 0)
            {
                groups.Add(([(highSurrogate, highSurrogate)], lowSet));
            }
            else
            {
                groups[group].Highs.Add((highSurrogate, highSurrogate));
            }
        }

        return (bmp, [.. groups.Select(group => (CodeUnitSet.FromRanges(group.Highs), group.Low))]);
    }
}
