namespace Rdpg.Emit.CSharp;

public static class CSharpNaming
{
    private static readonly HashSet<string> Keywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while", "record", "required", "init", "file", "scoped"
    ];

    // A C# string literal of `value`: printable ASCII as itself, every other
    // code unit as a \u escape.
    public static string StringLiteral(string value)
    {
        var sb = new StringBuilder(value.Length + 2).Append('"');
        foreach (var unit in value)
        {
            if (unit is '\\' or '"')
            {
                sb.Append('\\').Append(unit);
            }
            else if (unit is >= ' ' and <= '~')
            {
                sb.Append(unit);
            }
            else
            {
                sb.Append("\\u").Append(((int)unit).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return sb.Append('"').ToString();
    }

    public static string SanitizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Unknown";
        }

        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        }

        if (sb.Length == 0)
        {
            sb.Append("Unknown");
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        var sanitized = sb.ToString();
        if (Keywords.Contains(sanitized))
        {
            sanitized = "_" + sanitized;
        }

        return sanitized;
    }

}
