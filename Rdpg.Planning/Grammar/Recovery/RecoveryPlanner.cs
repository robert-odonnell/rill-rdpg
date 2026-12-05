namespace Rdpg.Planning.Grammar.Recovery;

public sealed class RecoveryPlanner
{
    public void ComputeTokenSets(GrammarModel grammarModel)
    {
        grammarModel.RuleTokenSets.Clear();

        var recoverByRule = new Dictionary<int, List<int>>();
        foreach (var policy in grammarModel.RulePolicies)
        {
            if (policy.RecoverTokens.Count == 0)
            {
                continue;
            }

            var list = new List<int>();
            for (var i = 0; i < policy.RecoverTokens.Count; i++)
            {
                var tok = policy.RecoverTokens[i];
                list.Add(tok.Token.Value);
            }
            recoverByRule[policy.Rule.Value] = list;
        }

        foreach (var bnfRule in grammarModel.BnfRules)
        {
            var ruleId = bnfRule.Rule.Value;

            var followTokens = new List<int>();
            var followSet = grammarModel.Follow[ruleId];
            for (var tid = 0; tid < grammarModel.Tokens.Count; tid++)
            {
                if (followSet.Contains(tid))
                {
                    followTokens.Add(tid);
                }
            }

            var expectedTokens = new List<int>();
            var expectedSet = new bool[grammarModel.Tokens.Count];
            var firstSet = grammarModel.First[ruleId];
            for (var tid = 0; tid < grammarModel.Tokens.Count; tid++)
            {
                if (firstSet.Contains(tid))
                {
                    expectedSet[tid] = true;
                    expectedTokens.Add(tid);
                }
            }

            if (grammarModel.Nullable.Contains(ruleId))
            {
                for (var tid = 0; tid < grammarModel.Tokens.Count; tid++)
                {
                    if (followSet.Contains(tid) && !expectedSet[tid])
                    {
                        expectedSet[tid] = true;
                        expectedTokens.Add(tid);
                    }
                }
            }

            var syncTokens = recoverByRule.TryGetValue(ruleId, out var recoverTokens) && recoverTokens.Count > 0
                ? recoverTokens
                : followTokens;

            grammarModel.RuleTokenSets.Add(new(new(ruleId), followTokens, syncTokens, expectedTokens));
        }
    }

    public void BuildRecoveryEmissionSets(GrammarModel grammarModel)
    {
        grammarModel.RecoveryTokenSets.Clear();
        grammarModel.RecoveryRuleSets.Clear();

        var setIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);

        var reachable = grammarModel.ReachableRules;
        foreach (var set in grammarModel.RuleTokenSets)
        {
            if (reachable.Count > 0 && !reachable.Contains(set.Rule.Value))
            {
                continue;
            }

            var followIndex = GetSetIndex(set.Follow);
            var syncIndex = GetSetIndex(set.Sync);
            var expectedIndex = GetSetIndex(set.Expected);
            grammarModel.RecoveryRuleSets.Add(new(set.Rule, followIndex, syncIndex, expectedIndex));
        }

        return;

        int GetSetIndex(IReadOnlyList<int> tokens)
        {
            if (tokens.Count == 0)
            {
                return -1;
            }

            var key = string.Join(",", tokens);
            if (setIndexByKey.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var index = grammarModel.RecoveryTokenSets.Count;
            setIndexByKey[key] = index;
            grammarModel.RecoveryTokenSets.Add(new([.. tokens]));
            return index;
        }
    }
}


