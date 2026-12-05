using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Index;

public static class CodeEdgeKinds
{
    public const string Calls = "calls";
    public const string ReferencesToken = "references-token";
}

/// <summary>
/// Projects an <see cref="AstGrammar"/> into <see cref="EdgeDump"/> rows.
///
/// Edges come from the production BODY only. Attributes (@recover, @first, @pattern, @atom) carry
/// token references too, but a recovery set is error-recovery metadata rather than something a
/// production consumes - emitting those would make get_symbol on ";" list nearly every production
/// in the grammar. They stay visible in the signature instead.
///
/// Rule-to-rule references are `calls` because that is literally what they become in the
/// generated recursive-descent parser, which lets the existing callers/callees traversal work
/// with no consumer changes.
/// </summary>
public static class GrammarEdgeExtractor
{
    public static IReadOnlyList<EdgeDump> Extract(
        string repository, string grammarStem, AstGrammar grammar, IInterner interner,
        out IReadOnlyList<string> warnings)
    {
        var index = BuildNameIndex(grammarStem, grammar, interner);
        var edges = new List<EdgeDump>();
        var seen = new HashSet<(string, string, string)>();
        var warningList = new List<string>();

        void Add(string sourceKey, string? targetQualified, string targetKind, string display)
        {
            if (targetQualified is null)
            {
                warningList.Add($"Unresolved reference '{display}' in {grammarStem}.ebnf");
                return;
            }

            var kind = targetKind == SymbolKinds.Token
                ? CodeEdgeKinds.ReferencesToken
                : CodeEdgeKinds.Calls;
            var targetKey = SymbolKey.Build(repository, targetKind, targetQualified);
            if (seen.Add((sourceKey, targetKey, kind)))
            {
                edges.Add(new EdgeDump(sourceKey, targetKey, kind));
            }
        }

        void WalkRef(string sourceKey, AstRef reference)
        {
            switch (reference)
            {
                case AstRuleRef ruleRef:
                {
                    var name = interner.Get(ruleRef.Identifier.TextId);
                    Add(sourceKey, index.Rules.GetValueOrDefault(name), SymbolKinds.GrammarRule, name);
                    break;
                }

                case AstTokenRef tokenRef:
                {
                    // The lexer reads a sigil-prefixed identifier as ONE token spanning the sigil
                    // (see Lexer's '$'/'#'/'%'/'@' case), so the interned text for `$Identifier` is
                    // "$Identifier". Token DEFINITIONS name their kind with a bare identifier, so
                    // the sigil has to come off before the name index can match.
                    var name = interner.Get(tokenRef.Identifier.TextId);
                    var kindName = name.TrimStart('$');
                    Add(sourceKey, index.TokensByKind.GetValueOrDefault(kindName), SymbolKinds.Token, name);
                    break;
                }

                case AstStringRef stringRef:
                {
                    var spelling = interner.Get(stringRef.Literal.TextId);
                    Add(sourceKey, index.TokensBySpelling.GetValueOrDefault(spelling), SymbolKinds.Token, spelling);
                    break;
                }
            }
        }

        void WalkExpr(string sourceKey, AstLLExpr? expr)
        {
            if (expr is null)
                return;

            foreach (var alt in expr.Alts)
            {
                foreach (var item in alt.Items)
                {
                    switch (item)
                    {
                        case AstRefPrimary p: WalkRef(sourceKey, p.Ref); break;
                        case AstGroupPrimary p: WalkExpr(sourceKey, p.Expr); break;
                        case AstOptionalPrimary p: WalkExpr(sourceKey, p.Expr); break;
                        case AstRepeatPrimary p: WalkExpr(sourceKey, p.Expr); break;
                        case AstSplitPrimary p: WalkExpr(sourceKey, p.Expr); break;
                        case AstWhenPrimary p: WalkExpr(sourceKey, p.Expr); break;
                    }
                }
            }
        }

        foreach (var block in grammar.Blocks)
        {
            switch (block)
            {
                case AstSplitBlock split:
                    foreach (var decl in split.Decls)
                    {
                        var key = SymbolKey.Build(
                            repository, SymbolKinds.SplitDecl,
                            GrammarNames.Split(
                                grammarStem, interner.Get(decl.Mode.TextId), decl.Composite, interner));
                        WalkRef(key, decl.Composite);
                        foreach (var part in decl.Parts)
                            WalkRef(key, part);
                    }

                    break;

                case AstLLBlock ll:
                    foreach (var rule in ll.Rules)
                    {
                        var key = SymbolKey.Build(
                            repository, SymbolKinds.GrammarRule,
                            GrammarNames.Rule(grammarStem, interner.Get(rule.Name.TextId)));
                        WalkExpr(key, rule.RhsExpr);
                    }

                    break;

                case AstOPBlock op:
                {
                    var seenLevels = new Dictionary<string, int>(StringComparer.Ordinal);
                    var target = interner.Get(op.TargetRuleName.TextId);
                    foreach (var item in op.Items)
                    {
                        switch (item)
                        {
                            case AstOPRuleDeclItem ruleItem:
                            {
                                var key = SymbolKey.Build(
                                    repository, SymbolKinds.GrammarRule,
                                    GrammarNames.Rule(
                                        grammarStem, interner.Get(ruleItem.RuleDecl.Name.TextId)));
                                WalkExpr(key, ruleItem.RuleDecl.RhsExpr);
                                break;
                            }

                            case AstOPPrecDeclItem precItem:
                            {
                                var qualified = GrammarNames.PrecLevel(
                                    grammarStem, target, precItem.PrecDecl, seenLevels);
                                var key = SymbolKey.Build(repository, SymbolKinds.PrecLevel, qualified);
                                foreach (var op2 in precItem.PrecDecl.Operators)
                                {
                                    WalkRef(key, op2.Ref);
                                    if (op2.SuffixRuleRef is { } suffix)
                                        WalkRef(key, suffix);
                                }

                                break;
                            }
                        }
                    }

                    break;
                }
            }
        }

        warnings = warningList;
        return edges;
    }

