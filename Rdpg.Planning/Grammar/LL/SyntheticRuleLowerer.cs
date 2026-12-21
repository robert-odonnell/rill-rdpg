using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.LL;

public sealed class SyntheticRuleLowerer(GrammarModel grammarModel, IInterner interner)
{
    private readonly SynthFactory synthFactory = new(interner, grammarModel);

    public RuleId LowerGroup(
        AstLLExpr expr,
        RuleId ownerRule,
        AstIdentifier ownerName,
        int sourceNodeId,
        SourceSpan sourceSpan,
        OPSpecId? opScope,
        Action<AstLLPrimary, RuleId, AstIdentifier, OPSpecId?, List<BnfProductionSymbol>> lowerPrimaryIntoSymbols)
    {
        return LowerExpressionSynth(
            expr,
            ownerRule,
            ownerName,
            SynthKind.Group,
            sourceNodeId,
            sourceSpan,
            opScope,
            lowerPrimaryIntoSymbols,
            addRecursiveReference: false,
            markOptional: false,
            markGuardedOptional: false,
            markRepeat: false,
            appendEpsilonProduction: false);
    }

    public RuleId LowerOptional(
        AstLLExpr expr,
        RuleId ownerRule,
        AstIdentifier ownerName,
        int sourceNodeId,
        SourceSpan sourceSpan,
        bool guarded,
        OPSpecId? opScope,
        Action<AstLLPrimary, RuleId, AstIdentifier, OPSpecId?, List<BnfProductionSymbol>> lowerPrimaryIntoSymbols)
    {
        return LowerExpressionSynth(
            expr,
            ownerRule,
            ownerName,
            SynthKind.Optional,
            sourceNodeId,
            sourceSpan,
            opScope,
            lowerPrimaryIntoSymbols,
            addRecursiveReference: false,
            markOptional: true,
            markGuardedOptional: guarded,
            markRepeat: false,
            appendEpsilonProduction: true);
    }

    public RuleId LowerRepeat(
        AstLLExpr expr,
        RuleId ownerRule,
        AstIdentifier ownerName,
        int sourceNodeId,
        SourceSpan sourceSpan,
        OPSpecId? opScope,
        Action<AstLLPrimary, RuleId, AstIdentifier, OPSpecId?, List<BnfProductionSymbol>> lowerPrimaryIntoSymbols)
    {
        return LowerExpressionSynth(
            expr,
            ownerRule,
            ownerName,
            SynthKind.Repeat,
            sourceNodeId,
            sourceSpan,
            opScope,
            lowerPrimaryIntoSymbols,
            addRecursiveReference: true,
            markOptional: false,
            markGuardedOptional: false,
            markRepeat: true,
            appendEpsilonProduction: true);
    }

    public RuleId LowerSplit(
        AstLLExpr expr,
        RuleId ownerRule,
        AstIdentifier ownerName,
        int sourceNodeId,
        SourceSpan sourceSpan,
        SplitModeId splitModeId,
        OPSpecId? opScope,
        Action<AstLLPrimary, RuleId, AstIdentifier, OPSpecId?, List<BnfProductionSymbol>> lowerPrimaryIntoSymbols)
    {
        var ruleId = LowerExpressionSynth(
            expr,
            ownerRule,
            ownerName,
            SynthKind.Group,
            sourceNodeId,
            sourceSpan,
            opScope,
            lowerPrimaryIntoSymbols,
            addRecursiveReference: false,
            markOptional: false,
            markGuardedOptional: false,
            markRepeat: false,
            appendEpsilonProduction: false);

        if (splitModeId.Value >= 0)
        {
            grammarModel.RuleSplitScopes.Set(ruleId.Value, splitModeId);
        }

        return ruleId;
    }

    private RuleId LowerExpressionSynth(
        AstLLExpr expr,
        RuleId ownerRule,
        AstIdentifier ownerName,
        SynthKind kind,
        int sourceNodeId,
        SourceSpan sourceSpan,
        OPSpecId? opScope,
        Action<AstLLPrimary, RuleId, AstIdentifier, OPSpecId?, List<BnfProductionSymbol>> lowerPrimaryIntoSymbols,
        bool addRecursiveReference,
        bool markOptional,
        bool markGuardedOptional,
        bool markRepeat,
        bool appendEpsilonProduction)
    {
        var ownerNameTextId = ownerName.TextId;
        // The rule is global wherever it is made. An entry's guard passes the
        // entry on only so that a guard inside the rule names that entry's
        // patterns (RDPG-GRAMMAR-016(5)).
        var synthRule = synthFactory.GetOrCreateSynth(ownerRule, ownerNameTextId, kind, sourceNodeId, sourceSpan);

        if (grammarModel.BnfRules.Any(br => br.Rule.Value == synthRule.Value))
        {
            return synthRule;
        }

        var localProds = new List<BnfProduction>();

        foreach (var seq in expr.Alts)
        {
            var localSyms = new List<BnfProductionSymbol>();
            foreach (var prim in seq.Items)
            {
                lowerPrimaryIntoSymbols(prim, synthRule, ownerName, opScope, localSyms);
            }

            if (localSyms.Count == 0)
            {
                localSyms.Add(new(SymbolKind.Epsilon, 0, seq.Span));
            }

            if (addRecursiveReference)
            {
                localSyms.Add(new(SymbolKind.NonTerminal, synthRule.Value, sourceSpan));
            }

            localProds.Add(new([.. localSyms], seq.Span));
        }

        if (appendEpsilonProduction)
        {
            var epsSyms = new List<BnfProductionSymbol> { new(SymbolKind.Epsilon, 0, sourceSpan) };
            localProds.Add(new([.. epsSyms], sourceSpan));
        }

        grammarModel.BnfRules.Add(new(synthRule, [.. localProds], sourceSpan));

        if (markGuardedOptional)
        {
            grammarModel.GuardedOptionalRules.Add(synthRule.Value);
        }

        if (markOptional && !grammarModel.OptionalRules.Contains(synthRule.Value))
        {
            grammarModel.OptionalRules.Add(synthRule.Value);
        }

        if (markRepeat && !grammarModel.RepeatRules.Contains(synthRule.Value))
        {
            grammarModel.RepeatRules.Add(synthRule.Value);
        }

        return synthRule;
    }
}


