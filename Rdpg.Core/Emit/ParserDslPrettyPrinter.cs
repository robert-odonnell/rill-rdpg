namespace Rdpg.Core.Emit;

public static class ParserDslPrettyPrinter
{
    public static string Print(ParserDslProgram program)
    {
        var sb = new StringBuilder();
        foreach (ParserDslSectionKind kind in Enum.GetValues<ParserDslSectionKind>())
        {
            AppendSection(sb, program, kind);
        }

        return sb.ToString();
    }

    public static string PrintSection(ParserDslProgram program, ParserDslSectionKind kind)
    {
        var sb = new StringBuilder();
        AppendSection(sb, program, kind);
        return sb.ToString();
    }

    private static void AppendSection(StringBuilder sb, ParserDslProgram program, ParserDslSectionKind kind)
    {
        sb.AppendLine($"section {kind}");
        switch (kind)
        {
            case ParserDslSectionKind.Tokens:
                foreach (var token in program.Tokens.OrderBy(t => t.Id))
                {
                    sb.AppendLine($"  token {token.Id} {token.KindName}");
                }
                break;
            case ParserDslSectionKind.Names:
                foreach (var rule in program.Rules.OrderBy(r => r.Id))
                {
                    sb.AppendLine($"  rule {rule.Id} {rule.Name}");
                }
                foreach (var scope in program.OPScopeTargets.OrderBy(s => s.Id))
                {
                    sb.AppendLine($"  op-scope {scope.Id} {scope.TargetRuleName}");
                }
                break;
            case ParserDslSectionKind.TokenSets:
                foreach (var set in program.TokenSets.OrderBy(s => s.Id))
                {
                    sb.Append("  set ").Append(set.Id).Append(" = [");
                    AppendCsv(sb, set.Tokens);
                    sb.AppendLine("]");
                }
                break;
            case ParserDslSectionKind.SplitPolicies:
                if (program.SplitModes.Count == 0)
                {
                    sb.AppendLine("  <none>");
                }
                else
                {
                    foreach (var mode in program.SplitModes.OrderBy(m => m.Id))
                    {
                        sb.AppendLine($"  mode {mode.Id} {mode.Name}");
                    }
                    foreach (var mapping in program.SplitMappings.OrderBy(m => m.ModeId).ThenBy(m => m.CompositeTokenId))
                    {
                        sb.Append("  mapping mode=").Append(mapping.ModeId)
                            .Append(" composite=").Append(mapping.CompositeTokenId)
                            .Append(" parts=[");
                        AppendCsv(sb, mapping.Parts);
                        sb.Append("] widths=[");
                        AppendCsv(sb, mapping.PartWidths);
                        sb.AppendLine("]");
                    }
                }
                break;
            case ParserDslSectionKind.Guards:
                foreach (var plan in program.GuardPlans.OrderBy(p => p.PlanId))
                {
                    sb.AppendLine($"  plan {plan.PlanId} limit={plan.Limit} root={plan.RootNode}");
                }
                for (var i = 0; i < program.GuardNodes.Count; i++)
                {
                    var node = program.GuardNodes[i];
                    sb.Append("  node ").Append(i).Append(' ')
                        .Append(node.Kind).Append(" atom=").Append(node.AtomIndex)
                        .Append(" children=[");
                    AppendCsv(sb, node.Children);
                    sb.AppendLine("]");
                }
                for (var i = 0; i < program.GuardAtoms.Count; i++)
                {
                    var atom = program.GuardAtoms[i];
                    sb.Append("  atom ").Append(i).Append(' ')
                        .Append(atom.Kind);
                    if (atom.Kind == EmitGuardAtomKind.Level)
                    {
                        sb.Append(" level=").Append(atom.Level);
                    }
                    sb.Append(" args=[");
                    for (var j = 0; j < atom.Args.Count; j++)
                    {
                        if (j > 0)
                        {
                            sb.Append(", ");
                        }
                        var arg = atom.Args[j];
                        sb.Append(arg.Kind).Append(':').Append(arg.Id);
                    }
                    sb.AppendLine("]");
                }
                foreach (var dispatch in program.GuardPatternDispatch.OrderBy(d => d.PatternId))
                {
                    sb.AppendLine($"  pattern-dispatch pattern={dispatch.PatternId} rule={dispatch.RuleId}");
                }
                foreach (var rule in program.GuardRules.OrderBy(r => r.RuleId))
                {
                    sb.AppendLine($"  guard-rule {rule.RuleId}");
                    for (var i = 0; i < rule.Productions.Count; i++)
                    {
                        sb.Append("    prod ").Append(i).Append(" symbols=[");
                        for (var j = 0; j < rule.Productions[i].Symbols.Count; j++)
                        {
                            if (j > 0)
                            {
                                sb.Append(", ");
                            }
                            var symbol = rule.Productions[i].Symbols[j];
                            sb.Append(symbol.Kind).Append(':').Append(symbol.Id);
                        }
                        sb.AppendLine("]");
                    }
                }
                break;
            case ParserDslSectionKind.Decisions:
                foreach (var fn in program.DecisionFunctions.OrderBy(f => f.RuleId))
                {
                    sb.AppendLine($"  decision-fn rule={fn.RuleId} plan={fn.PlanId}");
                }
                foreach (var plan in program.Decisions.OrderBy(p => p.PlanId))
                {
                    sb.Append("  plan ").Append(plan.PlanId).Append(' ')
                        .Append(plan.Kind).Append(" lookahead=Lookahead").Append(plan.LookaheadDepth)
                        .Append(" default=").Append(plan.DefaultProdIndex)
                        .Append(" coverage=").Append(plan.CoverageSetId)
                        .Append(" ordered=[");
                    AppendCsv(sb, plan.OrderedCases);
                    sb.Append("] gates=[");
                    AppendCsv(sb, plan.GateSetIds);
                    sb.AppendLine("]");

                    foreach (var entry in plan.Entries)
                    {
                        sb.AppendLine($"    entry token={entry.LookaheadTokenId} -> prod={entry.ProdIndex}");
                    }
                    foreach (var entry in plan.LookaheadEntries)
                    {
                        sb.AppendLine($"    peek{entry.LookaheadTokenIds.Count} ({string.Join(",", entry.LookaheadTokenIds)}) -> prod={entry.ProdIndex}");
                    }
                }
                break;
            case ParserDslSectionKind.Recovery:
                foreach (var recovery in program.RecoveryFuncs.OrderBy(r => r.RuleId))
                {
                    sb.AppendLine($"  rule={recovery.RuleId} follow={recovery.FollowSetId} sync={recovery.SyncSetId} expected={recovery.ExpectedSetId}");
                }
                break;
            case ParserDslSectionKind.Pratt:
                foreach (var spec in program.PrattSpecs.OrderBy(s => s.RuleId))
                {
                    sb.AppendLine($"  spec rule={spec.RuleId} atom-rule={spec.AtomRuleId}" +
                        (spec.Entry != 0 ? $" entry={spec.Entry}" : "") + (spec.Operands ? " operands" : ""));
                    foreach (var op in spec.PrefixOps)
                    {
                        sb.AppendLine($"    prefix tok={op.TokenId} prec={op.Prec}");
                    }
                    foreach (var op in spec.PostfixOps)
                    {
                        sb.AppendLine($"    postfix tok={op.TokenId} prec={op.Prec}");
                    }
                    foreach (var op in spec.InfixOps)
                    {
                        sb.AppendLine($"    infix tok={op.TokenId} prec={op.Prec} right={op.RightAssociative}");
                    }
                    foreach (var suffix in spec.TokenSuffixes)
                    {
                        sb.AppendLine($"    token-suffix tok={suffix.TokenId} prec={suffix.Prec} call={FormatCall(suffix.Call)}");
                    }
                    foreach (var suffix in spec.VirtualSuffixes)
                    {
                        sb.AppendLine($"    virtual-suffix rule={suffix.RuleId} prec={suffix.Prec} guard={suffix.GuardPlanId} call={FormatCall(suffix.Call)}");
                    }
                }
                break;
            case ParserDslSectionKind.Units:
                foreach (var unit in program.Units)
                {
                    switch (unit)
                    {
                        case EmitParserFunction function:
                            sb.AppendLine($"  function kind={function.Kind} rule={function.RuleId} self={FormatCall(function.SelfCall)} decision={function.DecisionPlanId?.ToString() ?? "none"}");
                            foreach (var instruction in function.Instructions)
                            {
                                sb.Append("    ");
                                AppendInstruction(sb, instruction);
                                sb.AppendLine();
                            }
                            break;
                        case EmitPrattUnit prattUnit:
                            sb.AppendLine($"  pratt-unit spec={prattUnit.SpecIndex}");
                            break;
                    }
                }
                break;
        }

        sb.AppendLine();
    }