    private sealed record NameIndex(
        Dictionary<string, string> Rules,
        Dictionary<string, string> TokensByKind,
        Dictionary<string, string> TokensBySpelling);

    /// <summary>
    /// Only names declared in this same grammar file are edge-resolvable, mirroring the Roslyn
    /// indexer's IsInSolutionSet guard, so no dangling target ever reaches the store.
    /// </summary>
    private static NameIndex BuildNameIndex(string grammarStem, AstGrammar grammar, IInterner interner)
    {
        var rules = new Dictionary<string, string>(StringComparer.Ordinal);
        var byKind = new Dictionary<string, string>(StringComparer.Ordinal);
        var bySpelling = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var block in grammar.Blocks)
        {
            switch (block)
            {
                case AstTokensBlock tokens:
                    foreach (var group in tokens.Groups)
                    {
                        var groupName = interner.Get(group.Name.TextId);
                        foreach (var def in group.Defs)
                        {
                            var kindName = interner.Get(def.KindName.TextId);
                            var qualified = GrammarNames.Token(grammarStem, groupName, kindName);
                            byKind[kindName] = qualified;

                            if (def.Key is AstTokenStringKey stringKey)
                                bySpelling[interner.Get(stringKey.Literal.TextId)] = qualified;
                        }
                    }

                    break;

                case AstLLBlock ll:
                    foreach (var rule in ll.Rules)
                    {
                        var ruleName = interner.Get(rule.Name.TextId);
                        rules[ruleName] = GrammarNames.Rule(grammarStem, ruleName);
                    }

                    break;

                case AstOPBlock op:
                    foreach (var item in op.Items.OfType<AstOPRuleDeclItem>())
                    {
                        var name = interner.Get(item.RuleDecl.Name.TextId);
                        rules[name] = GrammarNames.Rule(grammarStem, name);
                    }

                    break;
            }
        }

        return new NameIndex(rules, byKind, bySpelling);
    }
}
