using Rdpg.Core.Ast;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;

namespace Rdpg.Planning.Plan;

public sealed class PlanSpecialRuleBuilder(PlanBuildContext ctx, StartSetBuilder startSetBuilder)
{
    public bool TryBuildRepeatLoop(BnfRule bnfRule, out PlanLoop loop)
    {
        loop = default!;
        var ruleId = bnfRule.Rule.Value;
        var epsilonIndex = -1;
        var bodyCases = new List<PlanDecisionCase>();
        var bodyProductions = new List<BnfProduction>();
        var emitter = new PlanProductionOperationEmitter(ctx, this);
        for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
        {
            var prod = bnfRule.Productions[pi];
            if (PlanProductionFacts.IsEpsilonProd(ctx.GrammarModel, prod))
            {
                epsilonIndex = pi;
                continue;
            }
            if (!PlanProductionFacts.EndsWithSelfCall(ctx.GrammarModel, prod, ruleId))
            {
                return false;
            }
            var ops = emitter.Build(prod, ruleId);
            bodyCases.Add(new(pi, PlanCaseActionPipeline.Materialize(ops, PlanCaseContext.LoopCase)));
            bodyProductions.Add(prod);
        }
        if (epsilonIndex < 0 || bodyCases.Count == 0)
        {
            return false;
        }
        if (!ctx.DecisionByRule.TryGetValue(ruleId, out var plan) || plan.Kind == LLDecisionKind.Guarded)
        {
            return false;
        }
        var entries = ctx.DecisionPlanner.ExtractDecisionEntries(plan);
        var lookaheadEntries = ctx.DecisionPlanner.ExtractDecisionLookaheadEntries(plan);
        var bodyEntries = entries.Where(e => e.ProdIndex != epsilonIndex).ToList();
        var bodyLookaheadEntries = lookaheadEntries
            .Where(e => e.ProdIndex != epsilonIndex)
            .ToList();
        var exitLookaheadEntries = lookaheadEntries
            .Where(e => e.ProdIndex == epsilonIndex)
            .ToList();
        if (bodyEntries.Count == 0)
        {
            if (bodyLookaheadEntries.Count == 0)
            {
                bodyEntries = ctx.DecisionPlanner.BuildFallbackEntriesFromFirstTokens(
                    bnfRule,
                    epsilonIndex,
                    ctx.StartTokenResolver);
            }
        }
        var startTokens = ctx.TokenSets.NormalizeTokens(
            bodyEntries.Select(e => e.Lookahead)
                .Concat(bodyLookaheadEntries.Select(e => e.Lookahead[0])));
        var stopTokens = entries.Where(e => e.ProdIndex == epsilonIndex).Select(e => e.Lookahead).ToList();
        stopTokens = PlanProductionFacts.PruneStopTokens(stopTokens, startTokens);
        var recoveryCall = TryBuildRepeatRecoveryCall(bodyProductions, ruleId);
        if (recoveryCall is not null && TryFindEndOfInputToken(out var endOfInput))
            stopTokens.Add(endOfInput);
        var stopSetId = ctx.TokenSets.Intern(stopTokens);
        loop = new(
            new(ruleId),
            [..bodyEntries],
            [..bodyLookaheadEntries],
            [..exitLookaheadEntries],
            [..bodyCases],
            stopSetId,
            recoveryCall);
        return true;
    }

    private bool TryFindEndOfInputToken(out TokenId token)
    {
        foreach (var candidate in ctx.GrammarModel.Tokens)
        {
            if (candidate.Key is AstTokenIdentKey identifier &&
                string.Equals(
                    ctx.Interner.Get(identifier.Identifier.TextId),
                    "EndOfInput",
                    StringComparison.Ordinal))
            {
                token = candidate.Id;
                return true;
            }
        }

        token = default;
        return false;
    }

