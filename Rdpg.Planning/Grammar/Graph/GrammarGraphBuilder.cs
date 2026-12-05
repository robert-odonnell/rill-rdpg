using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Graph;

public static class GrammarGraphBuilder
{
    public static GrammarGraph Build(GrammarModel grammarProgram, IInterner interner)
    {
        ArgumentNullException.ThrowIfNull(grammarProgram);
        ArgumentNullException.ThrowIfNull(interner);

        return new Builder(grammarProgram, interner).Build();
    }

    private sealed class Builder(GrammarModel grammarModel, IInterner interner)
    {
        private int nextGraphNodeId;

        public GrammarGraph Build()
        {
            var tokenNodes = BuildTokens();
            var tokenById = tokenNodes.ToDictionary(node => node.TokenId.Value);

            var ruleNodes = BuildRules();
            var ruleById = ruleNodes.ToDictionary(node => node.RuleId.Value);

            var opSpecNodes = BuildOPSpecs(ruleById);
            var opSpecById = opSpecNodes.ToDictionary(node => node.OPSpecId.Value);

            var patternNodes = BuildPatterns(opSpecById, ruleById);
            var patternById = patternNodes.ToDictionary(node => node.PatternId.Value);

            var guardPlans = BuildGuardPlans(tokenById, patternById);
            var bnfRules = BuildBnfRules(tokenById, ruleById);
            var prattPlans = BuildPrattPlans(tokenById, ruleById, opSpecById, patternById, guardPlans);

            var rulePolicies = BuildRulePolicies(tokenById, ruleById);
            var recoveryTokenSets = BuildRecoveryTokenSets(tokenById);
            var recoveryRuleSets = BuildRecoveryRuleSets(ruleById, recoveryTokenSets);

            return new GrammarGraph(
                NextId(),
                tokenNodes,
                ruleNodes,
                patternNodes,
                opSpecNodes,
                bnfRules,
                rulePolicies,
                prattPlans,
                guardPlans,
                recoveryTokenSets,
                recoveryRuleSets);
        }

        private GraphTokenSymbol[] BuildTokens()
        {
            var result = new GraphTokenSymbol[grammarModel.Tokens.Count];
            for (var i = 0; i < grammarModel.Tokens.Count; i++)
            {
                var token = grammarModel.Tokens[i];
                var keyTextId = token.Key switch
                {
                    AstTokenIdentKey ident => ident.Identifier.TextId,
                    AstTokenStringKey str => str.Literal.TextId,
                    _ => -1
                };

                var keyText = keyTextId >= 0 ? interner.Get(keyTextId) : string.Empty;
                result[i] = new GraphTokenSymbol(
                    NextId(),
                    token.Span,
                    token.Id,
                    token.GroupNameTextId,
                    interner.Get(token.GroupNameTextId),
                    token.Key.Kind,
                    keyTextId,
                    keyText,
                    token.KindNameTextId,
                    interner.Get(token.KindNameTextId));
            }

            return result;
        }

        private GraphRuleSymbol[] BuildRules()
        {
            var result = new GraphRuleSymbol[grammarModel.Rules.Count];
            for (var i = 0; i < grammarModel.Rules.Count; i++)
            {
                var rule = grammarModel.Rules[i];
                result[i] = new GraphRuleSymbol(
                    NextId(),
                    rule.Span,
                    rule.Id,
                    rule.NameTextId,
                    interner.Get(rule.NameTextId),
                    rule.Scope,
                    rule.OPScope);
            }

            return result;
        }

        private GraphOPSpec[] BuildOPSpecs(IReadOnlyDictionary<int, GraphRuleSymbol> ruleById)
        {
            var result = new GraphOPSpec[grammarModel.OPSpecs.Count];
            for (var i = 0; i < grammarModel.OPSpecs.Count; i++)
            {
                var spec = grammarModel.OPSpecs[i];
                GraphRuleSymbol? targetRule = null;
                foreach (var rule in grammarModel.Rules)
                {
                    if (rule.Scope == RuleScope.GlobalLL && rule.NameTextId == spec.TargetRuleNameTextId)
                    {
                        ruleById.TryGetValue(rule.Id.Value, out targetRule);
                        break;
                    }
                }

                var locals = new List<GraphRuleSymbol>();
                if (spec.Id.Value >= 0 && spec.Id.Value < grammarModel.OPLocalRuleGroups.Count)
                {
                    var localRules = grammarModel.OPLocalRuleGroups[spec.Id.Value];
                    for (var li = 0; li < localRules.Count; li++)
                    {
                        if (ruleById.TryGetValue(localRules[li].Value, out var localNode))
                        {
                            locals.Add(localNode);
                        }
                    }
                }

                result[i] = new GraphOPSpec(
                    NextId(),
                    spec.Span,
                    spec.Id,
                    spec.TargetRuleNameTextId,
                    interner.Get(spec.TargetRuleNameTextId),
                    targetRule,
                    [.. locals]);
            }

            return result;
        }

