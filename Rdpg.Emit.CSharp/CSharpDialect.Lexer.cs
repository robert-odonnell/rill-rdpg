using Rdpg.Core.Emit;

namespace Rdpg.Emit.CSharp;

// The generated lexer: its error enum and a class that hands its tables to
// Rdpg.Runtime.Lexer (RDPG-LEX-016).
internal sealed partial class CSharpDialect
{
    private string LexerErrorEnum => options.Lexer!.Name + "Error";

    public void EmitLexerErrorDeclarations()
    {
        if (lexer is null)
        {
            return;
        }

        WriteLine($"{Accessibility(options.Lexer!)} enum {LexerErrorEnum} : ushort");
        WriteLine("{");
        using (Indent())
        {
            WriteLine("None = 0,");
            for (var index = 0; index < lexer.ErrorCodes.Count; index++)
            {
                WriteLine($"{CSharpNaming.SanitizeName(lexer.ErrorCodes[index])} = {index + 1},");
            }
        }

        WriteLine("}");
        WriteLine();
    }

    public void EmitLexerClass()
    {
        if (lexer is null)
        {
            return;
        }

        // The consumer's declaration carries the modifiers. The base is
        // qualified so a consumer class named Lexer compiles.
        WriteLine($"partial class {options.Lexer!.Name} : global::Rdpg.Runtime.Lexer");
        WriteLine("{");
        using (Indent())
        {
            EmitLexerTables(lexer);
            WriteLine();
            WriteLine($"public {options.Lexer.Name}(global::System.ReadOnlyMemory<char> text)");
            using (Indent())
            {
                WriteLine(": base(text, Tables)");
            }

            WriteLine("{");
            WriteLine("}");
            if (lexer.KeywordSets.Count > 0)
            {
                WriteLine();
                EmitKeywordLookup(lexer);
            }
        }

        WriteLine("}");
    }

    private void EmitLexerTables(EmitLexer tables)
    {
        var endOfInput = DeclaresEndOfInput ? TokenEnumRef(tokens.First(token => token.KindName == EndOfInputName).Id) : $"{TokenEnum}.{EndOfInputName}";
        var tokenCount = tokens.Count + (DeclaresEndOfInput ? 0 : 1);
        WriteLine("public static readonly LexerTables Tables = ContractV1.Lexer(");
        using (Indent())
        {
            WriteLine($"endOfInput: (ushort){endOfInput},");
            WriteLine($"error: {RawToken(tables.ErrorTokenId)},");
            WriteLine($"tokenCount: {tokenCount},");
            WriteLine("asciiClasses:");
            WriteNumbers(tables.AsciiClasses, 16);
            WriteLine("ranges:");
            WriteLine("[");
            using (Indent())
            {
                for (var start = 0; start < tables.Ranges.Count; start += 4)
                {
                    WriteLine(string.Join(" ", tables.Ranges.Skip(start).Take(4).Select(range => $"0x{range.Low:X4}, 0x{range.High:X4}, {range.Class},")));
                }
            }

            WriteLine("],");
            WriteLine($"classCount: {tables.ClassCount},");
            WriteLine("transitions:");
            WriteNumbers(tables.Transitions, tables.ClassCount);
            WriteLine("acceptOffsets:");
            WriteNumbers(tables.AcceptOffsets, 16);
            WriteLine("accepts:");
            WriteNumbers(tables.Accepts, 16);
            WriteLine("alternatives:");
            WriteLine("[");
            using (Indent())
            {
                foreach (var alternative in tables.Alternatives)
                {
                    WriteLine(LexAlternative(alternative) + ",");
                }
            }

            WriteLine("],");
            WriteLine("modes:");
            WriteLine("[");
            using (Indent())
            {
                foreach (var mode in tables.Modes)
                {
                    WriteLine($"new({mode.TriviaStart}, {mode.TokenStart}, {mode.EofError}), // {mode.Name}");
                }
            }

            WriteLine("],");
            WriteLine($"aheadSets: [{string.Join(", ", tables.AheadSets.Select(set => $"[{string.Join(", ", set)}]"))}],");
            WriteLine($"afterSets: [{string.Join(", ", tables.AfterSets.Select(set => $"[{string.Join(", ", set.Select(RawToken))}]"))}],");
            WriteLine(tables.NewlineClasses is { } newline
                ? $"newlineClasses: [{string.Join(", ", newline)}]);"
                : "newlineClasses: null);");
        }
    }

    private string LexAlternative(EmitLexAlternative alternative)
    {
        var conditions = new List<string>();
        if (alternative.AheadNegated)
        {
            conditions.Add("LexConditions.NotAhead");
        }

        if (alternative.AfterNegated)
        {
            conditions.Add("LexConditions.NotAfter");
        }

        if (alternative.DepthZero)
        {
            conditions.Add("LexConditions.DepthZero");
        }

        if (alternative.Bof)
        {
            conditions.Add("LexConditions.Bof");
        }

        var actions = alternative.Actions.Count == 0
            ? "null"
            : $"[{string.Join(", ", alternative.Actions.Select(LexAction))}]";
        var kind = alternative.TokenId < 0 ? "0" : RawToken(alternative.TokenId);
        var line = $"new({kind}, {alternative.Error}, {alternative.KeywordSet}, {alternative.Ahead}, {alternative.After}, " +
            $"{(conditions.Count == 0 ? "LexConditions.None" : string.Join(" | ", conditions))}, {actions})";
        if (alternative.Validation != 0)
            line += $" {{ Validation = {alternative.Validation} }}";
        return alternative.TokenId < 0 ? line + " /* trivia */" : line;
    }

    private string LexAction(EmitLexAction action) => action.Kind switch
    {
        EmitLexActionKind.Pop => "LexActions.Pop",
        EmitLexActionKind.Open => "LexActions.Open",
        EmitLexActionKind.Close => "LexActions.Close",
        _ => $"{action.Mode} /* push {lexer!.Modes[action.Mode].Name} */",
    };

    private void EmitKeywordLookup(EmitLexer tables)
    {
        WriteLine("protected override int Keyword(int keywordSet, global::System.ReadOnlySpan<char> text) => keywordSet switch");
        WriteLine("{");
        using (Indent())
        {
            for (var set = 0; set < tables.KeywordSets.Count; set++)
            {
                WriteLine($"{set} => text switch");
                WriteLine("{");
                using (Indent())
                {
                    foreach (var keyword in tables.KeywordSets[set])
                    {
                        WriteLine($"{CSharpNaming.StringLiteral(keyword.Spelling)} => (int){TokenEnumRef(keyword.TokenId)},");
                    }

                    WriteLine("_ => -1,");
                }

                WriteLine("},");
            }

            WriteLine("_ => -1,");
        }

        WriteLine("};");
    }

    // An array literal argument, `perLine` numbers to a line.
    private void WriteNumbers(IReadOnlyList<int> numbers, int perLine)
    {
        WriteLine("[");
        using (Indent())
        {
            for (var start = 0; start < numbers.Count; start += perLine)
            {
                WriteLine(string.Join(", ", numbers.Skip(start).Take(perLine)) + ",");
            }
        }

        WriteLine("],");
    }
}
