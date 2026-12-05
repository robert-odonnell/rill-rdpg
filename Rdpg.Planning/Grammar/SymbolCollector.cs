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

public sealed class LLRulesCollector(
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel) : ISymbolCollector
{
    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is not AstLLBlock llBlock)
        {
            return;
        }

        foreach (var rd in llBlock.Rules)
        {
            var nameTextId = rd.Name.TextId;
            var ruleId = new RuleId(grammarModel.Rules.Count);
            grammarModel.Rules.Add(new(ruleId, nameTextId, RuleScope.GlobalLL, default, rd.Span));
            if (!context.GlobalRuleByName.TryAdd(nameTextId, ruleId))
            {
                diags.Error(rd.Span, "RULE_DUP", $"Duplicate LL rule '{interner.Get(nameTextId)}'.");
            }
        }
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

public sealed class OPSpecAndLocalRulesCollector(
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel) : ISymbolCollector
{
    public void Collect(SymbolContext context, AstBlock block)
    {
        if (block is not AstOPBlock opBlock)
        {
            return;
        }

        var targetNameTextId = opBlock.TargetRuleName.TextId;
        var specId = new OPSpecId(grammarModel.OPSpecs.Count);
        grammarModel.OPSpecs.Add(new(specId, targetNameTextId, opBlock.Span));
        if (!context.OPSpecByTargetRuleName.TryAdd(targetNameTextId, specId))
        {
            diags.Error(opBlock.Span, "OP_DUP", $"Duplicate @op block for '{interner.Get(targetNameTextId)}'.");
        }

        context.OPSpecForBlock[opBlock.NodeId] = specId;

        foreach (var item in opBlock.Items)
        {
            if (item is not AstOPRuleDeclItem ruleItem)
            {
                continue;
            }

            var rd = ruleItem.RuleDecl;
            var nameTextId = rd.Name.TextId;
            var ruleId = new RuleId(grammarModel.Rules.Count);
            grammarModel.Rules.Add(new(ruleId, nameTextId, RuleScope.OPLocal, specId, rd.Span));
            if (!context.OPLocalRuleByName.TryAdd((specId, nameTextId), ruleId))
            {
                diags.Error(rd.Span, "OP_RULE_DUP", $"Duplicate op-local rule '{interner.Get(nameTextId)}' in @op '{interner.Get(targetNameTextId)}'.");
            }

            if (!context.OPLocalRulesBySpec.TryGetValue(specId, out var members))
            {
                members = [];
                context.OPLocalRulesBySpec[specId] = members;
            }

            members.Add(ruleId);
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
        [AstBlockKind.LL] = new LLRulesCollector(interner, diags, grammarModel),
        [AstBlockKind.OP] = new OPSpecAndLocalRulesCollector(interner, diags, grammarModel),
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

        return context;
    }
}


