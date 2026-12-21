using Rdpg.Core.Emit;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitPrattSectionBuilder(EmitBuildContext context)
{
    public IReadOnlyList<EmitPrattSpec> BuildSpecs()
    {
        var prattSpecs = new List<EmitPrattSpec>();
        foreach (var expr in context.ParserPlan.PrattExprs)
        {
            if (!context.ParserPlan.ReachableRuleIds.Contains(expr.Rule.Value))
            {
                continue;
            }

            var tokenSuffixes = expr.TokenSuffixes
                .Select(suffix => new EmitTokenSuffix(
                    suffix.Token.Value,
                    suffix.Prec,
                    context.BuildCallRefFromMetadata(suffix.SuffixRule)))
                .ToList();

            var virtualSuffixes = expr.VirtualSuffixes
                .Select(suffix => new EmitVirtualSuffix(
                    suffix.Rule.Value,
                    suffix.Prec,
                    suffix.GuardPlanIndex,
                    context.BuildCallRef(suffix.Rule, suffix.Kind, suffix.OpScope)))
                .ToList();

            prattSpecs.Add(new EmitPrattSpec(
                expr.Rule.Value,
                expr.AtomRule.Value,
                context.BuildCallRef(expr.AtomRule, expr.AtomKind, expr.AtomOpScope),
                [.. expr.PrefixOps.Select(op => new EmitPrefixOp(op.Token.Value, op.Prec))],
                BuildPostfixOps(expr),
                BuildInfixOps(expr),
                tokenSuffixes,
                virtualSuffixes,
                expr.Leveled,
                expr.Entry,
                expr.Operands));
        }

        return prattSpecs;
    }

    private IReadOnlyList<EmitPostfixOp> BuildPostfixOps(PlanPrattExpr expr)
    {
        var table = context.ParserPlan.PrattTables[expr.TableIndex];
        var list = new List<EmitPostfixOp>();
        var tokenCount = context.ParserPlan.TokenKindIds.Length;
        if (table.PostfixBp.Length < tokenCount + 2)
        {
            throw new InvalidOperationException($"Pratt postfix table width {table.PostfixBp.Length} is too small for token metadata count {tokenCount}.");
        }

        for (var tid = 0; tid < tokenCount; tid++)
        {
            var bp = table.PostfixBp[tid + 2];
            if (bp >= 0)
            {
                var tokenId = new TokenId(tid);
                list.Add(new EmitPostfixOp(tokenId.Value, bp));
            }
        }

        return list;
    }

    private IReadOnlyList<EmitInfixOp> BuildInfixOps(PlanPrattExpr expr)
    {
        var table = context.ParserPlan.PrattTables[expr.TableIndex];
        var list = new List<EmitInfixOp>();
        var tokenCount = context.ParserPlan.TokenKindIds.Length;
        if (table.InfixBp.Length < tokenCount + 2 || table.InfixRight.Length < tokenCount + 2)
        {
            throw new InvalidOperationException(
                $"Pratt infix table widths (bp={table.InfixBp.Length}, right={table.InfixRight.Length}) are too small for token metadata count {tokenCount}.");
        }

        for (var tid = 0; tid < tokenCount; tid++)
        {
            var bp = table.InfixBp[tid + 2];
            if (bp >= 0)
            {
                var tokenId = new TokenId(tid);
                list.Add(new EmitInfixOp(tokenId.Value, bp, table.InfixRight[tid + 2] != 0,
                    (expr.InfixOver ?? []).Where(entry => entry.Token == tid).Select(entry => entry.Over).FirstOrDefault()));
            }
        }

        return list;
    }
}