        private GraphPatternSymbol[] BuildPatterns(
            IReadOnlyDictionary<int, GraphOPSpec> opSpecById,
            IReadOnlyDictionary<int, GraphRuleSymbol> ruleById)
        {
            var result = new GraphPatternSymbol[grammarModel.Patterns.Count];
            for (var i = 0; i < grammarModel.Patterns.Count; i++)
            {
                var pattern = grammarModel.Patterns[i];
                opSpecById.TryGetValue(pattern.OPScope.Value, out var opSpec);
                ruleById.TryGetValue(pattern.BackingRule.Value, out var backingRule);

                result[i] = new GraphPatternSymbol(
                    NextId(),
                    pattern.Span,
                    pattern.Id,
                    pattern.NameTextId,
                    interner.Get(pattern.NameTextId),
                    opSpec,
                    backingRule);
            }

            return result;
        }

        private GraphGuardPlan[] BuildGuardPlans(
            IReadOnlyDictionary<int, GraphTokenSymbol> tokenById,
            IReadOnlyDictionary<int, GraphPatternSymbol> patternById)
        {
            var result = new GraphGuardPlan[grammarModel.GuardPlans.Count];

            for (var i = 0; i < grammarModel.GuardPlans.Count; i++)
            {
                var plan = grammarModel.GuardPlans[i];
                var root = BuildGuardExpr(plan.Root);
                result[i] = new GraphGuardPlan(NextId(), plan.Span, plan.Limit, root);
            }

            return result;

            GraphGuardExpr BuildGuardExpr(GuardExpr expr)
            {
                return expr switch
                {
                    GuardOrExpr orExpr => new GraphGuardOrExpr(NextId(), orExpr.Span, [.. orExpr.Children.Select(BuildGuardExpr)]),
                    GuardAndExpr andExpr => new GraphGuardAndExpr(NextId(), andExpr.Span, [.. andExpr.Children.Select(BuildGuardExpr)]),
                    GuardNotExpr notExpr => new GraphGuardNotExpr(NextId(), notExpr.Span, BuildGuardExpr(notExpr.Child)),
                    GuardAtomExpr atomExpr => new GraphGuardAtomExpr(NextId(), atomExpr.Span, BuildGuardAtom(atomExpr.Atom)),
                    GuardSplitExpr splitExpr => new GraphGuardSplitExpr(NextId(), splitExpr.Span, splitExpr.SplitModeId.Value, BuildGuardExpr(splitExpr.Child)),
                    _ => throw new InvalidOperationException($"Unsupported guard expression kind: {expr.Kind}.")
                };
            }

            GraphGuardAtom BuildGuardAtom(GuardAtomPlan atom)
            {
                var args = new GraphGuardArg[atom.Args.Count];
                for (var ai = 0; ai < atom.Args.Count; ai++)
                {
                    var arg = atom.Args[ai];
                    args[ai] = arg.Kind == GuardArgKind.Token
                        ? new GraphTokenGuardArg(NextId(), tokenById.GetValueOrDefault(arg.Id))
                        : new GraphPatternGuardArg(NextId(), patternById.GetValueOrDefault(arg.Id));
                }

                return new GraphGuardAtom(NextId(), atom.Span, atom.Kind, args);
            }
        }

