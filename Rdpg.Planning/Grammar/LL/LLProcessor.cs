using Rdpg.Core.Ast;

namespace Rdpg.Planning.Grammar.LL;

public sealed class LLProcessor(GrammarPassContext ctx)
{
    private readonly AstGrammar ast = ctx.Ast;
    private readonly SymbolContext symbols = ctx.Symbols;
    private readonly SymbolResolver resolver = ctx.Resolver ?? throw new InvalidOperationException("Grammar resolver has not been initialized.");
    private readonly GrammarModel grammarModel = ctx.GrammarModel;

    // A rule's guard resolves against the grammar's rules; no operator entry owns
    // it, and OPSpecId's default value is a real spec id.
    private static readonly OPSpecId GlobalGuardScope = new(-1);

    public void LowerLLBlocks()
    {
        ResolveSoftTokens();
        var attrTokenResolver = new AttributeTokenResolver(resolver, ctx.Diags);
        var rulePolicyExtractor = new RulePolicyExtractor(grammarModel, ctx.Diags, attrTokenResolver);
        var syntheticRuleLowerer = new SyntheticRuleLowerer(grammarModel, ctx.Interner);
        var guardCompiler = new GuardCompiler(ast, symbols, resolver, ctx.Interner, ctx.Diags, grammarModel);
        var ebnfToBnfLowerer = new EbnfToBnfLowerer(grammarModel, resolver, ctx.Diags, syntheticRuleLowerer,
            (guard, scope) => guardCompiler.RequestGuardPlan(guard, scope ?? GlobalGuardScope));

        foreach (var block in ast.Blocks)
        {
            if (block is not AstRuleDecl ruleDecl)
            {
                continue;
            }

            var nameTextId = ruleDecl.Name.TextId;
            if (!symbols.GlobalRuleByName.TryGetValue(nameTextId, out var ruleId)
                || !ReferenceEquals(symbols.RuleDeclByName.GetValueOrDefault(nameTextId), ruleDecl))
            {
                continue;
            }

            rulePolicyExtractor.Extract(ruleDecl, ruleId);
            CompileRuleGuard(guardCompiler, ruleDecl, ruleId, GlobalGuardScope);
            RecordVirtualRule(ruleDecl, ruleId);

            // An operator entry's right-hand side names the rule its table reads
            // operands with; the table, not an LL production, parses the entry.
            if (symbols.OPSpecByTargetRuleName.ContainsKey(nameTextId))
            {
                continue;
            }

            if (ruleDecl.RhsExpr is null)
            {
                LowerEmptyVirtualRule(ruleDecl, ruleId);
                continue;
            }

            ebnfToBnfLowerer.LowerRuleEbnf(ruleDecl, ruleId);
        }
    }

    private void ResolveSoftTokens()
    {
        foreach (var (baseRef, tokens) in symbols.SoftGroups)
        {
            var baseToken = baseRef switch
            {
                AstTokenRef tokenRef => resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span),
                AstStringRef stringRef => resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span),
                _ => new TokenId(-1)
            };

            if (baseToken.Value < 0 || baseRef is not (AstTokenRef or AstStringRef))
            {
                ctx.Diags.Error(baseRef.Span, "SOFT_BAD_ARG", "@soft expects the token its words stand in for, such as @soft($Identifier).");
                continue;
            }

            foreach (var token in tokens)
            {
                grammarModel.SoftTokens.Set(token.Value, baseToken.Value);
            }
        }
    }

    private void RecordVirtualRule(AstRuleDecl ruleDecl, RuleId ruleId)
    {
        var attr = ruleDecl.Attrs.FirstOrDefault(a => a.Name == AstAttrName.Virtual);
        if (attr is null)
        {
            return;
        }

        if (ruleDecl.Guard is null)
        {
            ctx.Diags.Error(attr.Span, "VIRTUAL_RULE_UNGUARDED", "A @virtual rule is chosen by its @guard alone, so it must declare one.");
            return;
        }

        grammarModel.VirtualRules.Add(ruleId.Value);
    }

    // An empty rule body is otherwise a placeholder with no productions; a
    // @virtual rule's empty body is instead the empty string, matched whenever
    // its guard holds.
    private void LowerEmptyVirtualRule(AstRuleDecl ruleDecl, RuleId ruleId)
    {
        if (!grammarModel.VirtualRules.Contains(ruleId.Value))
        {
            return;
        }

        grammarModel.BnfRules.Add(new(
            ruleId,
            [new([new(SymbolKind.Epsilon, 0, ruleDecl.Span)], ruleDecl.Span)],
            ruleDecl.Span));
    }

    // A rule-level `@guard` is resolved against the grammar's rules. An
    // `@attach` rule's guard also asks the level first (RDPG-ANALYSIS-021(1)).
    private void CompileRuleGuard(GuardCompiler guardCompiler, AstRuleDecl ruleDecl, RuleId ruleId, OPSpecId scope)
    {
        if (grammarModel.RuleLevels.TryGetValue(ruleId.Value, out var level))
        {
            var span = ruleDecl.Attrs.First(attr => attr.Name == AstAttrName.Attach).Span;
            grammarModel.RuleGuardPlans.Set(ruleId.Value, guardCompiler.RequestLevelGuardPlan(level, span, ruleDecl.Guard, scope));
            return;
        }

        if (ruleDecl.Guard is null)
        {
            return;
        }

        grammarModel.RuleGuardPlans.Set(ruleId.Value, guardCompiler.RequestGuardPlan(ruleDecl.Guard, scope));
    }
}


