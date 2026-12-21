using Rdpg.Core.Emit;
using Rdpg.Runtime;
using Xunit;
using RuntimeLexer = Rdpg.Runtime.Lexer;

namespace Rdpg.Core.Tests;

// Runs the tables the generator builds for a grammar on the runtime lexer,
// without compiling the generated C#: what the generated class would do.
internal static class LexerTableHarness
{
    public static LexerTables Tables(EmitLexer lexer, int tokenCount, int endOfInput) =>
        ContractV1.Lexer(
            (ushort)endOfInput,
            (ushort)lexer.ErrorTokenId,
            tokenCount,
            [.. lexer.AsciiClasses.Select(value => (ushort)value)],
            [.. lexer.Ranges.SelectMany(range => new[] { (ushort)range.Low, (ushort)range.High, (ushort)range.Class })],
            lexer.ClassCount,
            [.. lexer.Transitions.Select(value => (ushort)value)],
            [.. lexer.AcceptOffsets.Select(value => (ushort)value)],
            [.. lexer.Accepts.Select(value => (ushort)value)],
            [.. lexer.Alternatives.Select(Alternative)],
            [.. lexer.Modes.Select(mode => new LexMode((ushort)mode.TriviaStart, (ushort)mode.TokenStart, (ushort)mode.EofError))],
            [.. lexer.AheadSets.Select(set => set.Select(value => (ushort)value).ToArray())],
            [.. lexer.AfterSets.Select(set => set.Select(value => (ushort)value).ToArray())],
            lexer.NewlineClasses is { } newline ? [.. newline.Select(value => (ushort)value)] : null);

    // The token kinds' names for `text`, EndOfInput included.
    public static string[] Kinds(string grammar, string text)
    {
        var (model, _, lexer, interner) = TestPipelineHelpers.ParseLowerAnalyzeAndLex(grammar);
        Assert.NotNull(lexer);
        var names = model.Tokens.Select(token => interner.Get(token.KindNameTextId)).ToList();
        var endOfInput = names.IndexOf("EndOfInput");
        var tables = Tables(lexer, names.Count, endOfInput);
        var runtime = new TableLexer(text.AsMemory(), tables, lexer.KeywordSets);
        return [.. Tokens(runtime, tables).Select(token => names[token.Kind])];
    }

    private static IEnumerable<LexToken> Tokens(RuntimeLexer lexer, LexerTables tables)
    {
        LexToken token;
        do
        {
            token = lexer.Next();
            yield return token;
        }
        while (token.Kind != tables.EndOfInput);
    }

    private static LexAlternative Alternative(EmitLexAlternative alternative)
    {
        var conditions = LexConditions.None;
        if (alternative.AheadNegated)
            conditions |= LexConditions.NotAhead;
        if (alternative.AfterNegated)
            conditions |= LexConditions.NotAfter;
        if (alternative.DepthZero)
            conditions |= LexConditions.DepthZero;
        if (alternative.Bof)
            conditions |= LexConditions.Bof;

        ushort[]? actions = alternative.Actions.Count == 0
            ? null
            : [.. alternative.Actions.Select(action => action.Kind switch
            {
                EmitLexActionKind.Pop => LexActions.Pop,
                EmitLexActionKind.Open => LexActions.Open,
                EmitLexActionKind.Close => LexActions.Close,
                _ => (ushort)action.Mode,
            })];
        return new LexAlternative(
            (ushort)Math.Max(alternative.TokenId, 0),
            (ushort)alternative.Error,
            (short)alternative.KeywordSet,
            (short)alternative.Ahead,
            (short)alternative.After,
            conditions,
            actions) { Validation = (ushort)alternative.Validation };
    }

    private sealed class TableLexer(ReadOnlyMemory<char> text, LexerTables tables, IReadOnlyList<IReadOnlyList<EmitLexKeyword>> keywords)
        : RuntimeLexer(text, tables)
    {
        protected override int Keyword(int keywordSet, ReadOnlySpan<char> text)
        {
            foreach (var keyword in keywords[keywordSet])
            {
                if (text.SequenceEqual(keyword.Spelling))
                    return keyword.TokenId;
            }

            return -1;
        }
    }
}
