using Rdpg.Core.Ast;
using Rdpg.Planning.Grammar.LL;
using Rdpg.Planning.Grammar.Recovery;
using Rdpg.Planning.Grammar.Validation;

namespace Rdpg.Planning.Grammar;

public sealed class SymbolCollectionPass
{
    public void Run(GrammarPassContext ctx)
    {
        ctx.Symbols = new SymbolCollector(ctx.Ast, ctx.Interner, ctx.Diags, ctx.GrammarModel).Collect();
        MaterializeOPLocalRuleGroups(ctx);
        ctx.Resolver = new SymbolResolver(ctx.Symbols, ctx.Interner, ctx.Diags);
        CollectLevelNames(ctx);
    }

    // RDPG-GRAMMAR-015(1): the names operator tables give their precedences, for
    // the `@attach` attributes the LL rules read before the tables are lowered.
    // A name stands for one binding power, wherever the tables give it.
    private static void CollectLevelNames(GrammarPassContext ctx)
    {
        foreach (var block in ctx.Ast.Blocks.OfType<AstOPBlock>())
        {
            foreach (var item in block.Items.OfType<AstOPPrecDeclItem>())
            {
                if (item.PrecDecl.LevelName is not { } name)
                    continue;

                var power = (int)item.PrecDecl.Precedence.Value;
                if (ctx.GrammarModel.LevelNames.TryGetValue(name.TextId, out var known) && known != power)
                {
                    ctx.Diags.Error(name.Span, "LEVEL_NAME_CONFLICT",
                        $"The level '{ctx.Interner.Get(name.TextId)}' is already the binding power {known}.");
                    continue;
                }

                ctx.GrammarModel.LevelNames.Set(name.TextId, power);
            }
        }
    }

    private static void MaterializeOPLocalRuleGroups(GrammarPassContext ctx)
    {
        ctx.GrammarModel.OPLocalRuleGroups.Clear();

        for (var specIndex = 0; specIndex < ctx.GrammarModel.OPSpecs.Count; specIndex++)
        {
            var specId = new OPSpecId(specIndex);
            if (!ctx.Symbols.OPLocalRulesBySpec.TryGetValue(specId, out var members))
            {
                ctx.GrammarModel.OPLocalRuleGroups.Add(Array.Empty<RuleId>());
                continue;
            }

            var orderedMembers = members
                .OrderBy(ruleId => ctx.Interner.Get(ctx.GrammarModel.Rules[ruleId.Value].NameTextId), StringComparer.Ordinal)
                .ThenBy(ruleId => ruleId.Value)
                .ToArray();

            ctx.GrammarModel.OPLocalRuleGroups.Add(orderedMembers);
        }
    }
}

public sealed class LLBlockLoweringPass
{
    public void Run(GrammarPassContext ctx)
    {
        new LLProcessor(ctx).LowerLLBlocks();
    }
}

public sealed class PrattLoweringPass
{
    public void Run(GrammarPassContext ctx)
    {
        EnsureResolver(ctx);
        new PrattProcessor(ctx.Ast, ctx.Symbols, ctx.Resolver!, ctx.Interner, ctx.Diags, ctx.GrammarModel).LowerOPBlocks();
    }

    private static void EnsureResolver(GrammarPassContext ctx)
    {
        if (ctx.Resolver is null)
        {
            throw new InvalidOperationException("Grammar resolver has not been initialized.");
        }
    }
}

public sealed class OPLocalRuleLoweringPass
{
    public void Run(GrammarPassContext ctx)
    {
        new LLProcessor(ctx).LowerOPLocalRules();
    }
}

public sealed class LLSetComputationPass
{
    public void Run(GrammarPassContext ctx)
    {
        new LLSetComputer().Compute(ctx.GrammarModel);
        ReportLeftRecursion(ctx);
    }

    private static void ReportLeftRecursion(GrammarPassContext ctx)
    {
        foreach (var rule in ctx.GrammarModel.BnfRules)
        {
            var isLeftRecursive = false;
            foreach (var production in rule.Productions)
            {
                foreach (var symbol in production.Symbols)
                {
                    if (symbol.Kind == SymbolKind.Epsilon)
                    {
                        continue;
                    }

                    if (symbol.Kind == SymbolKind.NonTerminal && symbol.Id == rule.Rule.Value)
                    {
                        isLeftRecursive = true;
                    }

                    break;
                }

                if (isLeftRecursive)
                {
                    break;
                }
            }

            if (!isLeftRecursive)
            {
                continue;
            }

            var ruleName = ctx.Interner.Get(ctx.GrammarModel.Rules[rule.Rule.Value].NameTextId);
            ctx.Diags.Error(rule.Span, "LL_LEFT_RECURSION", $"Rule '{ruleName}' is left-recursive. Rewrite the rule to remove direct left recursion before LL set construction.");
        }
    }
}

public sealed class RecoveryTokenSetPass
{
    public void Run(GrammarPassContext ctx)
    {
        new RecoveryPlanner().ComputeTokenSets(ctx.GrammarModel);
    }
}

public sealed class ReachabilityPass
{
    public void Run(GrammarPassContext ctx)
    {
        new ReachabilityOptimizer().Optimize(ctx.GrammarModel);
    }
}

