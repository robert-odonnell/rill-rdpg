using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Index;

public static class CodeEdgeKinds
{
    public const string Calls = "calls";
    public const string ReferencesToken = "references-token";
    public const string ReferencesLevel = "references-level";
    public const string Declares = "declares";
    public const string Excepts = "excepts";
}

/// <summary>
/// Projects an <see cref="AstGrammar"/> into <see cref="EdgeDump"/> rows.
///
/// Edges come from the production BODY, and from the operator tables and the rules that read
/// them:
/// - an operator entry (`@op(Table)`) `calls` its table, whose loop parses it, and the rules of its
///   `@suffix(tok -> Rule)` mappings;
/// - a table `declares` each of its levels, and a level `calls` the suffix rules it maps;
/// - `@attach(level)` (on an entry or any rule), `@below(level)` and `@over(level)` are
///   `references-level` edges to the level they name;
/// - an entry's `@except(...)` is an `excepts` edge to each token or suffix rule it drops.
///
/// Other attributes (@recover, @first) carry token references too, but a recovery set is
/// error-recovery metadata rather than something a production consumes - emitting those would
/// make get_symbol on ";" list nearly every production in the grammar. They stay visible in the
/// signature instead.
///
/// Rule-to-rule references are `calls` because that is literally what they become in the
/// generated recursive-descent parser, which lets the existing callers/callees traversal work
/// with no consumer changes.
///
/// A name that resolves to nothing in the file is a warning, once per name however often it is
/// used: the warning says the name is unresolved, and its uses add nothing to that.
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
        var unresolved = new HashSet<string>(StringComparer.Ordinal);

        void Add(string sourceKey, string? targetQualified, string targetKind, string display, string? edgeKind = null)
        {
            if (targetQualified is null)
            {
                if (unresolved.Add(display))
                    warningList.Add($"Unresolved reference '{display}' in {grammarStem}.ebnf");
                return;
            }

            var kind = edgeKind ?? (targetKind == SymbolKinds.Token
                ? CodeEdgeKinds.ReferencesToken
                : CodeEdgeKinds.Calls);
            var targetKey = SymbolKey.Build(repository, targetKind, targetQualified);
            if (seen.Add((sourceKey, targetKey, kind)))
            {
                edges.Add(new EdgeDump(sourceKey, targetKey, kind));
            }
        }

        void WalkRef(string sourceKey, AstRef reference, string? edgeKind = null)
        {
            switch (reference)
            {
                case AstRuleRef ruleRef:
                {
                    var name = interner.Get(ruleRef.Identifier.TextId);
                    Add(sourceKey, index.Rules.GetValueOrDefault(name), SymbolKinds.GrammarRule, name, edgeKind);
                    break;
                }

                case AstTokenRef tokenRef:
                {
                    // The lexer reads a sigil-prefixed identifier as ONE token spanning the sigil
                    // (see Lexer's '$'/'#'/'%'/'@' case), so the interned text for `$Identifier` is
                    // "$Identifier". `$name` names the token whose bare-word key is `name`, as
                    // rdpg's own resolver reads it; the sigil has to come off before the name
                    // index can match.
                    var name = interner.Get(tokenRef.Identifier.TextId);
                    var keyName = name.TrimStart('$');
                    Add(sourceKey, index.TokensByKey.GetValueOrDefault(keyName), SymbolKinds.Token, name, edgeKind);
                    break;
                }

                case AstStringRef stringRef:
                {
                    var spelling = interner.Get(stringRef.Literal.TextId);
                    Add(sourceKey, index.TokensBySpelling.GetValueOrDefault(spelling), SymbolKinds.Token, spelling, edgeKind);
                    break;
                }
            }
        }

        // `@attach(level)`, `@below(level)` and `@over(level)` each name one level, declared once
        // in the whole grammar (RDPG-GRAMMAR-007(5)).
        void AddLevel(string sourceKey, AstIdentifier level)
        {
            var name = interner.Get(level.TextId);
            Add(sourceKey, index.Levels.GetValueOrDefault(name), SymbolKinds.PrecLevel, name, CodeEdgeKinds.ReferencesLevel);
        }

        void WalkAttrs(string sourceKey, AstRuleDecl rule)
        {
            foreach (var attr in rule.Attrs)
            {
                switch (attr.Name)
                {
                    case AstAttrName.OP:
                        foreach (var arg in attr.Args.OfType<AstRefAttrArg>())
                        {
                            if (arg.Ref is AstRuleRef { Identifier: var table })
                            {
                                var name = interner.Get(table.TextId);
                                Add(sourceKey, index.Tables.GetValueOrDefault(name), SymbolKinds.OperatorTable, name, CodeEdgeKinds.Calls);
                            }
                        }

                        break;

                    case AstAttrName.Attach:
                    case AstAttrName.Below:
                        foreach (var arg in attr.Args.OfType<AstRefAttrArg>())
                        {
                            if (arg.Ref is AstRuleRef { Identifier: var level })
                                AddLevel(sourceKey, level);
                        }

                        break;

                    // RDPG-GRAMMAR-016(3): tokens and the suffix rules the entry drops.
                    case AstAttrName.Except:
                        foreach (var arg in attr.Args)
                        {
                            if (arg is AstRefAttrArg refArg)
                                WalkRef(sourceKey, refArg.Ref, CodeEdgeKinds.Excepts);
                            else if (arg is AstStringAttrArg literal)
                            {
                                var spelling = interner.Get(literal.Value.TextId);
                                Add(sourceKey, index.TokensBySpelling.GetValueOrDefault(spelling), SymbolKinds.Token, spelling, CodeEdgeKinds.Excepts);
                            }
                        }

                        break;

                    case AstAttrName.Suffix:
                        foreach (var map in attr.Args.OfType<AstSuffixMapAttrArg>())
                            WalkRef(sourceKey, map.Rule);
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

                case AstRuleDecl rule:
                {
                    var key = SymbolKey.Build(
                        repository, SymbolKinds.GrammarRule,
                        GrammarNames.Rule(grammarStem, interner.Get(rule.Name.TextId)));
                    WalkExpr(key, rule.RhsExpr);
                    WalkAttrs(key, rule);
                    break;
                }

                case AstOperatorsBlock table:
                {
                    var tableName = interner.Get(table.Name.TextId);
                    var tableKey = SymbolKey.Build(
                        repository, SymbolKinds.OperatorTable, GrammarNames.Table(grammarStem, tableName));
                    foreach (var level in table.Levels)
                    {
                        var levelName = interner.Get(level.Name.TextId);
                        Add(tableKey, GrammarNames.Level(grammarStem, tableName, levelName), SymbolKinds.PrecLevel, levelName, CodeEdgeKinds.Declares);
                        var key = SymbolKey.Build(
                            repository, SymbolKinds.PrecLevel,
                            GrammarNames.Level(grammarStem, tableName, levelName));
                        foreach (var decl in level.Decls)
                        {
                            if (decl.Over is { } over)
                                AddLevel(key, over);
                            foreach (var op in decl.Operators)
                            {
                                WalkRef(key, op.Ref);
                                if (op.SuffixRuleRef is { } suffix)
                                    WalkRef(key, suffix);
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
        Dictionary<string, string> TokensByKey,
        Dictionary<string, string> TokensBySpelling,
        Dictionary<string, string> Tables,
        Dictionary<string, string> Levels);

    /// <summary>
    /// Only names declared in this same grammar file are edge-resolvable, mirroring the Roslyn
    /// indexer's IsInSolutionSet guard, so no dangling target ever reaches the store.
    /// </summary>
    private static NameIndex BuildNameIndex(string grammarStem, AstGrammar grammar, IInterner interner)
    {
        var rules = new Dictionary<string, string>(StringComparer.Ordinal);
        var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
        var bySpelling = new Dictionary<string, string>(StringComparer.Ordinal);
        var tables = new Dictionary<string, string>(StringComparer.Ordinal);
        var levels = new Dictionary<string, string>(StringComparer.Ordinal);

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
                            switch (def.Key)
                            {
                                case AstTokenIdentKey identKey:
                                    byKey[interner.Get(identKey.Identifier.TextId)] = qualified;
                                    break;
                                case AstTokenStringKey stringKey:
                                    bySpelling[interner.Get(stringKey.Literal.TextId)] = qualified;
                                    break;
                            }
                        }
                    }

                    break;

                case AstRuleDecl rule:
                {
                    var ruleName = interner.Get(rule.Name.TextId);
                    rules[ruleName] = GrammarNames.Rule(grammarStem, ruleName);
                    break;
                }

                case AstOperatorsBlock table:
                {
                    var tableName = interner.Get(table.Name.TextId);
                    tables[tableName] = GrammarNames.Table(grammarStem, tableName);
                    foreach (var level in table.Levels)
                    {
                        var levelName = interner.Get(level.Name.TextId);
                        levels[levelName] = GrammarNames.Level(grammarStem, tableName, levelName);
                    }

                    break;
                }
            }
        }

        return new NameIndex(rules, byKey, bySpelling, tables, levels);
    }
}
