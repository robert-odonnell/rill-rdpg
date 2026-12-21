using Rdpg.Core.Ast;
using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class PlanProgramFinalizer
{
    public ParserPlan Plan(PlanBuildContext ctx)
    {
        var model = ctx.GrammarModel;

        // Built first: a decision can intern a coverage token set, which must be
        // in the table copied below.
        PlanGrammarRule[] guardGrammarRules = [.. BuildGuardGrammarRules(ctx)];
        return new(
            [..ctx.Functions],
            [..ctx.TokenSets.Sets],
            [..ctx.RuleStartSetIds.Select(kvp => new PlanRuleStartSet(new(kvp.Key), kvp.Value))],
            [..ctx.PrattExprs],
            [..ctx.PrattTables],
            [..model.RecoveryTokenSets],
            [..model.RecoveryRuleSets],
            [..model.GuardPlans],
            [..model.GuardPatternDispatchTable],
            guardGrammarRules,
            [..model.ReachableRules],
            [..model.GuardRequiredPlans],
            [..model.GuardRequiredRules],
            [..model.SplitModes.Select(mode => new PlanSplitMode(mode.Id, mode.NameTextId)).OrderBy(mode => mode.ModeId.Value)],
            [..ctx.Analysis.SplitMappings.Select(mapping => new PlanSplitMapping(
                mapping.Mode,
                mapping.CompositeToken,
                [.. mapping.Parts],
                [.. mapping.PartWidths])).OrderBy(mapping => mapping.ModeId.Value).ThenBy(mapping => mapping.CompositeToken.Value)],
            [..model.Tokens.Select(t => t.KindNameTextId)],
            [..model.Rules.Select(r => r.NameTextId)],
            [..model.Rules.Select(r => new PlanRuleCallMetadata(r.Scope == RuleScope.OPLocal ? PlanCallKind.OPLocalRule : PlanCallKind.GlobalRule, r.OPScope))],
            [..model.OPSpecs.Select(s => s.TargetRuleNameTextId)],
            [..model.SoftTokens.OrderBy(soft => soft.Key).Select(soft => new PlanSoftToken(soft.Key, soft.Value))],
            [..model.HostNodes.Select(node => node.NameTextId)],
            [..model.Rules.Select(r => r.Synthetic)],
            model.RulePolicies.Where(policy => policy.IsStart).Select(policy => policy.Rule.Value).DefaultIfEmpty(-1).First());
    }

    private static IEnumerable<PlanGrammarRule> BuildGuardGrammarRules(PlanBuildContext ctx)
    {
        var GrammarModel = ctx.GrammarModel;
        foreach (var bnfRule in GrammarModel.BnfRules)
        {
            if (GrammarModel.GuardRequiredRules.Count > 0 && !GrammarModel.GuardRequiredRules.Contains(bnfRule.Rule.Value))
            {
                continue;
            }
            var productions = new List<PlanGrammarProduction>(bnfRule.Productions.Count);
            for (var prodIndex = 0; prodIndex < bnfRule.Productions.Count; prodIndex++)
            {
                var production = bnfRule.Productions[prodIndex];
                var symbols = new List<PlanGrammarSymbol>(production.Symbols.Count);
                for (var symIndex = 0; symIndex < production.Symbols.Count; symIndex++)
                {
                    var symbol = production.Symbols[symIndex];
                    var kind = symbol.Kind switch
                    {
                        SymbolKind.Terminal => PlanGrammarSymbolKind.Terminal,
                        SymbolKind.NonTerminal => PlanGrammarSymbolKind.NonTerminal,
                        _ => PlanGrammarSymbolKind.Epsilon
                    };
                    symbols.Add(new PlanGrammarSymbol(kind, symbol.Id));
                }
                productions.Add(new PlanGrammarProduction([..symbols]));
            }
            PlanDispatchPlan? decision = null;
            if (bnfRule.Productions.Count > 1 && ctx.DecisionByRule.TryGetValue(bnfRule.Rule.Value, out var plan))
            {
                var cases = Enumerable.Range(0, bnfRule.Productions.Count)
                    .Select(index => new PlanDecisionCase(index, []))
                    .ToList();
                decision = ((PlanDispatch)ctx.DecisionPlanner.BuildDecisionOp(plan, cases)).Plan;
            }

            var splitModeId = GrammarModel.RuleSplitScopes.TryGetValue(bnfRule.Rule.Value, out var splitMode) ? splitMode.Value : -1;
            var sealLevel = GrammarModel.RuleLevels.TryGetValue(bnfRule.Rule.Value, out var level) ? level : (int?)null;
            yield return new PlanGrammarRule(bnfRule.Rule, [..productions], decision, splitModeId, GrammarModel.SealedRules.Contains(bnfRule.Rule.Value), sealLevel);
        }
    }
}



