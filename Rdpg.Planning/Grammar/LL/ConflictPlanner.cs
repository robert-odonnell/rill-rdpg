using Rdpg.Core.Diag;
using Rdpg.Core.Text;
using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar.LL;

public class ConflictPlanner(
    GrammarModel grammarModel,
    DiagSink diags,
    IInterner interner,
    bool emitDiagnostics = true
)
{
    private readonly Dictionary<int, LookaheadSets> lookaheadSets = [];
    private readonly Dictionary<(int RuleId, int TokenId), List<ClaimCondition>?> ruleConditions = [];
    private readonly HashSet<int> conditionsInProgress = [];
    private readonly Dictionary<BnfProduction, BitSet> productionFirst = new(ReferenceEqualityComparer.Instance);
    private Dictionary<int, BnfRule> bnfByRule = [];
    private Dictionary<int, int> llkByRule = [];
    private Dictionary<int, int[]> softTokensOfBase = [];

    public void BuildDecisionPlans()
    {
        grammarModel.ResetLLDecisionStorage();
        lookaheadSets.Clear();
        ruleConditions.Clear();
        firstAtDepth.Clear();
        productionFirst.Clear();
        bnfByRule = grammarModel.BnfRules.GroupBy(r => r.Rule.Value).ToDictionary(g => g.Key, g => g.First());
        llkByRule = grammarModel.RulePolicies.GroupBy(p => p.Rule.Value).ToDictionary(g => g.Key, g => g.First().LLk);
        softTokensOfBase = grammarModel.SoftTokens
            .GroupBy(soft => soft.Value)
            .ToDictionary(group => group.Key, group => group.Select(soft => soft.Key).Order().ToArray());

        var first2Infos = BuildFirst2Infos(grammarModel);

        foreach (var rule in grammarModel.BnfRules)
        {
            var followA = grammarModel.Follow[rule.Rule.Value];
            var claims = new Dictionary<int, List<int>>(capacity: 64);

            for (var pi = 0; pi < rule.Productions.Count; pi++)
            {
                var prod = rule.Productions[pi];
                if (LeadingVirtualRule(prod) >= 0)
                {
                    continue;
                }

                var (firstSeq, nullableSeq) = FirstOfProd(prod, grammarModel);

                foreach (var t in EnumerateBits(firstSeq))
                {
                    AddClaim(claims, t, pi);
                }

                if (nullableSeq)
                {
                    foreach (var t in EnumerateBits(followA))
                    {
                        AddClaim(claims, t, pi);
                    }
                }
            }

            ExpandSoftClaims(claims);
            BuildPlanForRule(rule, claims, first2Infos);
        }
    }

    private void BuildPlanForRule(
        BnfRule rule,
        Dictionary<int, List<int>> claims,
        First2Info[] first2Infos)
    {
        var rulePolicy = grammarModel.RulePolicies.FirstOrDefault(p => p.Rule.Value == rule.Rule.Value);
        var llk = rulePolicy?.LLk ?? 0;

        var guardedProductions = CollectGuardedProductions(rule);
        var virtualProductions = CollectVirtualProductions(rule);
        if (guardedProductions.Count > 0 || virtualProductions.Count > 0)
        {
            TryBuildGuardedPlanForRule(rule, claims, guardedProductions, virtualProductions, reportConflicts: true, out _);
            return;
        }

        var hasConflict = false;
        var conflictTokens = new List<int>();

        foreach (var (tokenId, prodList) in claims)
        {
            if (prodList.Count > 1)
            {
                hasConflict = true;
                conflictTokens.Add(tokenId);
            }
        }

        if (!hasConflict)
        {
            var entries = claims
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => new LLDecisionEntry(new(kvp.Key), kvp.Value[0]))
                .ToArray();

            grammarModel.LLDecisionPlans.Add(new(rule.Rule, LLDecisionKind.Switch, entries, Array.Empty<LLLookaheadEntry>(), -1));
            return;
        }

        if (rule.Productions.Count == 2)
        {
            var prod0 = rule.Productions[0];
            var prod1 = rule.Productions[1];

            var epsProdIndex = -1;
            var bodyProdIndex = -1;

            if (prod0.Symbols.Count == 1 && prod0.Symbols[0].Kind == SymbolKind.Epsilon)
            {
                epsProdIndex = 0;
                bodyProdIndex = 1;
            }

            if (prod1.Symbols.Count == 1 && prod1.Symbols[0].Kind == SymbolKind.Epsilon)
            {
                epsProdIndex = 1;
                bodyProdIndex = 0;
            }

            if (epsProdIndex >= 0 && bodyProdIndex >= 0)
            {
                if (grammarModel.RepeatRules.Contains(rule.Rule.Value) &&
                    TryBuildRepeatLookaheadEntries(
                        rule,
                        first2Infos,
                        conflictTokens,
                        epsProdIndex,
                        bodyProdIndex,
                        out var repeatEntries))
                {
                    grammarModel.LLDecisionPlans.Add(new(
                        rule.Rule,
                        LLDecisionKind.PeekK,
                        Array.Empty<LLDecisionEntry>(),
                        repeatEntries,
                        epsProdIndex));
                    return;
                }

                if (grammarModel.RepeatRules.Contains(rule.Rule.Value) &&
                    TryBuildRepeatTwoTokenEntries(rule, out var twoTokenEntries))
                {
                    grammarModel.LLDecisionPlans.Add(new(
                        rule.Rule,
                        LLDecisionKind.PeekK,
                        Array.Empty<LLDecisionEntry>(),
                        twoTokenEntries,
                        epsProdIndex));
                    return;
                }

                var entries = claims
                    .OrderBy(kvp => kvp.Key)
                    .Select(kvp =>
                    {
                        var chosenProd = kvp.Value.Contains(bodyProdIndex) ? bodyProdIndex : epsProdIndex;
                        return new LLDecisionEntry(new(kvp.Key), chosenProd);
                    })
                    .ToArray();

                grammarModel.LLDecisionPlans.Add(new(rule.Rule, LLDecisionKind.GuardedOptional, entries, Array.Empty<LLLookaheadEntry>(), epsProdIndex));
                return;
            }
        }
        else if (TryBuildGreedyEntries(rule, claims, out var greedyEntries, out var greedyEpsilon))
        {
            grammarModel.LLDecisionPlans.Add(new(rule.Rule, LLDecisionKind.GuardedOptional, greedyEntries, Array.Empty<LLLookaheadEntry>(), greedyEpsilon));
            return;
        }

        List<int[]>? lookaheadConflicts = null;
        if (llk >= 2)
        {
            if (TryBuildLookaheadEntries(rule, llk, out var lookaheadEntries, out lookaheadConflicts))
            {
                grammarModel.LLDecisionPlans.Add(new(
                    rule.Rule,
                    LLDecisionKind.PeekK,
                    Array.Empty<LLDecisionEntry>(),
                    lookaheadEntries,
                    -1));
                return;
            }
        }

        if (TryBuildGuardedPlanForRule(rule, claims, [], [], reportConflicts: false, out var unresolvedTokens))
        {
            return;
        }

        // Name only the tokens that conditional candidates could not settle.
        conflictTokens = unresolvedTokens;

        foreach (var tokenId in conflictTokens)
        {
            var prodList = claims[tokenId];
            grammarModel.LLConflicts.Add(new(rule.Rule, new(tokenId), [.. prodList], rule.Span));
        }

        var errorEntries = claims
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new LLDecisionEntry(new(kvp.Key), kvp.Value[0]))
            .ToArray();

        grammarModel.LLDecisionPlans.Add(new(rule.Rule, LLDecisionKind.Error, errorEntries, Array.Empty<LLLookaheadEntry>(), -1));

        if (!emitDiagnostics)
        {
            return;
        }

        if (lookaheadConflicts is not null)
        {
            diags.Error(rule.Span, "LL_CONFLICT", $"LL({llk}) conflict in rule - multiple productions claim lookahead sequence(s): {FormatSequences(lookaheadConflicts)}. Consider raising @ll({llk}) or adding @guarded attributes.");
            return;
        }

        diags.Error(rule.Span, "LL_CONFLICT", $"LL(1) conflict in rule - multiple productions claim lookahead(s): {string.Join(", ", interner.Get(conflictTokens.Select(tid => grammarModel.Tokens[tid].KindNameTextId)))}. Consider adding @ll(2) or @guarded attributes.");
    }

    private string FormatSequences(List<int[]> sequences)
    {
        const int shown = 8;
        var listed = string.Join(", ", sequences.Take(shown).Select(FormatSequence));
        return sequences.Count > shown ? $"{listed} and {sequences.Count - shown} more" : listed;
    }

    private string FormatSequence(int[] tokens) =>
        tokens.Length == 0
            ? "<empty>"
            : string.Join(" ", tokens.Select(tid => interner.Get(grammarModel.Tokens[tid].KindNameTextId)));

    // Each production claims the k-token strings it can begin, completed by what
    // may follow the rule. The decision reads one token deeper only below a
    // prefix that more than one production still claims, so every entry is the
    // shortest prefix that settles its production.
    private bool TryBuildLookaheadEntries(
        BnfRule rule,
        int k,
        out LLLookaheadEntry[] entries,
        out List<int[]> conflicts)
    {
        var sets = GetLookaheadSets(k);
        var follow = sets.Follow(rule.Rule.Value);
        var claims = new HashSet<(LookaheadSequence Sequence, int ProdIndex)>();
        for (var productionIndex = 0; productionIndex < rule.Productions.Count; productionIndex++)
        {
            foreach (var sequence in sets.FirstOfSequence(rule.Productions[productionIndex].Symbols, 0, follow))
            {
                claims.Add((sequence, productionIndex));

                // A string that begins with a base token begins with each of
                // its soft tokens as well (RDPG-GRAMMAR-004(3)).
                if (sequence.Length > 0 && softTokensOfBase.TryGetValue(sequence[0], out var softTokens))
                {
                    foreach (var soft in softTokens)
                    {
                        claims.Add((sequence.WithFirst(soft), productionIndex));
                    }
                }
            }
        }

        var selected = new List<LLLookaheadEntry>();
        conflicts = [];
        DecideLookahead([.. claims], depth: 0, [], selected, conflicts);
        if (conflicts.Count > 0)
        {
            entries = [];
            return false;
        }

        entries = [.. selected];
        return true;
    }

    // The pair split above only sees a separator that is a single token. Where it
    // fails, two tokens of real lookahead decide instead, provided no entry is
    // another's prefix: a loop tests its entries as exact matches.
    private bool TryBuildRepeatTwoTokenEntries(BnfRule rule, out LLLookaheadEntry[] entries)
    {
        entries = [];
        if (!TryBuildLookaheadEntries(rule, 2, out var candidates, out _) ||
            candidates.Any(entry => entry.Lookahead.Count == 0) ||
            candidates.Any(entry => candidates.Any(other =>
                other.Lookahead.Count > entry.Lookahead.Count &&
                other.Lookahead.Take(entry.Lookahead.Count).SequenceEqual(entry.Lookahead))))
        {
            return false;
        }

        entries = candidates;
        return true;
    }

    private LookaheadSets GetLookaheadSets(int k)
    {
        if (!lookaheadSets.TryGetValue(k, out var sets))
        {
            // FOLLOW_k is only ever read for a rule deciding on exactly k tokens:
            // one declaring `@ll(k)`, or a repeat's two-token split.
            var followRules = grammarModel.RulePolicies
                .Where(policy => policy.LLk == k)
                .Select(policy => policy.Rule.Value);
            if (k == 2)
            {
                followRules = followRules.Concat(grammarModel.RepeatRules);
            }

            sets = LookaheadSets.Compute(grammarModel, k, followRules);
            lookaheadSets[k] = sets;
        }

        return sets;
    }

    private static void DecideLookahead(
        IReadOnlyList<(LookaheadSequence Sequence, int ProdIndex)> claims,
        int depth,
        List<int> prefix,
        List<LLLookaheadEntry> entries,
        List<int[]> conflicts)
    {
        var productions = claims.Select(claim => claim.ProdIndex).Distinct().ToList();
        if (productions.Count == 1)
        {
            entries.Add(new([.. prefix.Select(token => new TokenId(token))], productions[0]));
            return;
        }

        // A string ending here is either the end of input, which a production
        // claiming a longer string cannot also be at, or an opaque rule's unseen
        // continuation, which it can.
        var ending = claims.Where(claim => claim.Sequence.Length == depth).ToList();
        if (ending.Count > 0)
        {
            if (ending.Any(claim => claim.Sequence.Open) ||
                ending.Select(claim => claim.ProdIndex).Distinct().Count() > 1)
            {
                conflicts.Add([.. prefix]);
                return;
            }

            entries.Add(new([.. prefix.Select(token => new TokenId(token))], ending[0].ProdIndex));
        }

        foreach (var group in claims
                     .Where(claim => claim.Sequence.Length > depth)
                     .GroupBy(claim => claim.Sequence[depth])
                     .OrderBy(group => group.Key))
        {
            prefix.Add(group.Key);
            DecideLookahead([.. group], depth + 1, prefix, entries, conflicts);
            prefix.RemoveAt(prefix.Count - 1);
        }
    }

    // A production is guarded when it leads with a nonterminal whose rule carries
    // `@guard`. That guard then decides the production at every decision point the
    // production takes part in.
    private List<(int ProdIndex, int GuardPlanIndex)> CollectGuardedProductions(BnfRule rule)
    {
        var guarded = new List<(int, int)>();
        if (grammarModel.RuleGuardPlans.Count == 0)
        {
            return guarded;
        }

        for (var pi = 0; pi < rule.Productions.Count; pi++)
        {
            var symbols = rule.Productions[pi].Symbols;
            if (symbols.Count == 0 || symbols[0].Kind != SymbolKind.NonTerminal)
            {
                continue;
            }

            var leading = symbols[0].Id;
            if (grammarModel.VirtualRules.Contains(leading) ||
                !grammarModel.RuleGuardPlans.TryGetValue(leading, out var guardPlanIndex))
            {
                continue;
            }

            // A nullable leading rule does not own the production's whole FIRST
            // set, so gating the production on its guard would decide lookahead
            // the guard never inspected.
            if (grammarModel.Nullable.Contains(leading))
            {
                if (emitDiagnostics)
                {
                    diags.Error(
                        rule.Productions[pi].Span,
                        "GUARD_NULLABLE_RULE",
                        $"Guarded rule '{interner.Get(grammarModel.Rules[leading].NameTextId)}' is nullable, so it cannot gate an alternative. Make the rule non-nullable or move the guard.");
                }

                continue;
            }

            guarded.Add((pi, guardPlanIndex));
        }

        return guarded;
    }

    // A production led by a `@virtual` rule claims no token; its guard is tried,
    // in production order, for whatever token no other production claims.
    private List<(int ProdIndex, int GuardPlanIndex)> CollectVirtualProductions(BnfRule rule)
    {
        var virtualProductions = new List<(int, int)>();
        for (var pi = 0; pi < rule.Productions.Count; pi++)
        {
            var leading = LeadingVirtualRule(rule.Productions[pi]);
            if (leading >= 0 && grammarModel.RuleGuardPlans.TryGetValue(leading, out var guardPlanIndex))
            {
                virtualProductions.Add((pi, guardPlanIndex));
            }
        }

        return virtualProductions;
    }

    private int LeadingVirtualRule(BnfProduction production) =>
        production.Symbols.Count > 0 &&
        production.Symbols[0].Kind == SymbolKind.NonTerminal &&
        grammarModel.VirtualRules.Contains(production.Symbols[0].Id)
            ? production.Symbols[0].Id
            : -1;

    // Guarded candidates are consulted, in production order, before the ordinary
    // LL(1) choice for the same lookahead token. A guard that holds takes its
    // production outright; one that fails removes that candidate and leaves the
    // rest of the decision untouched, so only unguarded candidates can still
    // conflict with one another.
    // With `reportConflicts` false the plan is only committed when every
    // overlap is resolved, so a rule without guards of its own can still fall
    // through to the ordinary conflict report.
    private bool TryBuildGuardedPlanForRule(
        BnfRule rule,
        Dictionary<int, List<int>> claims,
        List<(int ProdIndex, int GuardPlanIndex)> guardedProductions,
        List<(int ProdIndex, int GuardPlanIndex)> virtualProductions,
        bool reportConflicts,
        out List<int> conflictTokens)
    {
        var guardPlanByProd = guardedProductions.ToDictionary(g => g.ProdIndex, g => g.GuardPlanIndex);
        var epsilonProdIndex = FindEpsilonProduction(rule);

        var entries = new List<LLDecisionEntry>();
        var guardEntries = new List<LLGuardEntry>();
        conflictTokens = [];

        foreach (var (tokenId, prodList) in claims.OrderBy(kvp => kvp.Key))
        {
            var guardedHere = prodList.Where(guardPlanByProd.ContainsKey).OrderBy(pi => pi).ToList();
            var unguardedHere = prodList.Where(pi => !guardPlanByProd.ContainsKey(pi)).OrderBy(pi => pi).ToList();

            // Where productions compete for the token, one whose leading rule
            // can only take the token conditionally is a candidate like a
            // guarded one, rather than a rival to the unconditional choice.
            var conditions = new Dictionary<int, List<ClaimCondition>>();
            if (prodList.Count > 1)
            {
                foreach (var prodIndex in unguardedHere)
                {
                    if (ProductionConditions(rule.Productions[prodIndex], tokenId) is { } productionConditions)
                    {
                        conditions[prodIndex] = productionConditions;
                    }
                }
            }

            var unconditional = unguardedHere.Where(pi => !conditions.ContainsKey(pi)).ToList();
            if (unconditional.Count > 1)
            {
                conflictTokens.Add(tokenId);
            }

            if (guardedHere.Count == 0 && conditions.Count == 0)
            {
                entries.Add(new(new(tokenId), unguardedHere[0]));
                continue;
            }

            foreach (var prodIndex in prodList.OrderBy(pi => pi))
            {
                if (guardPlanByProd.TryGetValue(prodIndex, out var guardPlanIndex))
                {
                    guardEntries.Add(new(new(tokenId), guardPlanIndex, prodIndex));
                    continue;
                }

                foreach (var condition in conditions.GetValueOrDefault(prodIndex) ?? [])
                {
                    guardEntries.Add(new(new(tokenId), condition.GuardPlanIndex, prodIndex, condition.Continuations));
                }
            }

            // Every guard having failed, fall back to the ordinary LL(1) choice
            // for this token. An optional's epsilon production is that choice,
            // which is how `[ X ]` with a failed guard is simply skipped.
            var fallbackProd = unconditional.Count > 0 ? unconditional[0] : epsilonProdIndex;
            guardEntries.Add(new(new(tokenId), -1, fallbackProd));
        }

        if (conflictTokens.Count > 0)
        {
            if (!reportConflicts)
            {
                return false;
            }

            foreach (var tokenId in conflictTokens)
            {
                var prodList = claims[tokenId].Where(pi => !guardPlanByProd.ContainsKey(pi)).ToList();
                grammarModel.LLConflicts.Add(new(rule.Rule, new(tokenId), [.. prodList], rule.Span));
            }

            if (emitDiagnostics)
            {
                diags.Error(rule.Span, "LL_CONFLICT", $"LL(1) conflict in rule - multiple unguarded productions claim lookahead(s): {string.Join(", ", interner.Get(conflictTokens.Select(tid => grammarModel.Tokens[tid].KindNameTextId)))}. Consider adding @ll(2) or @guarded attributes.");
            }
        }

        foreach (var (prodIndex, guardPlanIndex) in virtualProductions)
        {
            guardEntries.Add(new(new(-1), guardPlanIndex, prodIndex));
        }

        grammarModel.LLDecisionPlans.Add(new(
            rule.Rule,
            LLDecisionKind.Guarded,
            entries,
            Array.Empty<LLLookaheadEntry>(),
            epsilonProdIndex,
            guardEntries));
        return true;
    }

    // What a production needs, beyond its first token, to take that token: null
    // when nothing, or else the conditions of which any one suffices. A leading
    // rule with a `@guard` needs its guard; one declaring `@ll(k)` needs the
    // following tokens to continue one of its k-token strings; any other rule
    // needs whatever each of its productions taking the token needs.
    private List<ClaimCondition>? ProductionConditions(BnfProduction production, int tokenId)
    {
        if (production.Symbols.Count == 0 || production.Symbols[0].Kind != SymbolKind.NonTerminal)
        {
            return null;
        }

        return RuleConditions(production.Symbols[0].Id, tokenId);
    }

    private List<ClaimCondition>? RuleConditions(int ruleId, int tokenId)
    {
        if (ruleConditions.TryGetValue((ruleId, tokenId), out var known))
        {
            return known;
        }

        List<ClaimCondition>? result = null;
        if (grammarModel.Nullable.Contains(ruleId) || grammarModel.VirtualRules.Contains(ruleId))
        {
            result = null;
        }
        else if (grammarModel.RuleGuardPlans.TryGetValue(ruleId, out var guardPlanIndex))
        {
            result = [new(guardPlanIndex, null)];
        }
        else if (llkByRule.GetValueOrDefault(ruleId) is >= 2 and var k)
        {
            result = LookaheadCondition(ruleId, k, tokenId);
        }
        else if (bnfByRule.TryGetValue(ruleId, out var bnfRule) &&
                 conditionsInProgress.Add(ruleId))
        {
            result = [];
            foreach (var production in bnfRule.Productions)
            {
                if (LeadingVirtualRule(production) >= 0 || !ClaimsToken(ProductionFirst(production), tokenId))
                {
                    continue;
                }

                if (ProductionConditions(production, tokenId) is not { } productionConditions)
                {
                    result = null;
                    break;
                }

                result.AddRange(productionConditions);
            }

            conditionsInProgress.Remove(ruleId);
            if (result is { Count: 0 })
            {
                result = null;
            }
        }

        ruleConditions[(ruleId, tokenId)] = result;
        return result;
    }

    // A production that takes a base token takes each of its soft tokens too.
    private void ExpandSoftClaims(Dictionary<int, List<int>> claims)
    {
        foreach (var (soft, baseToken) in grammarModel.SoftTokens)
        {
            if (!claims.TryGetValue(baseToken, out var productions))
            {
                continue;
            }

            foreach (var production in productions.ToList())
            {
                AddClaim(claims, soft, production);
            }
        }
    }

    private bool ClaimsToken(BitSet first, int tokenId) =>
        first.Contains(tokenId) ||
        (grammarModel.SoftTokens.TryGetValue(tokenId, out var baseToken) && first.Contains(baseToken));

    private BitSet ProductionFirst(BnfProduction production)
    {
        if (!productionFirst.TryGetValue(production, out var first))
        {
            first = FirstOfProd(production, grammarModel).first;
            productionFirst[production] = first;
        }

        return first;
    }

    private List<ClaimCondition>? LookaheadCondition(int ruleId, int k, int tokenId)
    {
        var continuations = new SortedDictionary<string, TokenId[]>(StringComparer.Ordinal);
        foreach (var sequence in FirstAtDepth(ruleId, k))
        {
            // A soft token begins whatever strings its base token begins.
            if (sequence.Length == 0 ||
                (sequence[0] != tokenId &&
                 !(grammarModel.SoftTokens.TryGetValue(tokenId, out var baseToken) && sequence[0] == baseToken)))
            {
                continue;
            }

            // A string that stops at the token itself leaves nothing to test.
            if (sequence.Length == 1)
            {
                return null;
            }

            var continuation = sequence.Tokens[1..].ToArray();
            continuations[string.Join(",", continuation.Select(token => token.ToString("D6")))] =
                [.. continuation.Select(token => new TokenId(token))];
        }

        return continuations.Count == 0 ? null : [new(-1, [.. continuations.Values])];
    }

    // The rule's k-token strings, reading each nonterminal only as deep as its
    // position leaves room for: a rule met two tokens in contributes its first
    // k - 2 tokens, not its whole FIRST_k, which for a large sub-grammar is
    // what makes a lookahead test expensive.
    private HashSet<LookaheadSequence> FirstAtDepth(int ruleId, int k)
    {
        if (firstAtDepth.TryGetValue((ruleId, k), out var known))
        {
            return known;
        }

        var result = new HashSet<LookaheadSequence>();
        if (!bnfByRule.TryGetValue(ruleId, out var rule))
        {
            result.UnionWith(GetLookaheadSets(k).First(ruleId));
            firstAtDepth[(ruleId, k)] = result;
            return result;
        }

        foreach (var production in rule.Productions)
        {
            HashSet<LookaheadSequence> current = [LookaheadSequence.Empty];
            foreach (var symbol in production.Symbols)
            {
                if (current.All(sequence => sequence.IsSaturated(k)))
                {
                    break;
                }

                var next = new HashSet<LookaheadSequence>();
                foreach (var head in current)
                {
                    if (head.IsSaturated(k))
                    {
                        next.Add(head);
                        continue;
                    }

                    switch (symbol.Kind)
                    {
                        case SymbolKind.Terminal:
                            next.Add(head.Concat(LookaheadSequence.Token(symbol.Id, open: false, k), k));
                            break;
                        case SymbolKind.NonTerminal:
                            foreach (var tail in GetLookaheadSets(k - head.Length).First(symbol.Id))
                            {
                                next.Add(head.Concat(tail, k));
                            }

                            break;
                        default:
                            next.Add(head);
                            break;
                    }
                }

                current = next;
            }

            result.UnionWith(current);
        }

        firstAtDepth[(ruleId, k)] = result;
        return result;
    }

    private readonly Dictionary<(int RuleId, int K), HashSet<LookaheadSequence>> firstAtDepth = [];

    private readonly record struct ClaimCondition(int GuardPlanIndex, TokenId[][]? Continuations);

    // `[ A | B ]` lowers to three productions. When the only overlaps are
    // between the epsilon production and the others, each overlapping token
    // enters whichever other production claims it, as the two-production case
    // does.
    private static bool TryBuildGreedyEntries(
        BnfRule rule,
        Dictionary<int, List<int>> claims,
        out LLDecisionEntry[] entries,
        out int epsilonProdIndex)
    {
        entries = [];
        epsilonProdIndex = -1;
        for (var pi = 0; pi < rule.Productions.Count; pi++)
        {
            var symbols = rule.Productions[pi].Symbols;
            if (symbols.Count == 1 && symbols[0].Kind == SymbolKind.Epsilon)
            {
                if (epsilonProdIndex >= 0)
                {
                    return false;
                }

                epsilonProdIndex = pi;
            }
        }

        var epsilon = epsilonProdIndex;
        if (epsilon < 0 || claims.Values.Any(prods => prods.Count(pi => pi != epsilon) > 1))
        {
            return false;
        }

        entries = [.. claims
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new LLDecisionEntry(new(kvp.Key), kvp.Value.FirstOrDefault(pi => pi != epsilon, epsilon)))];
        return true;
    }

    private static int FindEpsilonProduction(BnfRule rule)
    {
        for (var pi = 0; pi < rule.Productions.Count; pi++)
        {
            var symbols = rule.Productions[pi].Symbols;
            if (symbols.Count == 1 && symbols[0].Kind == SymbolKind.Epsilon)
            {
                return pi;
            }
        }

        return -1;
    }

    private bool TryBuildRepeatLookaheadEntries(
        BnfRule rule,
        First2Info[] first2Infos,
        IReadOnlyCollection<int> conflictTokens,
        int epsilonProductionIndex,
        int bodyProductionIndex,
        out LLLookaheadEntry[] entries)
    {
        var pairClaims = BuildPairClaims(rule, first2Infos);
        var conflictSet = conflictTokens.ToHashSet();

        // A repeat may overlap its own FOLLOW set because its body is recursive.
        // For a separator loop, a pair that can start the body must continue the
        // loop; an epsilon-only pair leaves the separator for the following
        // optional production. Require both shapes so an intrinsically
        // indistinguishable repeat is not silently made greedy.
        var selected = new List<LLLookaheadEntry>(pairClaims.Count);
        foreach (var claim in pairClaims.OrderBy(item => item.Key.first).ThenBy(item => item.Key.second))
        {
            if (!conflictSet.Contains(claim.Key.first))
                continue;

            // A soft token goes on wherever its base token does, though what follows the repeat names it as a word of its own.
            // The parser's loop asks for the base token first, and a trial parse has to decide the same (RDPG-ANALYSIS-016(1)).
            var bodyClaimed = claim.Value.Contains(bodyProductionIndex) || BaseClaims(claim.Key.first, claim.Key.second);
            var epsilonClaimed = claim.Value.Contains(epsilonProductionIndex);
            if (!bodyClaimed && !epsilonClaimed)
            {
                entries = [];
                return false;
            }

            var productionIndex = bodyClaimed ? bodyProductionIndex : epsilonProductionIndex;
            selected.Add(new([new(claim.Key.first), new(claim.Key.second)], productionIndex));
        }

        foreach (var conflictToken in conflictSet)
        {
            var entriesForToken = selected.Where(entry => entry.Lookahead[0].Value == conflictToken).ToArray();
            if (!entriesForToken.Any(entry => entry.ProdIndex == bodyProductionIndex) ||
                !entriesForToken.Any(entry => entry.ProdIndex == epsilonProductionIndex))
            {
                entries = [];
                return false;
            }
        }

        entries = [.. selected];
        return true;

        bool BaseClaims(int first, int second)
        {
            var hasFirst = grammarModel.SoftTokens.TryGetValue(first, out var firstBase);
            var hasSecond = grammarModel.SoftTokens.TryGetValue(second, out var secondBase);
            return hasSecond && Claims(first, secondBase) || hasFirst && (Claims(firstBase, second) || hasSecond && Claims(firstBase, secondBase));
        }

        bool Claims(int first, int second) => pairClaims.TryGetValue((first, second), out var claimed) && claimed.Contains(bodyProductionIndex);
    }

    private Dictionary<(int first, int second), List<int>> BuildPairClaims(
        BnfRule rule,
        First2Info[] first2Infos)
    {
        var follow2 = grammarModel.Follow2[rule.Rule.Value];
        var tokenCount = grammarModel.Tokens.Count;
        var pairClaims = new Dictionary<(int first, int second), List<int>>(capacity: 64);

        for (var productionIndex = 0; productionIndex < rule.Productions.Count; productionIndex++)
        {
            var production = rule.Productions[productionIndex];
            var prefix = ComputePrefixInfoForProduction(
                production,
                grammarModel,
                first2Infos,
                tokenCount);

            foreach (var (first, seconds) in prefix.Pairs)
            {
                foreach (var second in EnumerateBits(seconds))
                    AddPairClaim(pairClaims, first, second, productionIndex);
            }

            foreach (var first in EnumerateBits(prefix.Singles))
            {
                if (!follow2.TryGetValue(first, out var seconds))
                    continue;

                foreach (var second in EnumerateBits(seconds))
                    AddPairClaim(pairClaims, first, second, productionIndex);
            }

            if (!prefix.Nullable)
                continue;

            foreach (var (first, seconds) in follow2)
            {
                foreach (var second in EnumerateBits(seconds))
                    AddPairClaim(pairClaims, first, second, productionIndex);
            }
        }

        return pairClaims;
    }

    private sealed class First2Info(int tokenCount)
    {
        public BitSet Singles { get; } = new(tokenCount);
        public Dictionary<int, BitSet> Pairs { get; } = new();
    }

    private readonly record struct PrefixInfo(BitSet Singles, Dictionary<int, BitSet> Pairs, bool Nullable);

    private static First2Info[] BuildFirst2Infos(GrammarModel lp)
    {
        if (lp.BnfRules.Count == 0)
        {
            return [];
        }

        var tokenCount = lp.Tokens.Count;
        var ruleCount = Math.Max(
            lp.Rules.Count,
            lp.BnfRules.Max(rule => rule.Rule.Value) + 1);
        var first2Infos = new First2Info[ruleCount];
        for (var i = 0; i < first2Infos.Length; i++)
        {
            first2Infos[i] = new(tokenCount);
        }

        // Pratt targets and other non-BNF rules expose only an @first set. Treat
        // those tokens as one-token prefixes so a surrounding LL production can
        // still form pairs such as `separator, Expr`. BNF rules are populated by
        // the fixed-point calculation below and must not be widened this way.
        var bnfRuleIds = lp.BnfRules.Select(rule => rule.Rule.Value).ToHashSet();
        for (var ruleId = 0; ruleId < first2Infos.Length && ruleId < lp.First.Count; ruleId++)
        {
            if (!bnfRuleIds.Contains(ruleId))
                first2Infos[ruleId].Singles.UnionWith(lp.First[ruleId]);
        }

        var maxIterations = Math.Max(1, lp.BnfRules.Count * (lp.Tokens.Count + 1) * 8);
        var iteration = 0;
        var changed = true;
        while (changed)
        {
            if (iteration++ > maxIterations)
            {
                throw new InvalidOperationException($"FIRST2 computation did not converge after {maxIterations} iterations.");
            }

            changed = false;
            foreach (var rule in lp.BnfRules)
            {
                var ruleInfo = first2Infos[rule.Rule.Value];
                var mergedSingles = new BitSet(tokenCount);
                var mergedPairs = new Dictionary<int, BitSet>();

                foreach (var prod in rule.Productions)
                {
                    var prefix = ComputePrefixInfoForProduction(prod, lp, first2Infos, tokenCount);
                    mergedSingles.UnionWith(prefix.Singles);
                    UnionPairs(mergedPairs, prefix.Pairs, tokenCount);
                }

                changed |= ruleInfo.Singles.UnionWith(mergedSingles);
                changed |= UnionPairs(ruleInfo.Pairs, mergedPairs, tokenCount);
            }
        }

        return first2Infos;
    }

    private static PrefixInfo ComputePrefixInfoForProduction(
        BnfProduction production,
        GrammarModel ga,
        First2Info[] first2Infos,
        int tokenCount)
    {
        if (production.Symbols.Count == 0)
        {
            return new(new(tokenCount), new(), true);
        }

        PrefixInfo? current = null;
        for (var i = 0; i < production.Symbols.Count; i++)
        {
            var sym = production.Symbols[i];
            var symInfo = GetSymbolPrefixInfo(sym, ga, first2Infos, tokenCount);
            current = current == null
                ? symInfo
                : CombinePrefixInfo(current.Value, symInfo, tokenCount);
        }

        return current ?? new(new(tokenCount), new(), true);
    }

    private static PrefixInfo GetSymbolPrefixInfo(
        BnfProductionSymbol sym,
        GrammarModel ga,
        First2Info[] first2Infos,
        int tokenCount)
    {
        switch (sym.Kind)
        {
            case SymbolKind.Epsilon:
                return new(new(tokenCount), new(), true);
            case SymbolKind.Terminal:
            {
                var singles = new BitSet(tokenCount);
                singles.Add(sym.Id);
                return new(singles, new(), false);
            }
            case SymbolKind.NonTerminal:
            {
                var info = first2Infos[sym.Id];
                return new(info.Singles, info.Pairs, ga.Nullable.Contains(sym.Id));
            }
            default:
                return new(new(tokenCount), new(), false);
        }
    }

    private static PrefixInfo CombinePrefixInfo(PrefixInfo left, PrefixInfo right, int tokenCount)
    {
        var singles = new BitSet(tokenCount);
        if (right.Nullable)
        {
            singles.UnionWith(left.Singles);
        }
        if (left.Nullable)
        {
            singles.UnionWith(right.Singles);
        }

        var pairs = new Dictionary<int, BitSet>();
        UnionPairs(pairs, left.Pairs, tokenCount);
        if (left.Nullable)
        {
            UnionPairs(pairs, right.Pairs, tokenCount);
        }

        var rightFirst = BuildFirstSet(right, tokenCount);
        foreach (var first in EnumerateBits(left.Singles))
        {
            foreach (var second in EnumerateBits(rightFirst))
            {
                AddPair(pairs, first, second, tokenCount);
            }
        }

        return new(singles, pairs, left.Nullable && right.Nullable);
    }

    private static BitSet BuildFirstSet(PrefixInfo info, int tokenCount)
    {
        var first = info.Singles.Clone();
        foreach (var key in info.Pairs.Keys)
        {
            first.Add(key);
        }
        return first;
    }

    private static void AddPairClaim(Dictionary<(int first, int second), List<int>> claims, int first, int second, int prodIndex)
    {
        if (!claims.TryGetValue((first, second), out var list))
        {
            list = new(1);
            claims[(first, second)] = list;
        }
        if (!list.Contains(prodIndex))
        {
            list.Add(prodIndex);
        }
    }

    private static bool AddPair(Dictionary<int, BitSet> pairs, int first, int second, int tokenCount)
    {
        if (!pairs.TryGetValue(first, out var seconds))
        {
            seconds = new(tokenCount);
            pairs[first] = seconds;
        }
        return seconds.Add(second);
    }

    private static bool UnionPairs(Dictionary<int, BitSet> dest, Dictionary<int, BitSet> src, int tokenCount)
    {
        var changed = false;
        foreach (var (first, seconds) in src)
        {
            if (!dest.TryGetValue(first, out var existing))
            {
                dest[first] = seconds.Clone();
                changed = true;
                continue;
            }
            changed |= existing.UnionWith(seconds);
        }
        return changed;
    }

    private static IEnumerable<int> EnumerateBits(BitSet bitSet)
    {
        for (var wordIdx = 0; wordIdx < bitSet.Words.Length; wordIdx++)
        {
            var word = bitSet.Words[wordIdx];
            if (word == 0)
            {
                continue;
            }

            for (var bitIdx = 0; bitIdx < 64; bitIdx++)
            {
                if ((word & 1UL << bitIdx) != 0)
                {
                    yield return wordIdx << 6 | bitIdx;
                }
            }
        }
    }

    private static (BitSet first, bool nullable) FirstOfProd(BnfProduction production, GrammarModel lp)
    {
        var first = new BitSet(lp.Tokens.Count);
        var nullable = true;

        for (var i = 0; i < production.Symbols.Count && nullable; i++)
        {
            var s = production.Symbols[i];
            switch (s.Kind)
            {
                case SymbolKind.Epsilon:
                    break;

                case SymbolKind.Terminal:
                    first.Add(s.Id);
                    nullable = false;
                    break;

                case SymbolKind.NonTerminal:
                    // A rule with an empty body and no BNF entry past the last
                    // one that has sets begins with nothing.
                    if (s.Id < lp.First.Count)
                    {
                        first.UnionWith(lp.First[s.Id]);
                    }

                    nullable = lp.Nullable.Contains(s.Id);
                    break;
            }
        }

        return (first, nullable);
    }

    private static void AddClaim(Dictionary<int, List<int>> claims, int tokenId, int prodIndex)
    {
        if (!claims.TryGetValue(tokenId, out var list))
        {
            list = new(1);
            claims[tokenId] = list;
        }
        if (!list.Contains(prodIndex))
        {
            list.Add(prodIndex);
        }
    }
}


