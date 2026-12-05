using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class StartSetBuilder
{
    public Dictionary<int, List<TokenId>> BuildFirstTokenMap(GrammarModel lp)
    {
        var map = new Dictionary<int, List<TokenId>>();
        foreach (var policy in lp.RulePolicies)
        {
            if (policy.FirstTokens.Count == 0)
            {
                continue;
            }
            var tokens = new List<TokenId>();
            var seen = new HashSet<int>();
            for (var i = 0; i < policy.FirstTokens.Count; i++)
            {
                var tok = policy.FirstTokens[i].Token;
                if (seen.Add(tok.Value))
                {
                    tokens.Add(tok);
                }
            }
            if (tokens.Count > 0)
            {
                map[policy.Rule.Value] = tokens;
            }
        }
        return map;
    }

    public Dictionary<int, int> BuildRuleStartSetIds(PlanTokenSetPool tokenSets, Dictionary<int, List<TokenId>> firstTokensByRule)
    {
        var ids = new Dictionary<int, int>();
        foreach (var (ruleId, tokens) in firstTokensByRule)
        {
            var setId = tokenSets.Intern(tokens);
            if (setId >= 0)
            {
                ids[ruleId] = setId;
            }
        }
        return ids;
    }

    public int GetStartSetId(PlanBuildContext ctx, int ruleId)
    {
        if (ctx.RuleStartSetIds.TryGetValue(ruleId, out var setId))
        {
            return setId;
        }
        var tokens = ctx.StartTokenResolver.GetRuleStartTokens(ruleId);
        return ctx.TokenSets.Intern(tokens);
    }
}