    private static void AppendInstruction(StringBuilder sb, EmitInstruction instruction)
    {
        switch (instruction)
        {
            case EmitBeginNode begin:
                sb.Append($"begin-node rule={begin.RuleId}");
                break;
            case EmitRuleDiagnostic diagnostic:
                sb.Append(diagnostic.Reject ? "reject" : "expected");
                sb.Append($" code={diagnostic.Code} message={diagnostic.Message}");
                break;
            case EmitSealAt sealAt:
                sb.Append($"seal-at level={sealAt.Level}");
                break;
            case EmitRequireLevel requireLevel:
                sb.Append($"require-level level={requireLevel.Level}");
                break;
            case EmitEndNode end:
                sb.Append($"end-node rule={end.RuleId}");
                break;
            case EmitBeginSplit beginSplit:
                sb.Append($"begin-split mode={beginSplit.SplitModeId}");
                break;
            case EmitEndSplit:
                sb.Append("end-split");
                break;
            case EmitExpectToken expect:
                sb.Append($"expect token={expect.TokenId}");
                break;
            case EmitCallRule call:
                sb.Append($"call {FormatCall(call.Call)}");
                break;
            case EmitPrattParse pratt:
                sb.Append($"pratt-parse rule={pratt.ExprRuleId}");
                break;
            case EmitOptionalExpr optional:
                sb.Append($"optional-expr set={optional.StartSetId} call={FormatCall(optional.Call)}");
                break;
            case EmitOptionalExprList optionalList:
                sb.Append($"optional-expr-list set={optionalList.StartSetId} sep={optionalList.SeparatorTokenId} call={FormatCall(optionalList.Call)}");
                break;
            case EmitReturn:
                sb.Append("return");
                break;
            case EmitCaseTransfer:
                sb.Append("case-transfer");
                break;
            case EmitLoopContinue:
                sb.Append("loop-continue");
                break;
            case EmitBeginDispatch beginDispatch:
                sb.Append($"begin-dispatch plan={beginDispatch.PlanId} no-match={FormatNoMatch(beginDispatch.NoMatch)}");
                break;
            case EmitBeginCaseRegion beginCase:
                sb.Append($"begin-case-region prod={beginCase.ProdIndex}");
                break;
            case EmitEndCaseRegion:
                sb.Append("end-case-region");
                break;
            case EmitEndDispatch:
                sb.Append("end-dispatch");
                break;
            case EmitBeginLoop beginLoop:
                sb.Append($"begin-loop stop-set={beginLoop.StopSetId} entries={FormatEntries(beginLoop.Entries)}")
                    .Append(" body-peek=[")
                    .Append(string.Join(",", beginLoop.BodyLookaheadEntries.Select(entry =>
                        $"({string.Join(",", entry.LookaheadTokenIds)})->{entry.ProdIndex}")))
                    .Append("] exit-peek=[")
                    .Append(string.Join(",", beginLoop.ExitLookaheadEntries.Select(entry =>
                        $"({string.Join(",", entry.LookaheadTokenIds)})->{entry.ProdIndex}")))
                    .Append(']');
                break;
            case EmitEndLoop:
                sb.Append("end-loop");
                break;
            case EmitBeginOptionalTokens beginOptional:
                sb.Append($"begin-optional set={beginOptional.StartSetId} entries={FormatEntries(beginOptional.Entries)}");
                break;
            case EmitEndOptionalTokens:
                sb.Append("end-optional");
                break;
            default:
                sb.Append(instruction.GetType().Name);
                break;
        }
    }

    private static string FormatCall(EmitCallRef call)
        => $"{call.Kind}:rule={call.RuleId}:scope={call.OPScopeId}";

    private static string FormatEntries(IReadOnlyList<EmitDecisionEntry> entries)
        => "[" + string.Join(", ", entries.Select(e => $"{e.LookaheadTokenId}->{e.ProdIndex}")) + "]";

    private static string FormatNoMatch(EmitNoMatchPlan noMatch)
    {
        if (noMatch.Actions.Count == 0)
        {
            return "[]";
        }

        return "[" + string.Join(", ", noMatch.Actions.Select(FormatNoMatchAction)) + "]";
    }

    private static string FormatNoMatchAction(EmitNoMatchAction action)
        => action switch
        {
            EmitNoMatchNone => "none",
            EmitNoMatchSync sync => $"sync:{sync.RuleId}",
            EmitNoMatchReturn => "return",
            EmitNoMatchLoopContinue => "loop-continue",
            EmitNoMatchFail => "fail",
            _ => action.GetType().Name
        };

    private static void AppendCsv<T>(StringBuilder sb, IReadOnlyList<T> values)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(values[i]);
        }
    }
}
