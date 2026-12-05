using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Index;

/// <summary>
/// Projects an <see cref="AstGrammar"/> into flat <see cref="SymbolDump"/> rows. Token groups,
/// token definitions, split declarations, and precedence levels are layered in by Task 4.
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

                case AstLLBlock ll:
                    foreach (var rule in ll.Rules)
                        symbols.Add(RuleSymbol(repository, grammarStem, rule, text, interner));
                    break;

                case AstOPBlock op:
                    var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                    var target = interner.Get(op.TargetRuleName.TextId);
                    foreach (var item in op.Items)
                    {
                        switch (item)
                        {
                            case AstOPRuleDeclItem ruleItem:
                                symbols.Add(RuleSymbol(repository, grammarStem, ruleItem.RuleDecl, text, interner));
                                break;

                            case AstOPPrecDeclItem precItem:
                                symbols.Add(PrecLevelSymbol(
                                    repository, grammarStem, target, precItem.PrecDecl, seen, text));
                                break;
                        }
                    }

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
        var slice = text.Slice(rule.Span);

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
        var slice = text.Slice(def.Span);

        return Build(
            repository, SymbolKinds.Token, name, GrammarNames.Token(grammarStem, groupName, name),
            SourceText.NormalizeWhitespace(slice), def.Span, text);
    }

    internal static SymbolDump SplitSymbol(
        string repository, string grammarStem, AstSplitDecl decl, SourceText text, IInterner interner)
    {
        var name = interner.Get(decl.Mode.TextId);
        var slice = text.Slice(decl.Span);

        return Build(
            repository, SymbolKinds.SplitDecl, name,
            GrammarNames.Split(grammarStem, name, decl.Composite, interner),
            SourceText.NormalizeWhitespace(slice), decl.Span, text);
    }

    /// <summary>
    /// See <see cref="GrammarNames.PrecLevel"/> for the identity and ordinal scheme.
    /// </summary>
    internal static SymbolDump PrecLevelSymbol(
        string repository, string grammarStem, string targetRule, AstOPPrecDecl decl,
        Dictionary<string, int> seen, SourceText text)
    {
        var fixity = GrammarNames.Fixity(decl);
        var qualifiedName = GrammarNames.PrecLevel(grammarStem, targetRule, decl, seen);

        var slice = text.Slice(decl.Span);
        return Build(
            repository, SymbolKinds.PrecLevel,
            $"{targetRule}@{fixity}:{decl.Precedence.Value}", qualifiedName,
            SourceText.NormalizeWhitespace(slice), decl.Span, text);
    }

    /// <summary>
    /// Shared assembly for every symbol kind: key, line span from the offset-based
    /// <see cref="SourceSpan"/>, content hash over the declaration's own slice, and the doc
    /// comment/`spec:` block recovered by backscan (the lexer having dropped comments as trivia).
    ///
    /// The span is trimmed of trailing whitespace first - rdpg spans run to the next token's
    /// start, and leaving that trivia in would both inflate EndLine and make SourceHash sensitive
    /// to edits BETWEEN declarations. See <see cref="SourceText.TrimTrailingWhitespace"/>.
    /// </summary>
    internal static SymbolDump Build(
        string repository, string kind, string name, string qualifiedName,
        string signature, SourceSpan span, SourceText text)
    {
        var extent = text.TrimTrailingWhitespace(span);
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
