using Rdpg.Core.Emit;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal static class EmitProgramContractValidator
{
    public static void Validate(IReadOnlyList<EmitSection> sections, ParserPlan parserPlan)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(parserPlan);

        var view = ParserDslProgram.Build(sections);
        var tokenIds = view.Tokens.Select(t => t.Id).ToHashSet();
        var ruleIds = view.Rules.Select(r => r.Id).ToHashSet();
        var opScopeIds = view.OPScopeTargets.Select(s => s.Id).ToHashSet();
        var tokenSetIds = view.TokenSets.Select(s => s.Id).ToHashSet();
        var decisionPlanIds = view.Decisions.Select(d => d.PlanId).ToHashSet();
        var guardPlanIds = view.GuardPlans.Select(g => g.PlanId).ToHashSet();
        var splitModeIds = view.SplitModes.Select(m => m.Id).ToHashSet();

        ValidateTokenTables(view, tokenIds, tokenSetIds);
        ValidateSplitPolicies(view, tokenIds, splitModeIds);
        ValidateDecisionContracts(view, tokenIds, decisionPlanIds, tokenSetIds, guardPlanIds);
        ValidateGuardContracts(view, tokenIds, ruleIds, guardPlanIds, splitModeIds);
        ValidateRecoveryContracts(view, tokenSetIds, ruleIds);
        ValidatePrattContracts(view, tokenIds, guardPlanIds, ruleIds, opScopeIds, parserPlan);
        ValidateUnitContracts(view, tokenIds, tokenSetIds, decisionPlanIds, splitModeIds, ruleIds, opScopeIds, parserPlan);
    }

    private static void ValidateTokenTables(
        ParserDslProgram view,
        ISet<int> tokenIds,
        ISet<int> tokenSetIds)
    {
        foreach (var token in view.Tokens)
        {
            Require(token.Id >= 0, $"Token id '{token.Id}' must be non-negative.");
        }

        foreach (var tokenSet in view.TokenSets)
        {
            Require(tokenSet.Id >= 0, $"Token set id '{tokenSet.Id}' must be non-negative.");
            foreach (var tokenId in tokenSet.Tokens)
            {
                Require(tokenIds.Contains(tokenId), $"Token set {tokenSet.Id} references missing token id {tokenId}.");
            }
        }

        foreach (var plan in view.Decisions)
        {
            ValidateOptionalTokenSetRef(plan.CoverageSetId, tokenSetIds, $"Decision plan {plan.PlanId} coverage");
            foreach (var gateSetId in plan.GateSetIds)
            {
                ValidateOptionalTokenSetRef(gateSetId, tokenSetIds, $"Decision plan {plan.PlanId} gate");
            }
        }
    }

    private static void ValidateSplitPolicies(
        ParserDslProgram view,
        ISet<int> tokenIds,
        ISet<int> splitModeIds)
    {
        foreach (var mode in view.SplitModes)
        {
            Require(mode.Id >= 0, $"Split mode id '{mode.Id}' must be non-negative.");
        }

        foreach (var mapping in view.SplitMappings)
        {
            Require(splitModeIds.Contains(mapping.ModeId),
                $"Split mapping references missing split mode id {mapping.ModeId}.");
            Require(tokenIds.Contains(mapping.CompositeTokenId),
                $"Split mapping references missing composite token id {mapping.CompositeTokenId}.");
            Require(mapping.Parts.Count >= 2,
                $"Split mapping for mode {mapping.ModeId} token {mapping.CompositeTokenId} must contain at least two parts.");
            Require(mapping.PartWidths.Count == mapping.Parts.Count,
                $"Split mapping for mode {mapping.ModeId} token {mapping.CompositeTokenId} must provide one width per part.");
            Require(mapping.PartWidths.All(static width => width > 0),
                $"Split mapping for mode {mapping.ModeId} token {mapping.CompositeTokenId} contains a non-positive part width.");
            foreach (var partTokenId in mapping.Parts)
            {
                Require(tokenIds.Contains(partTokenId),
                    $"Split mapping for mode {mapping.ModeId} token {mapping.CompositeTokenId} references missing part token id {partTokenId}.");
            }
        }
    }

    private static void ValidateDecisionContracts(
        ParserDslProgram view,
        ISet<int> tokenIds,
        ISet<int> decisionPlanIds,
        ISet<int> tokenSetIds,
        ISet<int> guardPlanIds)
    {
        foreach (var function in view.DecisionFunctions)
        {
            Require(decisionPlanIds.Contains(function.PlanId),
                $"Decision function for rule {function.RuleId} references missing decision plan id {function.PlanId}.");
        }

        foreach (var decision in view.Decisions)
        {
            foreach (var entry in decision.Entries)
            {
                Require(tokenIds.Contains(entry.LookaheadTokenId),
                    $"Decision plan {decision.PlanId} references missing lookahead token id {entry.LookaheadTokenId}.");
            }

            foreach (var entry in decision.LookaheadEntries)
            {
                Require(entry.LookaheadTokenIds.All(tokenIds.Contains),
                    $"Decision plan {decision.PlanId} references missing lookahead token ids ({string.Join(", ", entry.LookaheadTokenIds)}).");
            }

            foreach (var entry in decision.GuardEntries ?? [])
            {
                // -1 marks a @virtual production's guard, tried for any token.
                Require(entry.LookaheadTokenId == -1 || tokenIds.Contains(entry.LookaheadTokenId),
                    $"Decision plan {decision.PlanId} references missing guarded lookahead token id {entry.LookaheadTokenId}.");

                foreach (var continuation in entry.Continuations ?? [])
                {
                    Require(continuation.All(tokenIds.Contains),
                        $"Decision plan {decision.PlanId} references missing continuation token ids ({string.Join(", ", continuation)}).");
                }

                // -1 marks the chain's unconditional terminal rather than a plan.
                Require(entry.GuardPlanId < 0 || guardPlanIds.Contains(entry.GuardPlanId),
                    $"Decision plan {decision.PlanId} references missing guard plan id {entry.GuardPlanId}.");
            }

            ValidateOptionalTokenSetRef(decision.CoverageSetId, tokenSetIds, $"Decision plan {decision.PlanId} coverage");
            foreach (var gateSetId in decision.GateSetIds)
            {
                ValidateOptionalTokenSetRef(gateSetId, tokenSetIds, $"Decision plan {decision.PlanId} gate");
            }
        }
    }

    private static void ValidateGuardContracts(
        ParserDslProgram view,
        ISet<int> tokenIds,
        ISet<int> ruleIds,
        ISet<int> guardPlanIds,
        ISet<int> splitModeIds)
    {
        for (var i = 0; i < view.GuardPlans.Count; i++)
        {
            var plan = view.GuardPlans[i];
            Require(plan.RootNode >= 0 && plan.RootNode < view.GuardNodes.Count,
                $"Guard plan {plan.PlanId} references invalid guard root node index {plan.RootNode}.");
        }

        for (var nodeIndex = 0; nodeIndex < view.GuardNodes.Count; nodeIndex++)
        {
            var node = view.GuardNodes[nodeIndex];
            foreach (var child in node.Children)
            {
                Require(child >= 0 && child < view.GuardNodes.Count,
                    $"Guard node {nodeIndex} references invalid child index {child}.");
            }

            if (node.Kind == EmitGuardNodeKind.Atom)
            {
                Require(node.AtomIndex >= 0 && node.AtomIndex < view.GuardAtoms.Count,
                    $"Guard node {nodeIndex} references invalid atom index {node.AtomIndex}.");
            }
            else if (node.Kind == EmitGuardNodeKind.Split)
            {
                Require(splitModeIds.Contains(node.SplitModeId),
                    $"Guard node {nodeIndex} references missing split mode id {node.SplitModeId}.");
            }
        }

        for (var atomIndex = 0; atomIndex < view.GuardAtoms.Count; atomIndex++)
        {
            var atom = view.GuardAtoms[atomIndex];
            foreach (var arg in atom.Args)
            {
                if (arg.Kind == EmitGuardArgKind.Token)
                {
                    Require(tokenIds.Contains(arg.Id),
                        $"Guard atom {atomIndex} references missing token id {arg.Id}.");
                }
            }
        }

        foreach (var payload in view.GuardRules)
        {
            Require(ruleIds.Contains(payload.RuleId),
                $"Guard rule payload references missing rule id {payload.RuleId}.");
            if (payload.SplitModeId >= 0)
            {
                Require(splitModeIds.Contains(payload.SplitModeId),
                    $"Guard rule payload for rule {payload.RuleId} references missing split mode id {payload.SplitModeId}.");
            }
            foreach (var production in payload.Productions)
            {
                foreach (var symbol in production.Symbols)
                {
                    switch (symbol.Kind)
                    {
                        case EmitGuardSymbolKind.Terminal:
                            Require(tokenIds.Contains(symbol.Id),
                                $"Guard production references missing terminal token id {symbol.Id}.");
                            break;
                        case EmitGuardSymbolKind.NonTerminal:
                            Require(ruleIds.Contains(symbol.Id),
                                $"Guard production references missing non-terminal rule id {symbol.Id}.");
                            break;
                    }
                }
            }
        }

        foreach (var dispatch in view.GuardPatternDispatch)
        {
            Require(ruleIds.Contains(dispatch.RuleId),
                $"Guard pattern dispatch references missing rule id {dispatch.RuleId}.");
        }

        foreach (var spec in view.PrattSpecs)
        {
            foreach (var suffix in spec.VirtualSuffixes)
            {
                if (suffix.GuardPlanId < 0)
                {
                    continue;
                }

                Require(guardPlanIds.Contains(suffix.GuardPlanId),
                    $"Pratt rule {spec.RuleId} references missing guard plan id {suffix.GuardPlanId}.");
            }
        }
    }

    private static void ValidateRecoveryContracts(
        ParserDslProgram view,
        ISet<int> tokenSetIds,
        ISet<int> ruleIds)
    {
        foreach (var recovery in view.RecoveryFuncs)
        {
            Require(ruleIds.Contains(recovery.RuleId),
                $"Recovery function references missing rule id {recovery.RuleId}.");
            ValidateOptionalTokenSetRef(recovery.FollowSetId, tokenSetIds, $"Recovery rule {recovery.RuleId} follow");
            ValidateOptionalTokenSetRef(recovery.SyncSetId, tokenSetIds, $"Recovery rule {recovery.RuleId} sync");
            ValidateOptionalTokenSetRef(recovery.ExpectedSetId, tokenSetIds, $"Recovery rule {recovery.RuleId} expected");
        }
    }

    private static void ValidatePrattContracts(
        ParserDslProgram view,
        ISet<int> tokenIds,
        ISet<int> guardPlanIds,
        ISet<int> ruleIds,
        ISet<int> opScopeIds,
        ParserPlan parserPlan)
    {
        foreach (var spec in view.PrattSpecs)
        {
            Require(ruleIds.Contains(spec.RuleId), $"Pratt spec references missing rule id {spec.RuleId}.");
            Require(ruleIds.Contains(spec.AtomRuleId), $"Pratt spec for rule {spec.RuleId} references missing atom rule id {spec.AtomRuleId}.");

            ValidateCallRef(spec.AtomCall, $"Pratt atom call for rule {spec.RuleId}", ruleIds, opScopeIds, parserPlan);

            foreach (var op in spec.PrefixOps)
            {
                Require(tokenIds.Contains(op.TokenId), $"Pratt prefix op references missing token id {op.TokenId}.");
            }

            foreach (var op in spec.PostfixOps)
            {
                Require(tokenIds.Contains(op.TokenId), $"Pratt postfix op references missing token id {op.TokenId}.");
            }

            foreach (var op in spec.InfixOps)
            {
                Require(tokenIds.Contains(op.TokenId), $"Pratt infix op references missing token id {op.TokenId}.");
            }

            foreach (var suffix in spec.TokenSuffixes)
            {
                Require(tokenIds.Contains(suffix.TokenId), $"Pratt token suffix references missing token id {suffix.TokenId}.");
                ValidateCallRef(suffix.Call, $"Pratt token suffix call for rule {spec.RuleId}", ruleIds, opScopeIds, parserPlan);
            }

            foreach (var suffix in spec.VirtualSuffixes)
            {
                ValidateCallRef(suffix.Call, $"Pratt virtual suffix call for rule {spec.RuleId}", ruleIds, opScopeIds, parserPlan);
                if (suffix.GuardPlanId >= 0)
                {
                    Require(guardPlanIds.Contains(suffix.GuardPlanId),
                        $"Pratt virtual suffix for rule {spec.RuleId} references missing guard plan id {suffix.GuardPlanId}.");
                }
            }
        }
    }

    private static void ValidateUnitContracts(
        ParserDslProgram view,
        ISet<int> tokenIds,
        ISet<int> tokenSetIds,
        ISet<int> decisionPlanIds,
        ISet<int> splitModeIds,
        ISet<int> ruleIds,
        ISet<int> opScopeIds,
        ParserPlan parserPlan)
    {
        foreach (var unit in view.Units)
        {
            if (unit is EmitPrattUnit prattUnit)
            {
                Require(prattUnit.SpecIndex >= 0 && prattUnit.SpecIndex < view.PrattSpecs.Count,
                    $"Pratt unit references invalid spec index {prattUnit.SpecIndex}.");
                continue;
            }

            if (unit is not EmitParserFunction function)
            {
                continue;
            }

            Require(ruleIds.Contains(function.RuleId), $"Parser function references missing rule id {function.RuleId}.");
            ValidateCallRef(function.SelfCall, $"Parser function self call for rule {function.RuleId}", ruleIds, opScopeIds, parserPlan);

            if (function.DecisionPlanId is not null)
            {
                Require(decisionPlanIds.Contains(function.DecisionPlanId.Value),
                    $"Parser function {function.RuleId} references missing decision plan id {function.DecisionPlanId.Value}.");
            }

            foreach (var instruction in function.Instructions)
            {
                switch (instruction)
                {
                    case EmitExpectToken expect:
                        Require(tokenIds.Contains(expect.TokenId),
                            $"Parser function {function.RuleId} references missing expect token id {expect.TokenId}.");
                        break;
                    case EmitBeginSplit beginSplit:
                        Require(splitModeIds.Contains(beginSplit.SplitModeId),
                            $"EmitBeginSplit in parser function {function.RuleId} references missing split mode id {beginSplit.SplitModeId}.");
                        break;
                    case EmitCallRule callRule:
                        ValidateCallRef(callRule.Call, $"EmitCallRule in parser function {function.RuleId}", ruleIds, opScopeIds, parserPlan);
                        break;
                    case EmitOptionalExpr optionalExpr:
                        ValidateOptionalTokenSetRef(optionalExpr.StartSetId, tokenSetIds, $"EmitOptionalExpr start set in parser function {function.RuleId}");
                        ValidateCallRef(optionalExpr.Call, $"EmitOptionalExpr call in parser function {function.RuleId}", ruleIds, opScopeIds, parserPlan);
                        break;
                    case EmitOptionalExprList optionalExprList:
                        ValidateOptionalTokenSetRef(optionalExprList.StartSetId, tokenSetIds, $"EmitOptionalExprList start set in parser function {function.RuleId}");
                        Require(tokenIds.Contains(optionalExprList.SeparatorTokenId),
                            $"EmitOptionalExprList in parser function {function.RuleId} references missing separator token id {optionalExprList.SeparatorTokenId}.");
                        ValidateCallRef(optionalExprList.Call, $"EmitOptionalExprList call in parser function {function.RuleId}", ruleIds, opScopeIds, parserPlan);
                        break;
                    case EmitBeginDispatch beginDispatch:
                        Require(decisionPlanIds.Contains(beginDispatch.PlanId),
                            $"EmitBeginDispatch in parser function {function.RuleId} references missing decision plan id {beginDispatch.PlanId}.");
                        foreach (var action in beginDispatch.NoMatch.Actions)
                        {
                            if (action is EmitNoMatchSync sync)
                            {
                                Require(ruleIds.Contains(sync.RuleId),
                                    $"EmitBeginDispatch no-match sync references missing rule id {sync.RuleId}.");
                            }
                        }
                        break;
                    case EmitBeginLoop beginLoop:
                        ValidateOptionalTokenSetRef(beginLoop.StopSetId, tokenSetIds, $"EmitBeginLoop stop set in parser function {function.RuleId}");
                        foreach (var entry in beginLoop.Entries)
                        {
                            Require(tokenIds.Contains(entry.LookaheadTokenId),
                                $"EmitBeginLoop entry in parser function {function.RuleId} references missing token id {entry.LookaheadTokenId}.");
                        }
                        foreach (var entry in beginLoop.BodyLookaheadEntries.Concat(beginLoop.ExitLookaheadEntries))
                        {
                            Require(
                                entry.LookaheadTokenIds.All(tokenIds.Contains),
                                $"EmitBeginLoop lookahead entry in parser function {function.RuleId} references missing token ids " +
                                $"({string.Join(", ", entry.LookaheadTokenIds)}).");
                        }
                        break;
                    case EmitBeginOptionalTokens beginOptionalTokens:
                        ValidateOptionalTokenSetRef(beginOptionalTokens.StartSetId, tokenSetIds, $"EmitBeginOptionalTokens start set in parser function {function.RuleId}");
                        foreach (var entry in beginOptionalTokens.Entries)
                        {
                            Require(tokenIds.Contains(entry.LookaheadTokenId),
                                $"EmitBeginOptionalTokens entry in parser function {function.RuleId} references missing token id {entry.LookaheadTokenId}.");
                        }
                        break;
                    case EmitPrattParse prattParse:
                        Require(view.PrattSpecs.Any(spec => spec.RuleId == prattParse.ExprRuleId),
                            $"EmitPrattParse in parser function {function.RuleId} references missing Pratt rule id {prattParse.ExprRuleId}.");
                        break;
                }
            }
        }
    }

    private static void ValidateCallRef(
        EmitCallRef call,
        string context,
        ISet<int> ruleIds,
        ISet<int> opScopeIds,
        ParserPlan parserPlan)
    {
        Require(ruleIds.Contains(call.RuleId), $"{context} references missing rule id {call.RuleId}.");
        Require(call.RuleId >= 0 && call.RuleId < parserPlan.RuleCallMetadata.Length,
            $"{context} rule id {call.RuleId} is out of range for rule call metadata.");

        var metadata = parserPlan.RuleCallMetadata[call.RuleId];
        switch (call.Kind)
        {
            case EmitCallKind.GlobalRule:
                Require(call.OPScopeId == -1, $"{context} is global but carries OP scope id {call.OPScopeId}.");
                Require(metadata.Kind == PlanCallKind.GlobalRule,
                    $"{context} is global but metadata expects {metadata.Kind}.");
                break;
            case EmitCallKind.OPLocalRule:
                Require(call.OPScopeId >= 0, $"{context} is OP-local but has invalid OP scope id {call.OPScopeId}.");
                Require(opScopeIds.Contains(call.OPScopeId), $"{context} references missing OP scope id {call.OPScopeId}.");
                Require(metadata.Kind == PlanCallKind.OPLocalRule,
                    $"{context} is OP-local but metadata expects {metadata.Kind}.");
                Require(call.OPScopeId == metadata.OPScope.Value,
                    $"{context} uses OP scope id {call.OPScopeId}, but metadata expects {metadata.OPScope.Value}.");
                break;
            default:
                throw new InvalidOperationException($"{context} has unsupported call kind {call.Kind}.");
        }
    }

    private static void ValidateOptionalTokenSetRef(int tokenSetId, ISet<int> tokenSetIds, string context)
    {
        if (tokenSetId < 0)
        {
            return;
        }

        ValidateTokenSetRef(tokenSetId, tokenSetIds, context);
    }

    private static void ValidateTokenSetRef(int tokenSetId, ISet<int> tokenSetIds, string context)
    {
        Require(tokenSetIds.Contains(tokenSetId), $"{context} references missing token set id {tokenSetId}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
