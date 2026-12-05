using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public sealed class PlanTokenSetPool
{
    private readonly List<PlanTokenSet> sets = [];
    private readonly Dictionary<string, int> indexByKey = new(StringComparer.Ordinal);

    public int Intern(IEnumerable<TokenId> tokens)
    {
        var normalized = NormalizeTokens(tokens);
        if (normalized.Length == 0)
        {
            return -1;
        }
        var key = string.Join(",", normalized.Select(t => t.Value));
        if (indexByKey.TryGetValue(key, out var existing))
        {
            return existing;
        }
        var index = sets.Count;
        sets.Add(new(normalized));
        indexByKey[key] = index;
        return index;
    }

    public List<PlanTokenSet> Sets => sets;

    public TokenId[] NormalizeTokens(IEnumerable<TokenId> tokens)
    {
        return [.. tokens
            .GroupBy(t => t.Value)
            .Select(g => new TokenId(g.Key))
            .OrderBy(t => t.Value)];
    }
}


