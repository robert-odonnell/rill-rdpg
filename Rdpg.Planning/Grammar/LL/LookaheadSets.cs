namespace Rdpg.Planning.Grammar.LL;

// FIRST_k and FOLLOW_k over token strings of at most k tokens, the facts an
// `@ll(k)` decision reads. Each is a bounded fixed point in the manner of the
// single-token sets. Both are computed on demand: FIRST_k for the rules asked
// about and every rule they reach, FOLLOW_k for the rules whose decisions read it
// and the callers whose own FOLLOW_k flows into theirs.
public sealed class LookaheadSets
{
    private readonly GrammarModel grammarModel;
    private readonly HashSet<LookaheadSequence>[] first;
    private readonly HashSet<LookaheadSequence>[] follow;

    // The closed strings shorter than k in each rule's FIRST_k: all that a
    // string can be extended by without saturating.
    private readonly List<LookaheadSequence>[] shortFirst;

    private readonly Dictionary<int, BnfRule> bnfRules = [];
    private readonly HashSet<int> firstComputed = [];

    // The fewest tokens each rule can begin with, capped at k; a symbol that
    // starts k tokens in cannot change a production's FIRST_k.
    private readonly Dictionary<int, int> minimumLength = [];

    private LookaheadSets(GrammarModel grammarModel, int k, int ruleCount)
    {
        this.grammarModel = grammarModel;
        K = k;
        first = new HashSet<LookaheadSequence>[ruleCount];
        follow = new HashSet<LookaheadSequence>[ruleCount];
        shortFirst = new List<LookaheadSequence>[ruleCount];
        for (var i = 0; i < ruleCount; i++)
        {
            first[i] = [];
            follow[i] = [];
            shortFirst[i] = [];
        }
    }

    public int K { get; }

    public HashSet<LookaheadSequence> First(int ruleId)
    {
        EnsureFirst([ruleId]);
        return first[ruleId];
    }

    // FOLLOW_k is built on first use: a decision that only tests how a rule
    // begins never pays for it.
    public HashSet<LookaheadSequence> Follow(int ruleId)
    {
        if (pendingFollowRules is { } decisionRules)
        {
            pendingFollowRules = null;
            ComputeFollow(decisionRules);
        }

        return follow[ruleId];
    }

    private IReadOnlyList<int>? pendingFollowRules;