        private GraphBnfRule[] BuildBnfRules(
            IReadOnlyDictionary<int, GraphTokenSymbol> tokenById,
            IReadOnlyDictionary<int, GraphRuleSymbol> ruleById)
        {
            var result = new GraphBnfRule[grammarModel.BnfRules.Count];
            for (var i = 0; i < grammarModel.BnfRules.Count; i++)
            {
                var bnfRule = grammarModel.BnfRules[i];
                ruleById.TryGetValue(bnfRule.Rule.Value, out var rule);

                var productions = new List<GraphBnfProduction>(bnfRule.Productions.Count);
                for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
                {
                    var production = bnfRule.Productions[pi];
                    var symbols = new List<GraphBnfSymbol>(production.Symbols.Count);

                    for (var si = 0; si < production.Symbols.Count; si++)
                    {
                        var symbol = production.Symbols[si];
                        symbols.Add(symbol.Kind switch
                        {
                            SymbolKind.Terminal => new GraphTerminalSymbol(NextId(), symbol.Span, new TokenId(symbol.Id), tokenById.GetValueOrDefault(symbol.Id)),
                            SymbolKind.NonTerminal => new GraphNonTerminalSymbol(NextId(), symbol.Span, new RuleId(symbol.Id), ruleById.GetValueOrDefault(symbol.Id)),
                            SymbolKind.Epsilon => new GraphEpsilonSymbol(NextId(), symbol.Span),
                            _ => throw new InvalidOperationException($"Unsupported symbol kind: {symbol.Kind}.")
                        });
                    }

                    productions.Add(new GraphBnfProduction(NextId(), production.Span, [.. symbols]));
                }

                result[i] = new GraphBnfRule(NextId(), bnfRule.Span, bnfRule.Rule, rule, [.. productions]);
            }

            return result;
        }

        private GraphPrattPlan[] BuildPrattPlans(
            IReadOnlyDictionary<int, GraphTokenSymbol> tokenById,
            IReadOnlyDictionary<int, GraphRuleSymbol> ruleById,
            IReadOnlyDictionary<int, GraphOPSpec> opSpecById,
            IReadOnlyDictionary<int, GraphPatternSymbol> patternById,
            IReadOnlyList<GraphGuardPlan> guardPlans)
        {
            var result = new GraphPrattPlan[grammarModel.PrattPlans.Count];
            for (var i = 0; i < grammarModel.PrattPlans.Count; i++)
            {
                var plan = grammarModel.PrattPlans[i];
                opSpecById.TryGetValue(plan.Spec.Value, out var spec);
                ruleById.TryGetValue(plan.TargetRule.Value, out var targetRule);
                ruleById.TryGetValue(plan.AtomRule.Value, out var atomRule);

                var prefix = BuildPrattOps(plan.PrefixOps, tokenById);
                var infix = BuildPrattOps(plan.InfixOps, tokenById);
                var postfix = BuildPrattOps(plan.PostfixOps, tokenById);
                var suffixes = BuildPrattSuffixes(plan.SuffixOps, tokenById, patternById, ruleById, guardPlans);

                var patternRules = grammarModel.Patterns
                    .Where(pattern => pattern.OPScope.Value == plan.Spec.Value)
                    .OrderBy(pattern => pattern.Id.Value)
                    .Select(pattern => patternById.GetValueOrDefault(pattern.Id.Value))
                    .Where(pattern => pattern is not null)
                    .Cast<GraphPatternSymbol>()
                    .ToArray();

                result[i] = new GraphPrattPlan(
                    NextId(),
                    targetRule?.Span ?? SourceSpan.Empty,
                    spec,
                    targetRule,
                    atomRule,
                    prefix,
                    infix,
                    postfix,
                    suffixes,
                    patternRules);
            }

            return result;
        }

        private GraphPrattOp[] BuildPrattOps(IReadOnlyList<PrattOp> ops, IReadOnlyDictionary<int, GraphTokenSymbol> tokenById)
        {
            var result = new GraphPrattOp[ops.Count];
            for (var i = 0; i < ops.Count; i++)
            {
                var op = ops[i];
                tokenById.TryGetValue(op.Token.Value, out var token);
                result[i] = new GraphPrattOp(NextId(), op.Span, op.Fixity, op.Prec, op.Token, token);
            }

            return result;
        }

