using Rdpg.Core.Emit;

namespace Rdpg.Planning.Emit;

internal sealed class EmitTokensSectionBuilder(EmitBuildContext context)
{
    public EmitTokensTable BuildTokensTable()
    {
        var plan = context.ParserPlan;
        var tokens = plan.TokenKindIds
            .Select((kind, index) => new EmitToken(index, context.Interner.Get(kind)))
            .ToList();
        return new EmitTokensTable(
            tokens,
            [.. context.ParserPlan.SoftTokens.Select(soft => new EmitSoftToken(soft.Token, soft.Base))]);
    }

    public EmitNameTable BuildNameTable()
    {
        return new EmitNameTable(
            [.. context.ParserPlan.RuleIds.Select((name, index) => new EmitRuleName(index, context.Interner.Get(name), context.ParserPlan.SyntheticRules[index]))],
            [.. context.ParserPlan.OPScopeTargetIds.Select((name, index) => new EmitOPScopeName(index, context.Interner.Get(name)))],
            [.. context.ParserPlan.HostNodeNameIds.Select(context.Interner.Get)],
            context.ParserPlan.StartRule);
    }

    public EmitTokenSetsTable BuildTokenSetsTable()
    {
        var plan = context.ParserPlan;
        var tokenSets = plan.TokenSets
            .Select((set, index) => new EmitTokenSet(index, [.. set.Tokens.Select(t => t.Value)]))
            .Concat(plan.RecoveryTokenSets.Select((set, index) => new EmitTokenSet(plan.TokenSets.Length + index, [.. set.Tokens])))
            .ToList();
        return new EmitTokenSetsTable(tokenSets);
    }

    public EmitSplitPoliciesTable BuildSplitPoliciesTable()
    {
        var modes = context.ParserPlan.SplitModes
            .OrderBy(mode => mode.ModeId.Value)
            .Select(mode => new EmitSplitMode(mode.ModeId.Value, context.Interner.Get(mode.NameTextId)))
            .ToArray();
        var mappings = context.ParserPlan.SplitMappings
            .OrderBy(mapping => mapping.ModeId.Value)
            .ThenBy(mapping => mapping.CompositeToken.Value)
            .Select(mapping => new EmitSplitMapping(
                mapping.ModeId.Value,
                mapping.CompositeToken.Value,
                [.. mapping.Parts.Select(part => part.Value)],
                [.. mapping.PartWidths]))
            .ToArray();
        return new EmitSplitPoliciesTable(modes, mappings);
    }
}
