using System.Globalization;

namespace Rdpg.Planning.Lexing;

// The general categories `@unicode` names (RDPG-LEX-003(1)), and the
// category of each code unit, from the table rdpg carries (RDPG-LEX-003(2)).
public static partial class UnicodeCategories
{
    private static readonly Dictionary<string, UnicodeCategory> ByName = new(StringComparer.Ordinal)
    {
        ["Lu"] = UnicodeCategory.UppercaseLetter,
        ["Ll"] = UnicodeCategory.LowercaseLetter,
        ["Lt"] = UnicodeCategory.TitlecaseLetter,
        ["Lm"] = UnicodeCategory.ModifierLetter,
        ["Lo"] = UnicodeCategory.OtherLetter,
        ["Mn"] = UnicodeCategory.NonSpacingMark,
        ["Mc"] = UnicodeCategory.SpacingCombiningMark,
        ["Me"] = UnicodeCategory.EnclosingMark,
        ["Nd"] = UnicodeCategory.DecimalDigitNumber,
        ["Nl"] = UnicodeCategory.LetterNumber,
        ["No"] = UnicodeCategory.OtherNumber,
        ["Pc"] = UnicodeCategory.ConnectorPunctuation,
        ["Pd"] = UnicodeCategory.DashPunctuation,
        ["Ps"] = UnicodeCategory.OpenPunctuation,
        ["Pe"] = UnicodeCategory.ClosePunctuation,
        ["Pi"] = UnicodeCategory.InitialQuotePunctuation,
        ["Pf"] = UnicodeCategory.FinalQuotePunctuation,
        ["Po"] = UnicodeCategory.OtherPunctuation,
        ["Sm"] = UnicodeCategory.MathSymbol,
        ["Sc"] = UnicodeCategory.CurrencySymbol,
        ["Sk"] = UnicodeCategory.ModifierSymbol,
        ["So"] = UnicodeCategory.OtherSymbol,
        ["Zs"] = UnicodeCategory.SpaceSeparator,
        ["Zl"] = UnicodeCategory.LineSeparator,
        ["Zp"] = UnicodeCategory.ParagraphSeparator,
        ["Cc"] = UnicodeCategory.Control,
        ["Cf"] = UnicodeCategory.Format,
        ["Cs"] = UnicodeCategory.Surrogate,
        ["Co"] = UnicodeCategory.PrivateUse,
        ["Cn"] = UnicodeCategory.OtherNotAssigned,
    };

    // The categories a name stands for: a two-letter name is one category, a
    // one-letter name every category that begins with it; null for neither.
    public static IReadOnlyList<UnicodeCategory>? Named(string name)
    {
        if (name.Length == 2)
        {
            return ByName.TryGetValue(name, out var category) ? [category] : null;
        }

        if (name.Length == 1)
        {
            var all = ByName.Where(entry => entry.Key[0] == name[0]).Select(entry => entry.Value).ToList();
            return all.Count > 0 ? all : null;
        }

        return null;
    }

    // The category of a UTF-16 code unit, from the carried table rather than
    // the runtime that happens to host the generator.
    public static UnicodeCategory Of(int codeUnit)
    {
        var low = 0;
        var high = RunStarts.Length - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (RunStarts[mid] <= codeUnit)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return (UnicodeCategory)RunCategories[low];
    }
}
