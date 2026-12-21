using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

/// <summary>
/// Mutating facade for <see cref="GrammarModel"/> used by lowering passes.
/// Invariants enforced here:
/// - Rule ids and token ids must reference existing symbol tables.
/// - Guard plan indices referenced by Pratt suffixes must refer to existing plans.
/// </summary>
public sealed class GrammarBuilder(GrammarModel program)
{
    public GrammarModel Program => program;

    public BnfRule AddBnfRule(RuleId rule, IReadOnlyList<BnfProduction> productions, SourceSpan span)
    {
        program.ThrowIfFinalized();
        EnsureRuleId(rule);
        var value = new BnfRule(rule, productions, span);
        program.BnfRules.Add(value);
        return value;
    }

    // RDPG-ANALYSIS-012: synthetic rules use the same checked lowering gateway.
    internal RuleId AddSyntheticRule(int nameTextId, RuleScope scope, OPSpecId opScope, SourceSpan span)
    {
        program.ThrowIfFinalized();
        var id = new RuleId(program.Rules.Count);
        program.Rules.Add(new(id, nameTextId, scope, opScope, span, Synthetic: true));
        return id;
    }

    public int AddGuardPlan(int limit, GuardExpr root, SourceSpan span)
    {
        program.ThrowIfFinalized();
        if (root is null)
        {
            throw new ArgumentNullException(nameof(root));
        }

        var index = program.GuardPlans.Count;
        program.GuardPlans.Add(new(limit, root, span));
        return index;
    }

    public GuardAtomPlan AddGuardAtom(AstGuardAtomKind kind, IReadOnlyList<GuardAtomArgument> args, SourceSpan span)
    {
        return new GuardAtomPlan(kind, args, span);
    }

    public GuardAtomPlan AddLevelGuardAtom(int level, SourceSpan span)
    {
        return new GuardAtomPlan(AstGuardAtomKind.Level, [], span, level);
    }

    public PrattSuffix AddPrattSuffix(SuffixKind kind, int prec, int tokenOrPatternId, int guardPlanIndex, RuleId suffixRule, SourceSpan span)
    {
        if (guardPlanIndex < -1 || guardPlanIndex >= program.GuardPlans.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(guardPlanIndex));
        }

        if (kind == SuffixKind.Token)
        {
            EnsureTokenId(new(tokenOrPatternId));
            EnsureRuleId(suffixRule);
        }
        else if (tokenOrPatternId < 0 || tokenOrPatternId >= program.Patterns.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenOrPatternId));
        }

        return new(kind, prec, tokenOrPatternId, guardPlanIndex, suffixRule, span);
    }

    private void EnsureRuleId(RuleId ruleId)
    {
        if (ruleId.Value < 0 || ruleId.Value >= program.Rules.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(ruleId));
        }
    }

    private void EnsureTokenId(TokenId tokenId)
    {
        if (tokenId.Value < 0 || tokenId.Value >= program.Tokens.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenId));
        }
    }
}

