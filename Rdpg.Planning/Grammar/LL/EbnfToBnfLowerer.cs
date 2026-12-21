using Rdpg.Core.Diag;
using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.LL;

public sealed class EbnfToBnfLowerer(
    GrammarModel grammarModel,
    SymbolResolver resolver,
    DiagSink diags,
    SyntheticRuleLowerer syntheticRuleLowerer,
    Func<AstGuard, OPSpecId?, int>? requestGuardPlan = null)
{
    public void LowerRuleEbnf(in AstRuleDecl rd, RuleId ruleId, OPSpecId? opScope = null)
    {
        if (rd.RhsExpr is null)
        {
            return;
        }

        var expr = rd.RhsExpr;
        var localProds = new List<BnfProduction>();

        foreach (var seq in expr.Alts)
        {
            var localSyms = new List<BnfProductionSymbol>();

            foreach (var prim in seq.Items)
            {
                LowerPrimaryIntoSymbols(prim, ruleId, rd.Name, opScope, localSyms);
            }

            if (localSyms.Count == 0)
            {
                localSyms.Add(new(SymbolKind.Epsilon, 0, seq.Span));
            }

            localProds.Add(new([.. localSyms], seq.Span));
        }

        grammarModel.BnfRules.Add(new(ruleId, [.. localProds], rd.Span));
    }

    // A guard's parenthesised @try argument becomes a synthetic rule of its own,
    // named after the guard node since no rule owns it.
    public RuleId LowerGuardGroup(AstGroupRef group, IInterner interner, OPSpecId? opScope)
    {
        var ownerName = new AstIdentifier(group.NodeId, group.Span, interner.Intern($"guard{group.NodeId}"));
        return syntheticRuleLowerer.LowerGroup(
            group.Expr,
            new RuleId(-1),
            ownerName,
            group.NodeId,
            group.Span,
            opScope,
            LowerPrimaryIntoSymbols);
    }

    private void LowerPrimaryIntoSymbols(
        AstLLPrimary prim,
        RuleId ownerRule,
        AstIdentifier ownerName,
        OPSpecId? opScope,
        List<BnfProductionSymbol> outSyms)
    {
        switch (prim)
        {
            case AstRefPrimary refPrimary:
                LowerRefAsBnfSym(refPrimary.Ref, outSyms, opScope);
                break;

            case AstGroupPrimary groupPrimary:
                var groupRule = syntheticRuleLowerer.LowerGroup(
                    groupPrimary.Expr,
                    ownerRule,
                    ownerName,
                    prim.NodeId,
                    prim.Span,
                    opScope,
                    LowerPrimaryIntoSymbols);
                outSyms.Add(new(SymbolKind.NonTerminal, groupRule.Value, prim.Span));
                break;

            case AstOptionalPrimary optPrimary:
                var optRule = syntheticRuleLowerer.LowerOptional(
                    optPrimary.Expr,
                    ownerRule,
                    ownerName,
                    prim.NodeId,
                    prim.Span,
                    optPrimary.Guarded,
                    opScope,
                    LowerPrimaryIntoSymbols);
                outSyms.Add(new(SymbolKind.NonTerminal, optRule.Value, prim.Span));
                break;

            case AstRepeatPrimary repeatPrimary:
                var repRule = syntheticRuleLowerer.LowerRepeat(
                    repeatPrimary.Expr,
                    ownerRule,
                    ownerName,
                    prim.NodeId,
                    prim.Span,
                    opScope,
                    LowerPrimaryIntoSymbols);
                outSyms.Add(new(SymbolKind.NonTerminal, repRule.Value, prim.Span));
                break;

            case AstSplitPrimary splitPrimary:
                var splitMode = resolver.ResolveSplitMode(splitPrimary.Mode.TextId, splitPrimary.Mode.Span);
                var splitRule = syntheticRuleLowerer.LowerSplit(
                    splitPrimary.Expr,
                    ownerRule,
                    ownerName,
                    prim.NodeId,
                    prim.Span,
                    splitMode,
                    opScope,
                    LowerPrimaryIntoSymbols);
                outSyms.Add(new(SymbolKind.NonTerminal, splitRule.Value, prim.Span));
                break;

            // The guarded expression is a rule rdpg makes, with the guard as
            // its rule guard: every decision that could enter it asks the
            // guard first, and it has no name of its own (RDPG-GRAMMAR-013).
            case AstWhenPrimary whenPrimary:
                var whenRule = syntheticRuleLowerer.LowerSplit(
                    whenPrimary.Expr,
                    ownerRule,
                    ownerName,
                    prim.NodeId,
                    prim.Span,
                    new SplitModeId(-1),
                    opScope,
                    LowerPrimaryIntoSymbols);
                if (requestGuardPlan is not null)
                {
                    grammarModel.RuleGuardPlans.Set(whenRule.Value, requestGuardPlan(whenPrimary.Guard, opScope));
                }

                outSyms.Add(new(SymbolKind.NonTerminal, whenRule.Value, prim.Span));
                break;
        }
    }

    private void LowerRefAsBnfSym(AstRef rf, List<BnfProductionSymbol> outSyms, OPSpecId? opScope = null)
    {
        switch (rf)
        {
            case AstTokenRef tokenRef:
                var tok = resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span);
                outSyms.Add(new(SymbolKind.Terminal, tok.Value, tokenRef.Span));
                break;

            case AstStringRef stringRef:
                var litTok = resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span);
                outSyms.Add(new(SymbolKind.Terminal, litTok.Value, stringRef.Span));
                break;

            case AstRuleRef ruleRef:
                var rid = resolver.ResolveRuleGlobal(ruleRef.Identifier.TextId, ruleRef.Span);
                outSyms.Add(new(SymbolKind.NonTerminal, rid.Value, ruleRef.Span));
                break;

            // Only an operator entry's guard names patterns (RDPG-GRAMMAR-016(5)).
            case AstPatternRef patternRef:
                diags.Error(patternRef.Span, "LL_BAD_REF",
                    "A pattern reference (%name) belongs in an operator entry's guard; a production names the @pattern rule as a rule, without '%'.");
                break;
        }
    }
}


