using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public interface ISymbolCollector
{
    void Collect(SymbolContext context, AstBlock block);
}

public sealed class TokenCollector(
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel) : ISymbolCollector
{
    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is not AstTokensBlock tokensBlock)
        {
            return;
        }

        foreach (var group in tokensBlock.Groups)
        {
            var groupNameTextId = group.Name.TextId;
            List<TokenId>? softTokens = null;
            if (group.SoftOf is { } softOf)
            {
                softTokens = [];
                context.SoftGroups.Add((softOf, softTokens));
            }

            foreach (var def in group.Defs)
            {
                var tokenId = new TokenId(grammarModel.Tokens.Count);
                softTokens?.Add(tokenId);
                var keyTextId = def.Key switch
                {
                    AstTokenIdentKey identKey => identKey.Identifier.TextId,
                    AstTokenStringKey stringKey => stringKey.Literal.TextId,
                    _ => throw new InvalidOperationException()
                };

                var kindNameTextId = def.KindName.TextId;
                grammarModel.Tokens.Add(new(tokenId, groupNameTextId, def.Key, kindNameTextId, def.Span));

                if (def.Key.Kind == AstTokenKeyKind.Ident)
                {
                    if (!context.TokenByName.TryAdd(keyTextId, tokenId))
                    {
                        diags.Error(def.Span, "TOK_DUP", $"Duplicate token name '{interner.Get(keyTextId)}'.");
                    }
                }
                else
                {
                    if (!context.TokenByLiteral.TryAdd(keyTextId, tokenId))
                    {
                        diags.Error(def.Span, "TOK_DUP", $"Duplicate token literal '{interner.Get(keyTextId)}'.");
                    }
                }
            }
        }
    }
}

public sealed class RulesCollector(
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel) : ISymbolCollector
{
    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is not AstRuleDecl rd)
        {
            return;
        }

        var nameTextId = rd.Name.TextId;
        var ruleId = new RuleId(grammarModel.Rules.Count);
        grammarModel.Rules.Add(new(ruleId, nameTextId, RuleScope.GlobalLL, default, rd.Span));
        if (!context.GlobalRuleByName.TryAdd(nameTextId, ruleId))
        {
            diags.Error(rd.Name.Span, "RULE_DUP", $"Duplicate rule '{interner.Get(nameTextId)}'.");
            return;
        }

        context.RuleDeclByName[nameTextId] = rd;
    }
}

public sealed class SplitModesCollector(
    GrammarModel grammarModel) : ISymbolCollector
{
    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is not AstSplitBlock splitBlock)
        {
            return;
        }

        foreach (var decl in splitBlock.Decls)
        {
            grammarModel.SplitDecls.Add(decl);

            var modeNameTextId = decl.Mode.TextId;
            if (context.SplitModeByName.TryGetValue(modeNameTextId, out _))
            {
                continue;
            }

            var modeId = new SplitModeId(grammarModel.SplitModes.Count);
            grammarModel.SplitModes.Add(new SplitModeSymbol(modeId, modeNameTextId, decl.Span));
            context.SplitModeByName[modeNameTextId] = modeId;
        }
    }
}

// RDPG-GRAMMAR-007(1): an `@operators` table and its levels. A level's binding
// power follows its place in the table, loosest first; a level name stands for
// one level in the whole grammar.
public sealed class OperatorTablesCollector(
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel) : ISymbolCollector
{
    public const int LevelStep = 10;

    public static int BindingPower(int levelIndex) => (levelIndex + 1) * LevelStep;

    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is not AstOperatorsBlock table)
        {
            return;
        }

        if (!context.OperatorTableByName.TryAdd(table.Name.TextId, table))
        {
            diags.Error(table.Name.Span, "OP_DUP", $"Duplicate @operators table '{interner.Get(table.Name.TextId)}'.");
            return;
        }

        for (var i = 0; i < table.Levels.Count; i++)
        {
            var name = table.Levels[i].Name;
            if (!context.LevelByName.TryAdd(name.TextId, (table, i)))
            {
                diags.Error(name.Span, "LEVEL_DUPLICATE", $"The level '{interner.Get(name.TextId)}' is already declared.");
                continue;
            }

            grammarModel.LevelNames.Set(name.TextId, BindingPower(i));
        }
    }
}

public sealed class HostNodesCollector(GrammarModel grammarModel) : ISymbolCollector
{
    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is AstNodesBlock nodes)
        {
            grammarModel.HostNodes.AddRange(nodes.Names.Select(name => (name.TextId, name.Span)));
        }
    }
}

public sealed class SymbolCollector(
    AstGrammar ast,
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel)
{
    private readonly Dictionary<AstBlockKind, ISymbolCollector> collectors = new()
    {
        [AstBlockKind.Tokens] = new TokenCollector(interner, diags, grammarModel),
        [AstBlockKind.Split] = new SplitModesCollector(grammarModel),
        [AstBlockKind.Rule] = new RulesCollector(interner, diags, grammarModel),
        [AstBlockKind.Operators] = new OperatorTablesCollector(interner, diags, grammarModel),
        [AstBlockKind.Nodes] = new HostNodesCollector(grammarModel)
    };

    public SymbolContext Collect()
    {
        var context = new SymbolContext();
        // The @lexer block declares no parser symbols; lexer generation reads
        // it (RDPG-LEX-001(6)).
        foreach (var block in ast.Blocks)
        {
            if (collectors.TryGetValue(block.Kind, out var collector))
            {
                collector.Collect(context, block);
            }
        }

        CollectEntries(context);
        return context;
    }

    // A production that declares `@op(Table)` is an entry to that table: it is
    // parsed by the table's operators over the rule its right-hand side names.
    private void CollectEntries(SymbolContext context)
    {
        foreach (var block in ast.Blocks)
        {
            if (block is not AstRuleDecl rd)
            {
                continue;
            }

            var ops = rd.Attrs.Where(attr => attr.Name == AstAttrName.OP).ToList();
            if (ops.Count == 0 || !context.GlobalRuleByName.TryGetValue(rd.Name.TextId, out var ruleId))
            {
                continue;
            }

            if (ops.Count > 1)
            {
                diags.Error(ops[1].Span, "OP_DUPLICATE", "A production is an entry to one operator table: @op is given once.");
            }

            AstOperatorsBlock? table = null;
            if (ops[0].Args is not [AstRefAttrArg { Ref: AstRuleRef { Identifier: var tableName } }])
            {
                diags.Error(ops[0].Span, "OP_ARG", "@op takes one argument: the name of an @operators table.");
            }
            else if (!context.OperatorTableByName.TryGetValue(tableName.TextId, out table))
            {
                diags.Error(tableName.Span, "OP_UNKNOWN_TABLE", $"No @operators table is named '{interner.Get(tableName.TextId)}'.");
            }

            var specId = new OPSpecId(grammarModel.OPSpecs.Count);
            grammarModel.OPSpecs.Add(new(specId, rd.Name.TextId, rd.Span));
            context.OPSpecByTargetRuleName[rd.Name.TextId] = specId;
            context.EntryBySpec[specId] = (rd, table);
            if (table is { Leveled: true })
            {
                grammarModel.LeveledRules.Add(ruleId.Value);
            }
        }
    }
}
