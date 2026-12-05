using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class PlanProductionOperationEmitter(PlanBuildContext context, PlanSpecialRuleBuilder specialRuleBuilder)
{
    public List<PlanOperation> Build(BnfProduction production, int? skipTrailingSelfRuleId = null)
    {
        var operations = new List<PlanOperation>();
        var count = production.Symbols.Count;
        for (var i = 0; i < count; i++)
        {
            var symbol = production.Symbols[i];
            if (skipTrailingSelfRuleId.HasValue
                && i == count - 1
                && symbol.Kind == SymbolKind.NonTerminal
                && symbol.Id == skipTrailingSelfRuleId.Value)
            {
                break;
            }
            if (symbol.Kind == SymbolKind.Terminal && i + 1 < count)
            {
                var next = production.Symbols[i + 1];
                if (TryCollapseOptionalToken(symbol, next, out var optional))
                {
                    if (operations.Count == 0 || !IsSameOptional(operations[^1], optional))
                    {
                        operations.Add(optional);
                    }
                    i++;
                    continue;
                }
            }
            if (TryMapSymbol(symbol, out var op))
            {
                if (op is PlanLoop loop && operations.Count > 0 && operations[^1] is PlanLoop prevLoop && prevLoop.Rule.Value == loop.Rule.Value)
                {
                    continue;
                }
                if (op is not null)
                {
                    operations.Add(op);
                }
            }
        }
        return operations;
    }

    private bool TryMapSymbol(BnfProductionSymbol symbol, out PlanOperation? operation)
    {
        operation = default;
        switch (symbol.Kind)
        {
            case SymbolKind.Terminal:
                operation = new PlanExpectTok(new(symbol.Id));
                return true;
            case SymbolKind.NonTerminal:
                if (TryBuildSpecializedNonTerminal(symbol, out operation))
                {
                    return true;
                }
                var rule = context.GrammarModel.Rules[symbol.Id];
                var kind = rule.Scope == RuleScope.OPLocal ? PlanCallKind.OPLocalRule : PlanCallKind.GlobalRule;
                operation = new PlanCallRule(new(symbol.Id), kind, rule.OPScope);
                return true;
            default:
                return false;
        }
    }

    private bool TryBuildSpecializedNonTerminal(BnfProductionSymbol symbol, out PlanOperation? operation)
    {
        operation = default;
        if (context.RepeatRules.Contains(symbol.Id)
            && context.BnfByRule.TryGetValue(symbol.Id, out var repeatRule)
            && specialRuleBuilder.TryBuildRepeatLoop(repeatRule, out var loop))
        {
            operation = loop;
            return true;
        }
        if (context.OptionalRules.Contains(symbol.Id)
            && context.BnfByRule.TryGetValue(symbol.Id, out var optionalRule)
            && specialRuleBuilder.TryBuildOptional(optionalRule, out var optional))
        {
            operation = optional;
            return true;
        }
        return false;
    }

    private bool TryCollapseOptionalToken(BnfProductionSymbol token, BnfProductionSymbol next, out PlanOperation optional)
    {
        optional = default!;
        if (token.Kind != SymbolKind.Terminal || next.Kind != SymbolKind.NonTerminal)
        {
            return false;
        }

        if (!context.OptionalRules.Contains(next.Id) || !context.BnfByRule.TryGetValue(next.Id, out var optionalRule))
        {
            return false;
        }
        var tokenId = token.Id;
        var hasEpsilon = false;
        var hasTokenBody = false;
        for (var pi = 0; pi < optionalRule.Productions.Count; pi++)
        {
            var prod = optionalRule.Productions[pi];
            if (PlanProductionFacts.IsEpsilonProd(context.GrammarModel, prod))
            {
                hasEpsilon = true;
                continue;
            }
            if (prod.Symbols.Count != 1)
            {
                return false;
            }
            var symbol = prod.Symbols[0];
            if (symbol.Kind != SymbolKind.Terminal || symbol.Id != tokenId)
            {
                return false;
            }
            hasTokenBody = true;
        }
        if (!hasEpsilon || !hasTokenBody)
        {
            return false;
        }
        return specialRuleBuilder.TryBuildOptional(optionalRule, out optional);
    }

    private static bool IsSameOptional(PlanOperation operation, PlanOperation other)
    {
        return TryGetOptionalRuleId(operation, out var existing) && TryGetOptionalRuleId(other, out var otherRule) && existing == otherRule;
    }

    private static bool TryGetOptionalRuleId(PlanOperation operation, out int ruleId)
    {
        if (operation is PlanOptionalRule optional)
        {
            ruleId = optional.Rule.Value;
            return true;
        }
        ruleId = -1;
        return false;
    }
}



