using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Index;

/// <summary>
/// Projects an <see cref="AstGrammar"/> into flat <see cref="SymbolDump"/> rows: productions, token
/// groups, token definitions, split declarations, operator tables and their levels.
/// </summary>
public static class GrammarSymbolExtractor
{
    public static IReadOnlyList<SymbolDump> Extract(
        string repository, string grammarStem, AstGrammar grammar, SourceText text, IInterner interner)
    {
        var symbols = new List<SymbolDump>();

        foreach (var block in grammar.Blocks)
        {
            switch (block)
            {
                case AstTokensBlock tokens:
                    foreach (var group in tokens.Groups)
                    {
                        symbols.Add(TokenGroupSymbol(repository, grammarStem, group, text, interner));
                        foreach (var def in group.Defs)
                            symbols.Add(TokenSymbol(repository, grammarStem, group, def, text, interner));
                    }

                    break;

                case AstSplitBlock split:
                    foreach (var decl in split.Decls)
                        symbols.Add(SplitSymbol(repository, grammarStem, decl, text, interner));
                    break;

                case AstRuleDecl rule:
                    symbols.Add(RuleSymbol(repository, grammarStem, rule, text, interner));
                    break;

                case AstOperatorsBlock table:
                    var tableName = interner.Get(table.Name.TextId);
                    symbols.Add(TableSymbol(repository, grammarStem, table, text, interner));
                    foreach (var level in table.Levels)
                        symbols.Add(LevelSymbol(repository, grammarStem, tableName, level, text, interner));
                    break;
            }
        }

        return symbols;
    }

    internal static SymbolDump RuleSymbol(
        string repository, string grammarStem, AstRuleDecl rule, SourceText text, IInterner interner)
    {
        var name = interner.Get(rule.Name.TextId);
        var qualifiedName = GrammarNames.Rule(grammarStem, name);
        var slice = text.Slice(text.TrimTrailingTrivia(rule.Span));

        return Build(
            repository, SymbolKinds.GrammarRule, name, qualifiedName,
            SourceText.NormalizeWhitespace(slice), rule.Span, text);
    }

    internal static SymbolDump TokenGroupSymbol(
        string repository, string grammarStem, AstTokenGroup group, SourceText text, IInterner interner)
    {
        var name = interner.Get(group.Name.TextId);
        return Build(
            repository, SymbolKinds.TokenGroup, name, GrammarNames.TokenGroup(grammarStem, name),
            $"{name} {{ {group.Defs.Count} tokens }}", group.Span, text);
    }

    internal static SymbolDump TokenSymbol(
        string repository, string grammarStem, AstTokenGroup group, AstTokenDef def,
        SourceText text, IInterner interner)
    {
        // Name is the token KIND (`Class`), not its spelling (`"class"`): the kind is what the
        // parser and the compiler refer to, and symbol search ranks an exact case-insensitive
        // name match above every other match class. The spelling stays visible in the signature.
        var groupName = interner.Get(group.Name.TextId);
        var name = interner.Get(def.KindName.TextId);
        var slice = text.Slice(text.TrimTrailingTrivia(def.Span));

        return Build(
            repository, SymbolKinds.Token, name, GrammarNames.Token(grammarStem, groupName, name),
            SourceText.NormalizeWhitespace(slice), def.Span, text);
    }

    internal static SymbolDump SplitSymbol(
        string repository, string grammarStem, AstSplitDecl decl, SourceText text, IInterner interner)
    {
        var name = interner.Get(decl.Mode.TextId);
        var slice = text.Slice(text.TrimTrailingTrivia(decl.Span));

        return Build(
            repository, SymbolKinds.SplitDecl, name,
            GrammarNames.Split(grammarStem, name, decl.Composite, interner),
            SourceText.NormalizeWhitespace(slice), decl.Span, text);
    }

    /// <summary>
    /// An `@operators Name { ... }` table. It is a symbol of its own so that the entries reading
    /// it and the levels it declares have something to point at; like a token group, its
    /// signature counts its levels rather than repeating them.
    /// </summary>
    internal static SymbolDump TableSymbol(
        string repository, string grammarStem, AstOperatorsBlock table, SourceText text, IInterner interner)
    {
        var name = interner.Get(table.Name.TextId);
        var leveled = table.Leveled ? " @leveled" : "";
        return Build(
            repository, SymbolKinds.OperatorTable, name, GrammarNames.Table(grammarStem, name),
            $"@operators {name}{leveled} {{ {table.Levels.Count} levels }}", table.Span, text);
    }

    /// <summary>
    /// One `@level name { ... }` block of an operator table. See <see cref="GrammarNames.Level"/>.
    /// </summary>
    internal static SymbolDump LevelSymbol(
        string repository, string grammarStem, string table, AstLevel level, SourceText text, IInterner interner)
    {
        var name = interner.Get(level.Name.TextId);
        var slice = text.Slice(text.TrimTrailingTrivia(level.Span));
        return Build(
            repository, SymbolKinds.PrecLevel, $"{table}@{name}",
            GrammarNames.Level(grammarStem, table, name),
            SourceText.NormalizeWhitespace(slice), level.Span, text);
    }

    /// <summary>
    /// Shared assembly for every symbol kind: key, line span from the offset-based
    /// <see cref="SourceSpan"/>, content hash over the declaration's own slice, and the doc
    /// comment/`spec:` block recovered by backscan (the lexer having dropped comments as trivia).
    ///
    /// The span is cut back to its own last token first - rdpg spans run to the next token's
    /// start, and leaving the whitespace and comments after it in would inflate EndLine, put the
    /// next declaration's comment in the signature, and make SourceHash sensitive to edits
    /// BETWEEN declarations. See <see cref="SourceText.TrimTrailingTrivia"/>.
    /// </summary>
    internal static SymbolDump Build(
        string repository, string kind, string name, string qualifiedName,
        string signature, SourceSpan span, SourceText text)
    {
        var extent = text.TrimTrailingTrivia(span);
        var docBlock = text.DocCommentBlockAbove(span.Start);
        return new SymbolDump(
            SymbolKey.Build(repository, kind, qualifiedName),
            kind,
            name,
            qualifiedName,
            signature,
            text.LineOf(extent.Start),
            text.LineOf(extent.End),
            ContentHasher.Hash(text.Slice(extent)),
            text.DocCommentAbove(span.Start),
            IsTest: false,
            SpecComments.Parse(string.Join("\n", docBlock), isTest: false));
    }
}