public sealed class GuardOptimizationPass
{
    public void Run(GrammarPassContext ctx)
    {
        new GuardOptimizer().Optimize(ctx.GrammarModel);
    }
}

public sealed class SplitPolicyAnalysisPass
{
    public void Run(GrammarPassContext ctx)
    {
        if (ctx.Resolver is null)
        {
            throw new InvalidOperationException("Grammar resolver has not been initialized.");
        }

        ctx.GrammarModel.SplitMappings.Clear();
        var seenMappings = new HashSet<(int ModeId, int CompositeTokenId)>();

        foreach (var decl in ctx.GrammarModel.SplitDecls)
        {
            var modeId = ctx.Resolver.ResolveSplitMode(decl.Mode.TextId, decl.Mode.Span);
            if (modeId.Value < 0)
            {
                continue;
            }

            var compositeToken = ResolveSplitDeclTokenRef(ctx, decl.Composite);
            if (compositeToken.Value < 0)
            {
                continue;
            }

            var parts = new List<TokenId>(decl.Parts.Count);
            for (var i = 0; i < decl.Parts.Count; i++)
            {
                var partToken = ResolveSplitDeclTokenRef(ctx, decl.Parts[i]);
                if (partToken.Value >= 0)
                {
                    parts.Add(partToken);
                }
            }

            if (parts.Count != decl.Parts.Count)
            {
                continue;
            }

            if (parts.Count < 2)
            {
                ctx.Diags.Error(decl.Span, "SPLIT_DECL_ARITY", "Split declarations must decompose into at least two output tokens.");
                continue;
            }

            if (!TryGetFixedTokenSpelling(ctx, compositeToken, out var compositeSpelling))
            {
                ctx.Diags.Error(
                    decl.Composite.Span,
                    "SPLIT_DECL_WIDTH",
                    "A split composite must reference a fixed string-literal token so generated runtimes can preserve exact source spans.");
                continue;
            }

            var partSpellings = new string[parts.Count];
            var partWidths = new int[parts.Count];
            var hasUnknownPartWidth = false;
            for (var i = 0; i < parts.Count; i++)
            {
                if (!TryGetFixedTokenSpelling(ctx, parts[i], out var partSpelling) || partSpelling.Length == 0)
                {
                    ctx.Diags.Error(
                        decl.Parts[i].Span,
                        "SPLIT_DECL_WIDTH",
                        "A split part must reference a non-empty fixed string-literal token so generated runtimes can preserve exact source spans.");
                    hasUnknownPartWidth = true;
                    continue;
                }

                partSpellings[i] = partSpelling;
                partWidths[i] = partSpelling.Length;
            }

            if (hasUnknownPartWidth)
            {
                continue;
            }

            var reconstructed = string.Concat(partSpellings);
            if (!string.Equals(compositeSpelling, reconstructed, StringComparison.Ordinal))
            {
                ctx.Diags.Error(
                    decl.Span,
                    "SPLIT_DECL_TEXT",
                    $"Split parts reconstruct '{reconstructed}', not composite token '{compositeSpelling}'.");
                continue;
            }

            var key = (modeId.Value, compositeToken.Value);
            if (!seenMappings.Add(key))
            {
                ctx.Diags.Error(decl.Span, "SPLIT_DECL_DUP", "Duplicate split declaration for the same mode and composite token.");
                continue;
            }

            ctx.GrammarModel.SplitMappings.Add(new SplitMapping(
                modeId,
                compositeToken,
                [.. parts],
                partWidths,
                decl.Span));
        }
    }

    private static bool TryGetFixedTokenSpelling(
        GrammarPassContext ctx,
        TokenId tokenId,
        out string spelling)
    {
        var token = ctx.GrammarModel.Tokens[tokenId.Value];
        if (token.Key is not AstTokenStringKey stringKey)
        {
            spelling = string.Empty;
            return false;
        }

        var raw = ctx.Interner.Get(stringKey.Literal.TextId);
        if (raw.Length >= 2 && raw[0] == raw[^1] && raw[0] is '\'' or '"')
        {
            spelling = raw[1..^1];
            return true;
        }

        spelling = raw;
        return true;
    }

    private static TokenId ResolveSplitDeclTokenRef(GrammarPassContext ctx, AstRef reference)
    {
        if (ctx.Resolver is null)
        {
            return new TokenId(-1);
        }

        return reference switch
        {
            AstTokenRef tokenRef => ctx.Resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span),
            AstStringRef stringRef => ctx.Resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span),
            _ => ResolveInvalidSplitRef(ctx, reference)
        };
    }

    private static TokenId ResolveInvalidSplitRef(GrammarPassContext ctx, AstRef reference)
    {
        ctx.Diags.Error(reference.Span, "SPLIT_DECL_REF_BAD", "Split declarations only allow token refs ($name) or token string literals.");
        return new TokenId(-1);
    }
}

public sealed class GrammarValidationPass
{
    public void Run(GrammarPassContext ctx)
    {
        EnsureResolver(ctx);
        new GrammarValidator().Validate(ctx.Symbols, ctx.Diags, ctx.GrammarModel, ctx.Interner);
    }

    private static void EnsureResolver(GrammarPassContext ctx)
    {
        if (ctx.Resolver is null)
        {
            throw new InvalidOperationException("Grammar resolver has not been initialized.");
        }
    }
}