    private PlanCallRule? TryBuildRepeatRecoveryCall(
        IReadOnlyList<BnfProduction> bodyProductions,
        int repeatRuleId)
    {
        RuleId? elementRule = null;
        foreach (var production in bodyProductions)
        {
            if (production.Symbols.Count != 2 ||
                production.Symbols[0] is not
                {
                    Kind: SymbolKind.NonTerminal
                } element ||
                production.Symbols[1] is not
                {
                    Kind: SymbolKind.NonTerminal,
                    Id: var selfRule
                } ||
                selfRule != repeatRuleId)
            {
                return null;
            }

            if (elementRule is { } existing && existing.Value != element.Id)
                return null;
            elementRule = new RuleId(element.Id);
        }

        if (elementRule is not { } rule ||
            !ctx.GrammarModel.RulePolicies.Any(policy =>
                policy.Rule == rule && policy.RecoverTokens.Count > 0))
        {
            return null;
        }

        var symbol = ctx.GrammarModel.Rules[rule.Value];
        var kind = symbol.Scope == RuleScope.OPLocal
            ? PlanCallKind.OPLocalRule
            : PlanCallKind.GlobalRule;
        return new PlanCallRule(rule, kind, symbol.OPScope);
    }

    public bool TryBuildOptional(BnfRule bnfRule, out PlanOperation optional)
    {
        optional = default!;
        var ruleId = bnfRule.Rule.Value;
        var epsIndex = -1;
        var bodyNonTerminal = -1;
        var emitter = new PlanProductionOperationEmitter(ctx, this);
        var bodyCases = new List<PlanDecisionCase>();
        BnfProduction? bodyProd = null;
        var bodyProdIndex = -1;
        for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
        {
            var prod = bnfRule.Productions[pi];
            if (PlanProductionFacts.IsEpsilonProd(ctx.GrammarModel, prod))
            {
                epsIndex = pi;
                continue;
            }
            var ops = emitter.Build(prod);
            bodyCases.Add(new(pi, PlanCaseActionPipeline.Materialize(ops, PlanCaseContext.OptionalCase)));
            if (bodyCases.Count == 1 && PlanProductionFacts.TryGetSingleNonTerminal(ctx.GrammarModel, prod, out var bodyRule))
            {
                bodyNonTerminal = bodyRule;
            }
            else if (bodyCases.Count > 1)
            {
                bodyNonTerminal = -1;
            }

            if (bodyCases.Count == 1)
            {
                bodyProd = prod;
                bodyProdIndex = pi;
            }
        }
        if (epsIndex < 0 || bodyCases.Count == 0)
        {
            return false;
        }
        if (!ctx.DecisionByRule.TryGetValue(ruleId, out var plan))
        {
            return false;
        }
        // A start-set test cannot consult a guard: an optional that guards
        // decide stays a rule of its own, called like any other.
        if (plan.Kind == LLDecisionKind.Guarded)
        {
            return false;
        }
        var entries = ctx.DecisionPlanner.ExtractDecisionEntries(plan);
        var bodyEntries = entries.Where(e => e.ProdIndex != epsIndex).ToList();
        if (bodyEntries.Count == 0 && bodyCases.Count > 1)
        {
            bodyEntries = ctx.DecisionPlanner.BuildFallbackEntriesFromFirstTokens(bnfRule, epsIndex, ctx.StartTokenResolver);
        }
        var startTokens = ctx.TokenSets.NormalizeTokens(bodyEntries.Select(e => e.Lookahead));
        if (startTokens.Length == 0 && bodyNonTerminal >= 0)
        {
            startTokens = ctx.StartTokenResolver.GetRuleStartTokens(bodyNonTerminal);
        }
        if (startTokens.Length == 0 && bodyProdIndex >= 0)
        {
            startTokens = ctx.StartTokenResolver.GetProdStartTokens(bodyProd!);
        }
        if (startTokens.Length == 0)
        {
            startTokens = ctx.StartTokenResolver.CollectStartTokensFromBodies(bnfRule, epsIndex);
        }
        if (bodyCases.Count == 1)
        {
            if (bodyNonTerminal >= 0 && TryMatchListRule(bodyNonTerminal, out var listElemRule, out var listSep))
            {
                var elemKind = ResolveCallKind(listElemRule, new(ruleId));
                var elemOpScope = ctx.GrammarModel.Rules[listElemRule].OPScope;
                var startSetId = startSetBuilder.GetStartSetId(ctx, listElemRule);
                optional = new PlanOptionalExprList(new(ruleId), new(listElemRule), new(listSep), startSetId, elemKind, elemOpScope);
                return true;
            }
            if (bodyProdIndex >= 0 && TryMatchExprListFromProd(bodyProd!, out var elemRule, out var sepToken))
            {
                var elemKind = ResolveCallKind(elemRule, new(ruleId));
                var elemOpScope = ctx.GrammarModel.Rules[elemRule].OPScope;
                var startSetId = startSetBuilder.GetStartSetId(ctx, elemRule);
                optional = new PlanOptionalExprList(new(ruleId), new(elemRule), new(sepToken), startSetId, elemKind, elemOpScope);
                return true;
            }
        }
        if (bodyCases.Count == 1 && bodyNonTerminal >= 0)
        {
            var startSetId = startSetBuilder.GetStartSetId(ctx, bodyNonTerminal);
            var exprKind = ResolveCallKind(bodyNonTerminal, new(ruleId));
            var exprOpScope = ctx.GrammarModel.Rules[bodyNonTerminal].OPScope;
            if (startSetId >= 0)
            {
                optional = new PlanOptionalExpr(new(ruleId), new(bodyNonTerminal), startSetId, exprKind, exprOpScope);
                return true;
            }
            optional = new PlanOptionalEmptyOr(new(ruleId), new(bodyNonTerminal));
            return true;
        }
        var startSet = ctx.TokenSets.Intern(startTokens);
        if (bodyCases.Count == 1)
        {
            bodyEntries = [];
        }
        optional = new PlanOptionalTokens(new(ruleId), startSet, [..bodyEntries], [..bodyCases]);
        return true;
    }