        private GraphPrattSuffix[] BuildPrattSuffixes(
            IReadOnlyList<PrattSuffix> suffixes,
            IReadOnlyDictionary<int, GraphTokenSymbol> tokenById,
            IReadOnlyDictionary<int, GraphPatternSymbol> patternById,
            IReadOnlyDictionary<int, GraphRuleSymbol> ruleById,
            IReadOnlyList<GraphGuardPlan> guardPlans)
        {
            var result = new GraphPrattSuffix[suffixes.Count];
            for (var i = 0; i < suffixes.Count; i++)
            {
                var suffix = suffixes[i];
                if (suffix.Kind == SuffixKind.Token)
                {
                    tokenById.TryGetValue(suffix.TokenOrPatternId, out var token);
                    ruleById.TryGetValue(suffix.SuffixRule.Value, out var suffixRule);
                    result[i] = new GraphTokenPrattSuffix(NextId(), suffix.Span, suffix.Prec, token, suffixRule);
                    continue;
                }

                patternById.TryGetValue(suffix.TokenOrPatternId, out var pattern);
                GraphGuardPlan? guard = null;
                if (suffix.GuardPlanIndex >= 0 && suffix.GuardPlanIndex < guardPlans.Count)
                {
                    guard = guardPlans[suffix.GuardPlanIndex];
                }

                ruleById.TryGetValue(suffix.SuffixRule.Value, out var virtualSuffixRule);
                result[i] = new GraphVirtualPrattSuffix(NextId(), suffix.Span, suffix.Prec, pattern, guard, virtualSuffixRule);
            }

            return result;
        }

        private GraphRulePolicy[] BuildRulePolicies(
            IReadOnlyDictionary<int, GraphTokenSymbol> tokenById,
            IReadOnlyDictionary<int, GraphRuleSymbol> ruleById)
        {
            var result = new GraphRulePolicy[grammarModel.RulePolicies.Count];
            for (var i = 0; i < grammarModel.RulePolicies.Count; i++)
            {
                var policy = grammarModel.RulePolicies[i];
                ruleById.TryGetValue(policy.Rule.Value, out var rule);

                var firstTokens = policy.FirstTokens
                    .Select(firstToken => tokenById.GetValueOrDefault(firstToken.Token.Value))
                    .Where(token => token is not null)
                    .Cast<GraphTokenSymbol>()
                    .ToArray();

                var recoverTokens = policy.RecoverTokens
                    .Select(recoverToken => tokenById.GetValueOrDefault(recoverToken.Token.Value))
                    .Where(token => token is not null)
                    .Cast<GraphTokenSymbol>()
                    .ToArray();

                result[i] = new GraphRulePolicy(
                    NextId(),
                    policy.Span,
                    rule,
                    policy.IsStart,
                    policy.LLk,
                    firstTokens,
                    recoverTokens);
            }

            return result;
        }

        private GraphRecoveryTokenSet[] BuildRecoveryTokenSets(IReadOnlyDictionary<int, GraphTokenSymbol> tokenById)
        {
            var result = new GraphRecoveryTokenSet[grammarModel.RecoveryTokenSets.Count];
            for (var i = 0; i < grammarModel.RecoveryTokenSets.Count; i++)
            {
                var set = grammarModel.RecoveryTokenSets[i];
                var tokens = new List<GraphTokenSymbol>(set.Tokens.Count);
                for (var ti = 0; ti < set.Tokens.Count; ti++)
                {
                    if (tokenById.TryGetValue(set.Tokens[ti], out var token))
                    {
                        tokens.Add(token);
                    }
                }

                result[i] = new GraphRecoveryTokenSet(NextId(), i, [.. tokens]);
            }

            return result;
        }

        private GraphRecoveryRuleSet[] BuildRecoveryRuleSets(
            IReadOnlyDictionary<int, GraphRuleSymbol> ruleById,
            IReadOnlyList<GraphRecoveryTokenSet> recoveryTokenSets)
        {
            var result = new GraphRecoveryRuleSet[grammarModel.RecoveryRuleSets.Count];
            for (var i = 0; i < grammarModel.RecoveryRuleSets.Count; i++)
            {
                var ruleSet = grammarModel.RecoveryRuleSets[i];
                ruleById.TryGetValue(ruleSet.Rule.Value, out var rule);

                var follow = ResolveRecoverySet(ruleSet.FollowSet, recoveryTokenSets);
                var sync = ResolveRecoverySet(ruleSet.SyncSet, recoveryTokenSets);
                var expected = ResolveRecoverySet(ruleSet.ExpectedSet, recoveryTokenSets);

                result[i] = new GraphRecoveryRuleSet(NextId(), rule, follow, sync, expected);
            }

            return result;
        }

        private static GraphRecoveryTokenSet? ResolveRecoverySet(int index, IReadOnlyList<GraphRecoveryTokenSet> sets)
        {
            return index >= 0 && index < sets.Count ? sets[index] : null;
        }

        private GraphNodeId NextId() => new(nextGraphNodeId++);
    }
}