    public static LookaheadSets Compute(GrammarModel grammarModel, int k, IEnumerable<int> decisionRules)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);

        var ruleCount = Math.Max(
            grammarModel.Rules.Count,
            grammarModel.BnfRules.Count == 0 ? 0 : grammarModel.BnfRules.Max(rule => rule.Rule.Value) + 1);
        var sets = new LookaheadSets(grammarModel, k, ruleCount);
        sets.SeedOpaqueRules();
        sets.pendingFollowRules = [.. decisionRules];
        return sets;
    }

    // Every string of at most k tokens the symbols can begin, each followed by
    // `tail` when it ends before k tokens.
    public HashSet<LookaheadSequence> FirstOfSequence(
        IReadOnlyList<BnfProductionSymbol> symbols,
        int start,
        HashSet<LookaheadSequence> tail)
    {
        EnsureFirst(ReachableNonTerminals(symbols, start));
        return ConcatAll(FirstOfSequence(symbols, start), tail);
    }

    // The nonterminals from `start` that begin within the first k tokens.
    private IEnumerable<int> ReachableNonTerminals(IReadOnlyList<BnfProductionSymbol> symbols, int start)
    {
        for (var i = start; i < symbols.Count; i++)
        {
            if (ReachLength(symbols, i) - ReachLength(symbols, start) >= K)
            {
                yield break;
            }

            if (symbols[i].Kind == SymbolKind.NonTerminal)
            {
                yield return symbols[i].Id;
            }
        }
    }

    private static IEnumerable<int> NonTerminals(IReadOnlyList<BnfProductionSymbol> symbols, int start)
    {
        for (var i = start; i < symbols.Count; i++)
        {
            if (symbols[i].Kind == SymbolKind.NonTerminal)
            {
                yield return symbols[i].Id;
            }
        }
    }

    private HashSet<LookaheadSequence> FirstOfSequence(IReadOnlyList<BnfProductionSymbol> symbols, int start) =>
        Extend([LookaheadSequence.Empty], symbols, start);

    // Continues each string through the symbols from `start` until every string
    // is saturated or the symbols run out.
    private HashSet<LookaheadSequence> Extend(
        HashSet<LookaheadSequence> current,
        IReadOnlyList<BnfProductionSymbol> symbols,
        int start)
    {
        for (var i = start; i < symbols.Count && !current.All(sequence => sequence.IsSaturated(K)); i++)
        {
            if (SymbolFirst(symbols[i]) is { } symbolFirst)
            {
                current = ConcatAll(current, symbolFirst);
            }
        }

        return current;
    }

    private HashSet<LookaheadSequence>? SymbolFirst(BnfProductionSymbol symbol) =>
        symbol.Kind switch
        {
            SymbolKind.Terminal => new HashSet<LookaheadSequence> { LookaheadSequence.Token(symbol.Id, open: false, K) },
            SymbolKind.NonTerminal => symbol.Id >= 0 && symbol.Id < first.Length ? first[symbol.Id] : new HashSet<LookaheadSequence>(),
            _ => null
        };

    private HashSet<LookaheadSequence> ConcatAll(IEnumerable<LookaheadSequence> heads, IReadOnlyCollection<LookaheadSequence> tails)
    {
        var result = new HashSet<LookaheadSequence>();
        foreach (var head in heads)
        {
            if (head.IsSaturated(K))
            {
                result.Add(head);
                continue;
            }

            foreach (var tail in tails)
            {
                result.Add(head.Concat(tail, K));
            }
        }

        return result;
    }

    private void SeedOpaqueRules()
    {
        foreach (var rule in grammarModel.BnfRules)
        {
            bnfRules.TryAdd(rule.Rule.Value, rule);
        }

        // A rule without BNF productions (a Pratt target) exposes only its @first
        // tokens, and its expression can go on past any one of them.
        for (var ruleId = 0; ruleId < first.Length && ruleId < grammarModel.First.Count; ruleId++)
        {
            if (bnfRules.ContainsKey(ruleId))
            {
                continue;
            }

            for (var token = 0; token < grammarModel.Tokens.Count; token++)
            {
                if (grammarModel.First[ruleId].Contains(token))
                {
                    first[ruleId].Add(LookaheadSequence.Token(token, open: true, K));
                }
            }

            if (grammarModel.Nullable.Contains(ruleId))
            {
                first[ruleId].Add(LookaheadSequence.Empty);
                shortFirst[ruleId].Add(LookaheadSequence.Empty);
            }
        }

        foreach (var ruleId in bnfRules.Keys)
        {
            minimumLength[ruleId] = K;
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (ruleId, rule) in bnfRules)
            {
                var shortest = rule.Productions.Min(production => ReachLength(production.Symbols, production.Symbols.Count));
                if (shortest < minimumLength[ruleId])
                {
                    minimumLength[ruleId] = shortest;
                    changed = true;
                }
            }
        }
    }

    // The fewest tokens the first `count` symbols can derive, capped at k. An
    // opaque rule counts as k: its strings are open, so nothing after it shows.
    private int ReachLength(IReadOnlyList<BnfProductionSymbol> symbols, int count)
    {
        var length = 0;
        for (var i = 0; i < count && length < K; i++)
        {
            var symbol = symbols[i];
            length += symbol.Kind switch
            {
                SymbolKind.Terminal => 1,
                SymbolKind.NonTerminal when minimumLength.TryGetValue(symbol.Id, out var ruleLength) => ruleLength,
                SymbolKind.NonTerminal => grammarModel.Nullable.Contains(symbol.Id) ? 0 : K,
                _ => 0
            };
        }

        return Math.Min(length, K);
    }

    // FIRST_k of a rule depends only on the rules it reaches, so computing the
    // not yet computed ones among those leaves every earlier result final.
    private void EnsureFirst(IEnumerable<int> roots)
    {
        var pending = new Stack<int>(roots.Where(ruleId => bnfRules.ContainsKey(ruleId) && !firstComputed.Contains(ruleId)));
        var reached = new HashSet<int>();
        while (pending.TryPop(out var ruleId))
        {
            if (firstComputed.Contains(ruleId) || !reached.Add(ruleId))
            {
                continue;
            }

            foreach (var production in bnfRules[ruleId].Productions)
            {
                foreach (var referenced in ReachableNonTerminals(production.Symbols, 0))
                {
                    if (bnfRules.ContainsKey(referenced) && !firstComputed.Contains(referenced))
                    {
                        pending.Push(referenced);
                    }
                }
            }
        }

        if (reached.Count == 0)
        {
            return;
        }

        firstComputed.UnionWith(reached);
        ComputeFirst(reached);
    }

    private void ComputeFirst(HashSet<int> rules)
    {
        // The first round derives every production whole. Each later round
        // derives only what a nonterminal added in the round before contributes,
        // reached through the part of the production ahead of it that can still
        // be extended.
        Dictionary<int, List<LookaheadSequence>>? added = null;
        RunToFixedPoint("FIRST", () =>
        {
            var next = new Dictionary<int, List<LookaheadSequence>>();
            foreach (var rule in grammarModel.BnfRules)
            {
                if (!rules.Contains(rule.Rule.Value))
                {
                    continue;
                }

                foreach (var production in rule.Productions)
                {
                    if (added is null)
                    {
                        AddFirst(rule.Rule.Value, FirstOfSequence(production.Symbols, 0), next);
                        continue;
                    }

                    var lastAdded = LastIndexAdded(production.Symbols, added);
                    HashSet<LookaheadSequence> open = [LookaheadSequence.Empty];
                    for (var i = 0; i <= lastAdded && open.Count > 0; i++)
                    {
                        var symbol = production.Symbols[i];
                        if (symbol.Kind == SymbolKind.NonTerminal && added.TryGetValue(symbol.Id, out var symbolAdded))
                        {
                            AddFirst(rule.Rule.Value, Extend(ConcatAll(open, symbolAdded), production.Symbols, i + 1), next);
                        }

                        open = ExtendUnsaturated(open, symbol);
                    }
                }
            }

            added = next;
            return added.Count > 0;
        });
    }

    private static int LastIndexAdded(IReadOnlyList<BnfProductionSymbol> symbols, Dictionary<int, List<LookaheadSequence>> added)
    {
        for (var i = symbols.Count - 1; i >= 0; i--)
        {
            if (symbols[i].Kind == SymbolKind.NonTerminal && added.ContainsKey(symbols[i].Id))
            {
                return i;
            }
        }

        return -1;
    }

    // The strings through `symbol` that later symbols can still extend.
    private HashSet<LookaheadSequence> ExtendUnsaturated(HashSet<LookaheadSequence> open, BnfProductionSymbol symbol)
    {
        IReadOnlyList<LookaheadSequence> extensions = symbol.Kind switch
        {
            SymbolKind.Terminal => [LookaheadSequence.Token(symbol.Id, open: false, K)],
            SymbolKind.NonTerminal when symbol.Id >= 0 && symbol.Id < shortFirst.Length => shortFirst[symbol.Id],
            SymbolKind.NonTerminal => [],
            _ => [LookaheadSequence.Empty]
        };

        var result = new HashSet<LookaheadSequence>();
        foreach (var head in open)
        {
            foreach (var extension in extensions)
            {
                var sequence = head.Concat(extension, K);
                if (!sequence.IsSaturated(K))
                {
                    result.Add(sequence);
                }
            }
        }

        return result;
    }

    private void AddFirst(int ruleId, IEnumerable<LookaheadSequence> sequences, Dictionary<int, List<LookaheadSequence>> added)
    {
        foreach (var sequence in sequences)
        {
            if (first[ruleId].Add(sequence))
            {
                if (!sequence.IsSaturated(K))
                {
                    shortFirst[ruleId].Add(sequence);
                }

                if (!added.TryGetValue(ruleId, out var ruleAdded))
                {
                    ruleAdded = [];
                    added[ruleId] = ruleAdded;
                }

                ruleAdded.Add(sequence);
            }
        }
    }

    private void ComputeFollow(IEnumerable<int> decisionRules)
    {
        var calls = new Dictionary<int, List<(int Caller, BnfProduction Production, int Position)>>();
        foreach (var rule in grammarModel.BnfRules)
        {
            foreach (var production in rule.Productions)
            {
                for (var i = 0; i < production.Symbols.Count; i++)
                {
                    var symbol = production.Symbols[i];
                    if (symbol.Kind != SymbolKind.NonTerminal || symbol.Id < 0 || symbol.Id >= follow.Length)
                    {
                        continue;
                    }

                    if (!calls.TryGetValue(symbol.Id, out var callers))
                    {
                        callers = [];
                        calls[symbol.Id] = callers;
                    }

                    callers.Add((rule.Rule.Value, production, i));
                }
            }
        }

        // Input ends after a start rule. A rule some Pratt table calls, or one
        // nothing in the BNF calls, is followed by whatever its caller parses next,
        // which the analysis cannot see.
        var unseenCallers = new HashSet<int>();
        foreach (var plan in grammarModel.PrattPlans)
        {
            unseenCallers.Add(plan.AtomRule.Value);
            foreach (var suffix in plan.SuffixOps)
            {
                unseenCallers.Add(suffix.SuffixRule.Value);
            }
        }

        foreach (var group in grammarModel.OPLocalRuleGroups)
        {
            foreach (var ruleId in group)
            {
                unseenCallers.Add(ruleId.Value);
            }
        }

        var startRules = grammarModel.RulePolicies.Where(policy => policy.IsStart).Select(policy => policy.Rule.Value).ToHashSet();

        // FIRST_k of what follows each call no longer changes. The strings it
        // settles on its own go straight into the callee's FOLLOW_k; the rest wait
        // for the caller's FOLLOW_k, which makes the caller one more rule to
        // compute.
        var continuations = new Dictionary<int, List<(int Callee, LookaheadSequence[] Heads)>>();
        var needed = new HashSet<int>();
        var pending = new Queue<int>();
        foreach (var ruleId in decisionRules)
        {
            if (ruleId >= 0 && ruleId < follow.Length && needed.Add(ruleId))
            {
                pending.Enqueue(ruleId);
            }
        }

        while (pending.TryDequeue(out var callee))
        {
            if (startRules.Contains(callee))
            {
                follow[callee].Add(LookaheadSequence.Empty);
            }
            else if (!calls.ContainsKey(callee) || unseenCallers.Contains(callee))
            {
                follow[callee].Add(LookaheadSequence.OpenEmpty);
            }

            foreach (var (caller, production, position) in calls.GetValueOrDefault(callee) ?? [])
            {
                var heads = new List<LookaheadSequence>();
                EnsureFirst(ReachableNonTerminals(production.Symbols, position + 1));
                foreach (var sequence in FirstOfSequence(production.Symbols, position + 1))
                {
                    if (sequence.IsSaturated(K))
                    {
                        follow[callee].Add(sequence);
                    }
                    else
                    {
                        heads.Add(sequence);
                    }
                }

                if (heads.Count == 0)
                {
                    continue;
                }

                if (!continuations.TryGetValue(caller, out var callerContinuations))
                {
                    callerContinuations = [];
                    continuations[caller] = callerContinuations;
                }

                callerContinuations.Add((callee, [.. heads]));
                if (needed.Add(caller))
                {
                    pending.Enqueue(caller);
                }
            }
        }

        var added = needed
            .Where(ruleId => follow[ruleId].Count > 0)
            .ToDictionary(ruleId => ruleId, ruleId => follow[ruleId].ToList());
        RunToFixedPoint("FOLLOW", () =>
        {
            var next = new Dictionary<int, List<LookaheadSequence>>();
            foreach (var (ruleId, tails) in added)
            {
                foreach (var (callee, heads) in continuations.GetValueOrDefault(ruleId) ?? [])
                {
                    foreach (var head in heads)
                    {
                        foreach (var tail in tails)
                        {
                            var sequence = head.Concat(tail, K);
                            if (follow[callee].Add(sequence))
                            {
                                if (!next.TryGetValue(callee, out var calleeAdded))
                                {
                                    calleeAdded = [];
                                    next[callee] = calleeAdded;
                                }

                                calleeAdded.Add(sequence);
                            }
                        }
                    }
                }
            }

            added = next;
            return added.Count > 0;
        });
    }

    private void RunToFixedPoint(string setName, Func<bool> step)
    {
        var maxIterations = Math.Max(1, grammarModel.BnfRules.Count * (grammarModel.Tokens.Count + 1) * 8);
        var iteration = 0;
        while (step())
        {
            if (++iteration > maxIterations)
            {
                throw new InvalidOperationException(
                    $"{setName}{K} computation exceeded its iteration budget of {maxIterations} without converging.");
            }
        }
    }
}