    private bool TryMatchExprListFromProd(BnfProduction bodyProduction, out int elemRuleId, out int sepTokenId)
    {
        elemRuleId = -1;
        sepTokenId = -1;
        if (bodyProduction.Symbols.Count != 2)
        {
            return false;
        }
        var first = bodyProduction.Symbols[0];
        var second = bodyProduction.Symbols[1];
        if (first.Kind != SymbolKind.NonTerminal || second.Kind != SymbolKind.NonTerminal)
        {
            return false;
        }
        var elemRule = first.Id;
        var repRuleId = second.Id;
        if (!ctx.RepeatRules.Contains(repRuleId) || !ctx.BnfByRule.TryGetValue(repRuleId, out var repRule))
        {
            return false;
        }
        if (!TryMatchRepeatSeparator(repRule, elemRule, repRuleId, out sepTokenId))
        {
            return false;
        }
        elemRuleId = elemRule;
        return true;
    }

    private bool TryMatchListRule(int listRuleId, out int elemRuleId, out int sepTokenId)
    {
        elemRuleId = -1;
        sepTokenId = -1;
        if (!ctx.BnfByRule.TryGetValue(listRuleId, out var listRule) || listRule.Productions.Count == 0)
        {
            return false;
        }
        var bodyProd = listRule.Productions[0];
        return TryMatchExprListFromProd(bodyProd, out elemRuleId, out sepTokenId);
    }

    private bool TryMatchRepeatSeparator(BnfRule repRule, int elemRuleId, int repRuleId, out int sepTokenId)
    {
        sepTokenId = -1;
        BnfProduction? bodyProd = null;
        for (var pi = 0; pi < repRule.Productions.Count; pi++)
        {
            var prod = repRule.Productions[pi];
            if (PlanProductionFacts.IsEpsilonProd(ctx.GrammarModel, prod))
            {
                continue;
            }

            if (bodyProd != null)
            {
                return false;
            }

            bodyProd = prod;
        }
        if (bodyProd is null || bodyProd.Symbols.Count != 3)
        {
            return false;
        }
        var sym0 = bodyProd.Symbols[0];
        var sym1 = bodyProd.Symbols[1];
        var sym2 = bodyProd.Symbols[2];
        if (sym0.Kind != SymbolKind.Terminal || sym1.Kind != SymbolKind.NonTerminal || sym2.Kind != SymbolKind.NonTerminal)
        {
            return false;
        }
        if (sym1.Id != elemRuleId || sym2.Id != repRuleId)
        {
            return false;
        }
        sepTokenId = sym0.Id;
        return true;
    }

    private PlanCallKind ResolveCallKind(int calleeRuleId, RuleId callerRuleId)
    {
        var callee = ctx.GrammarModel.Rules[calleeRuleId];
        if (callee.Scope != RuleScope.OPLocal)
        {
            return PlanCallKind.GlobalRule;
        }
        var caller = ctx.GrammarModel.Rules[callerRuleId.Value];
        return callee.OPScope == caller.OPScope ? PlanCallKind.OPLocalRule : PlanCallKind.GlobalRule;
    }
}



