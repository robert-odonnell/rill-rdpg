using Rdpg.Core.Emit;

namespace Rdpg.Emit.CSharp;

internal sealed class ParserDslRenderer
{
    private enum RegionKind : byte
    {
        None,
        Dispatch,
        Loop,
        OptionalTokens,
        OptionalInline
    }

    // The parser's file holds the token and node enums and the parser part;
    // the lexer's holds its error enum and the lexer part, and the token enum
    // too when there is no parser (RDPG-CONTRACT-010, RDPG-LEX-016(1)).
    public CSharpGeneratedFiles Render(ParserDslProgram view, CSharpDialect dialect, CSharpEmitOptions options)
    {
        if (options.Lexer is not null && view.Lexer is null)
        {
            throw new InvalidOperationException($"A lexer was asked for, but the grammar has no @lexer block to generate {options.Lexer.Name} from.");
        }

        dialect.BeginProgram(view);
        hasLevelRules = view.GuardRules.Any(static rule => rule.SealLevel is not null)
            || view.Units.OfType<EmitParserFunction>().Any(static function => function.Instructions.Any(static op => op is EmitSealAt));
        hasSealedRules = hasLevelRules || view.GuardRules.Any(static rule => rule.Sealed)
            || view.Units.OfType<EmitParserFunction>().Any(static function => function.Instructions.Any(static op => op is EmitSeal));

        string? parser = null;
        if (options.Parser is { } parserType)
        {
            dialect.BeginFile(parserType, isLexer: false);
            dialect.EmitTokenDeclarations();
            dialect.EmitRuleDeclarations();
            dialect.BeginParserBody();
            dialect.EmitParserPreamble();

            EmitGuardsDomain(view, dialect);
            EmitDecisionDomain(view, dialect);
            EmitRecoveryDomain(view, dialect);
            EmitUnitsDomain(view, dialect);

            dialect.EndParserBody();
            parser = dialect.EndFile();
        }

        string? lexer = null;
        if (options.Lexer is { } lexerType)
        {
            dialect.BeginFile(lexerType, isLexer: true);
            if (options.Parser is null)
            {
                dialect.EmitTokenDeclarations();
            }

            dialect.EmitLexerErrorDeclarations();
            dialect.EmitLexerClass();
            lexer = dialect.EndFile();
        }

        return new CSharpGeneratedFiles(parser, lexer);
    }

    public void EmitFunction(EmitParserFunction function, CSharpDialect dialect)
    {
        dialect.BeginParserFunction(function);
        try
        {
            var statements = EmitStructuredStatementBuilder.Build(function.Instructions);
            if (statements.Count > 0 && statements[^1] is EmitStructuredOperation { Op: EmitReturn })
            {
                statements = [.. statements.Take(statements.Count - 1)];
            }

            EmitStatements(statements, RegionKind.None, hasEnclosingLoop: false, function, dialect);
        }
        finally
        {
            dialect.EndParserFunction();
        }
    }

    private void EmitUnitsDomain(ParserDslProgram view, CSharpDialect dialect)
    {
        foreach (var unit in view.Units)
        {
            switch (unit)
            {
                case EmitPrattUnit prattUnit when prattUnit.SpecIndex >= 0 && prattUnit.SpecIndex < view.PrattSpecs.Count:
                    EmitPratt(view.PrattSpecs[prattUnit.SpecIndex], dialect);
                    break;
                case EmitParserFunction function:
                    EmitFunction(function, dialect);
                    break;
            }
        }
    }

    private void EmitStatements(
        IReadOnlyList<EmitStructuredStatement> statements,
        RegionKind regionKind,
        bool hasEnclosingLoop,
        EmitParserFunction function,
        CSharpDialect dialect)
    {
        foreach (var stmt in statements)
        {
            switch (stmt)
            {
                case EmitStructuredOperation op:
                    EmitOp(op.Op, regionKind, dialect);
                    break;
                case EmitStructuredDispatch dispatch:
                    EmitDispatch(dispatch, hasEnclosingLoop, function, dialect);
                    break;
                case EmitStructuredLoop loop:
                    EmitLoop(loop, function, dialect);
                    break;
                case EmitStructuredOptionalTokens optionalTokens:
                    EmitOptionalTokens(optionalTokens, hasEnclosingLoop, function, dialect);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported structured statement type {stmt.GetType().Name}.");
            }
        }
    }

    private void EmitOp(EmitInstruction op, RegionKind regionKind, CSharpDialect dialect)
    {
        switch (op)
        {
            case EmitBeginNode begin:
                dialect.EmitBeginNode(begin.RuleId);
                break;
            case EmitEndNode end:
                dialect.EmitEndNode(end.RuleId);
                break;
            case EmitRuleDiagnostic diagnostic:
                dialect.WriteLine($"SetDiagnostic({diagnostic.Code}, {CSharpNaming.StringLiteral(diagnostic.Message)}, {(diagnostic.Reject ? "true" : "false")});");
                break;
            case EmitSeal:
                dialect.WriteLine("Seal();");
                break;
            case EmitSealAt sealAt:
                dialect.WriteLine($"SealAt({sealAt.Level});");
                break;
            case EmitRequireLevel requireLevel:
                dialect.WriteLine($"RequireLevel({requireLevel.Level});");
                break;
            case EmitBeginSplit beginSplit:
                dialect.WriteLine(dialect.SplitScopeStatement(beginSplit.SplitModeId));
                break;
            case EmitEndSplit:
                break;
            case EmitExpectToken expect:
                dialect.EmitExpectToken(expect.TokenId);
                break;
            case EmitCallRule call:
                dialect.EmitCallRule(call.Call);
                break;
            case EmitPrattParse pratt:
                dialect.EmitPrattParse(pratt.ExprRuleId);
                break;
            case EmitOptionalExpr optional:
                dialect.EmitOptionalExpr(optional.StartSetId, optional.Call);
                break;
            case EmitOptionalExprList optionalList:
                dialect.EmitOptionalExprList(optionalList.StartSetId, optionalList.Call, optionalList.SeparatorTokenId);
                break;
            case EmitReturn:
                dialect.EmitReturn();
                break;
            case EmitCaseTransfer:
                switch (regionKind)
                {
                    case RegionKind.Dispatch:
                    case RegionKind.OptionalTokens:
                        dialect.EmitBreak();
                        break;
                    case RegionKind.OptionalInline:
                        break;
                    default:
                        throw new InvalidOperationException("EmitCaseTransfer cannot be emitted outside dispatch/optional-case contexts.");
                }
                break;
            case EmitLoopContinue:
                if (regionKind != RegionKind.Loop)
                {
                    throw new InvalidOperationException("EmitLoopContinue can only be emitted inside loop-case contexts.");
                }
                dialect.EmitContinue();
                break;
            case EmitBeginDispatch:
            case EmitBeginCaseRegion:
            case EmitEndCaseRegion:
            case EmitEndDispatch:
            case EmitBeginLoop:
            case EmitEndLoop:
            case EmitBeginOptionalTokens:
            case EmitEndOptionalTokens:
                throw new InvalidOperationException($"Unexpected structural instruction {op.GetType().Name} in operation stream.");
            default:
                throw new InvalidOperationException($"Unsupported emit instruction {op.GetType().Name}.");
        }
    }

    private void EmitDispatch(
        EmitStructuredDispatch dispatch,
        bool hasEnclosingLoop,
        EmitParserFunction function,
        CSharpDialect dialect)
    {
        dialect.EmitAssignChoice(function.RuleId);
        using (dialect.Writer.Switch("choice"))
        {
            foreach (var decisionCase in dispatch.Cases)
            {
                using (dialect.Writer.Case([dialect.IndexCaseLabel(decisionCase.ProdIndex)]))
                {
                    EmitStatements(decisionCase.Body, RegionKind.Dispatch, hasEnclosingLoop, function, dialect);
                }
            }

            using (dialect.Writer.DefaultCase())
            {
                EmitNoMatchActions(dispatch.NoMatch, hasEnclosingLoop, dialect);
                if (dispatch.NoMatch.Actions.LastOrDefault() is not (EmitNoMatchReturn or EmitNoMatchFail or EmitNoMatchLoopContinue))
                {
                    dialect.EmitBreak();
                }
            }
        }
    }

    private void EmitNoMatchActions(EmitNoMatchPlan noMatch, bool hasEnclosingLoop, CSharpDialect dialect)
    {
        foreach (var action in noMatch.Actions)
        {
            switch (action)
            {
                case EmitNoMatchSync sync:
                    dialect.EmitSync(sync.RuleId);
                    break;
                case EmitNoMatchReturn:
                    dialect.EmitReturn();
                    break;
                case EmitNoMatchLoopContinue:
                    if (!hasEnclosingLoop)
                    {
                        throw new InvalidOperationException("No-match LoopContinue action requires an enclosing loop context.");
                    }
                    dialect.EmitContinue();
                    break;
                case EmitNoMatchFail:
                    dialect.EmitReturn();
                    break;
                case EmitNoMatchNone:
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported no-match action type {action.GetType().Name}.");
            }
        }
    }

    private void EmitLoop(EmitStructuredLoop loop, EmitParserFunction function, CSharpDialect dialect)
    {
        if (loop.Entries.Count == 0 && loop.BodyLookaheadEntries.Count == 0)
        {
            return;
        }

        var depth = loopCounter++;
        dialect.EmitLoopProgressStart(depth);
        using (dialect.Writer.LoopForever())
        {
            dialect.EmitLoopProgressCheck(depth);
            if (loop.BodyLookaheadEntries.Count > 0)
            {
                var cases = loop.Cases.ToDictionary(item => item.ProdIndex);
                foreach (var group in loop.BodyLookaheadEntries
                             .GroupBy(entry => entry.ProdIndex)
                             .OrderBy(group => group.Key))
                {
                    if (!cases.TryGetValue(group.Key, out var body))
                        throw new InvalidOperationException($"Missing loop body for production {group.Key}.");
                    using (dialect.Writer.If(LookaheadCondition(group, dialect)))
                    {
                        dialect.EmitObservedAlternative(function.RuleId, group.Key);
                        EmitStatements(body.Body, RegionKind.Loop, hasEnclosingLoop: true, function, dialect);
                    }
                }
            }

            // Where nothing else follows, the loop leaves on every other token too.
            if (loop.ExitLookaheadEntries.Count > 0 && (loop.Entries.Count > 0 || loop.RecoveryCall is not null))
            {
                using (dialect.Writer.If(LookaheadCondition(loop.ExitLookaheadEntries, dialect)))
                    dialect.EmitBreak();
            }

            if (loop.Entries.Count > 0)
            {
                using (dialect.Writer.Switch(dialect.PeekKindExpression()))
                {
                    EmitGroupedCaseBlocks(
                        loop.Entries,
                        loop.Cases,
                        function,
                        RegionKind.Loop,
                        hasEnclosingLoop: true,
                        dialect);
                    using (dialect.Writer.DefaultCase())
                        EmitLoopNoMatch(loop, dialect);
                }

                // A no-match break inside the switch only leaves the switch.
                dialect.EmitBreak();
            }
            else
            {
                EmitLoopNoMatch(loop, dialect);
            }
        }
    }

    // A loop's entries are exact: the repeat planner gives each one the same
    // length and never lets one extend another.
    private string LookaheadCondition(
        IEnumerable<EmitDecisionLookaheadEntry> entries,
        CSharpDialect dialect) =>
        SequenceCondition([.. entries.Select(entry => entry.LookaheadTokenIds)], 0, 0, dialect);

    // Whether the tokens from `ahead` on begin one of the sequences, each read
    // from `depth` on. Sequences that agree on what may follow their token share
    // one test of it, and what follows is read only where that test holds.
    private string SequenceCondition(IReadOnlyList<IReadOnlyList<int>> sequences, int depth, int ahead, CSharpDialect dialect)
    {
        var groups = sequences
            .GroupBy(sequence => sequence[depth])
            .Select(group => (
                Token: group.Key,
                After: group.Any(sequence => sequence.Count == depth + 1)
                    ? ""
                    : SequenceCondition([.. group], depth + 1, ahead + 1, dialect)))
            .GroupBy(item => item.After, item => item.Token, StringComparer.Ordinal)
            .OrderBy(group => group.Min())
            .Select(group => dialect.KindIsAny(PeekKindAt(ahead, dialect), group) + (group.Key.Length == 0 ? "" : $" && {group.Key}"))
            .ToList();
        return groups.Count == 1 ? groups[0] : "(" + string.Join(" || ", groups.Select(group => $"({group})")) + ")";
    }

    // True while rendering a guard's trial copy of a decision, which reads the
    // trial position `pos` and evaluates guards there.
    private bool trialDecision;

    // Operator loops test for a sealed operand only in a grammar that seals one,
    // so every other grammar's parser is generated as before.
    private bool hasSealedRules;

    // A grammar with `@attach` rules seals at levels, and its leveled loops
    // record their operands (RDPG-ANALYSIS-021, RDPG-RECOVERY-022).
    private bool hasLevelRules;

    // Numbers each loop's progress mark, so nested and sequential loops in one
    // function never share one.
    private int loopCounter;

    private string PeekKindAt(int depth, CSharpDialect dialect) =>
        trialDecision
            ? dialect.GuardPeekAtExpression("pos", depth)
            : depth == 0 ? dialect.PeekKindExpression() : dialect.PeekKindExpression(depth);

    private string GuardCall(int planId, CSharpDialect dialect) =>
        trialDecision ? dialect.GuardPlanTrialInvocationExpression(planId) : dialect.GuardPlanInvocationExpression(planId);

    private static void EmitLoopNoMatch(EmitStructuredLoop loop, CSharpDialect dialect)
    {
        if (loop.RecoveryCall is not { } recoveryCall)
        {
            dialect.EmitBreak();
            return;
        }

        using (dialect.Writer.If(dialect.InSetCondition(loop.StopSetId)))
            dialect.EmitBreak();
        dialect.EmitRecoveryCheckpoint();
        dialect.WriteLine($"{dialect.ParseCallLL(recoveryCall)};");
        dialect.EmitEnsureRecoveryProgress();
        dialect.EmitContinue();
    }

    private void EmitOptionalTokens(
        EmitStructuredOptionalTokens optional,
        bool hasEnclosingLoop,
        EmitParserFunction function,
        CSharpDialect dialect)
    {
        using (dialect.Writer.If(dialect.InSetCondition(optional.StartSetId)))
        {
            if (optional.Cases.Count == 1 && optional.Entries.Count == 0)
            {
                dialect.EmitObservedAlternative(function.RuleId, optional.Cases[0].ProdIndex);
                EmitStatements(optional.Cases[0].Body, RegionKind.OptionalInline, hasEnclosingLoop, function, dialect);
                return;
            }

            using (dialect.Writer.Switch(dialect.PeekKindExpression()))
            {
                EmitGroupedCaseBlocks(optional.Entries, optional.Cases, function, RegionKind.OptionalTokens, hasEnclosingLoop, dialect);
                using (dialect.Writer.DefaultCase())
                {
                    dialect.EmitBreak();
                }
            }
        }
    }

    private void EmitGroupedCaseBlocks(
        IReadOnlyList<EmitDecisionEntry> entries,
        IReadOnlyList<EmitStructuredCase> cases,
        EmitParserFunction function,
        RegionKind regionKind,
        bool hasEnclosingLoop,
        CSharpDialect dialect)
    {
        var casesByProd = cases.ToDictionary(c => c.ProdIndex);
        var named = entries.Select(entry => entry.LookaheadTokenId).ToHashSet();
        foreach (var group in entries.GroupBy(e => e.ProdIndex).OrderBy(g => g.Key))
        {
            var labels = CaseLabels(group.Select(entry => entry.LookaheadTokenId).Distinct(), named, dialect);

            using (dialect.Writer.Case(labels))
            {
                if (casesByProd.TryGetValue(group.Key, out var decisionCase))
                {
                    dialect.EmitObservedAlternative(function.RuleId, group.Key);
                    EmitStatements(decisionCase.Body, regionKind, hasEnclosingLoop, function, dialect);
                }
            }
        }
    }

    private void EmitGuardsDomain(ParserDslProgram view, CSharpDialect dialect)
    {
        if (view.GuardPlans.Count == 0)
        {
            return;
        }

        var usedAtoms = new HashSet<int>();
        var planExprs = new List<(EmitGuardPlan Plan, string Expr, int SplitModeId)>();
        foreach (var plan in view.GuardPlans)
        {
            // If the root node is a Split, extract the split mode and build the
            // inner expression without wrapping — the plan function will emit the
            // split scope as a using statement instead of a lambda wrapper.
            var rootNode = plan.RootNode >= 0 && plan.RootNode < view.GuardNodes.Count
                ? view.GuardNodes[plan.RootNode] : null;
            int splitModeId = -1;
            int exprNodeIndex = plan.RootNode;
            if (rootNode is { Kind: EmitGuardNodeKind.Split, Children.Count: > 0 })
            {
                splitModeId = rootNode.SplitModeId;
                exprNodeIndex = rootNode.Children[0];
            }

            var expr = BuildGuardExpression(exprNodeIndex, usedAtoms, view, dialect);
            planExprs.Add((plan, expr, splitModeId));
        }

        if (UsedAtomsNeedPatterns(usedAtoms, view))
        {
            EmitGuardParseFunctions(view, dialect);
            EmitGuardPatternDispatch(view, dialect);
        }

        EmitGuardAtomFunctions(usedAtoms, view, dialect);

        foreach (var (plan, expr, splitModeId) in planExprs)
        {
            var trials = GuardUses(plan.RootNode, EmitGuardAtomKind.Try, view);
            var takesTokens = trials || GuardUses(plan.RootNode, EmitGuardAtomKind.Sequence, view);
            dialect.EmitGuardPlanFunction(plan, expr, splitModeId, memo: trials, keepSeal: hasSealedRules && takesTokens && !trials, sealLevels: hasLevelRules);
            dialect.WriteLine();
        }
    }

    // Whether the guard expression under `nodeIndex` holds an atom of `kind`.
    private static bool GuardUses(int nodeIndex, EmitGuardAtomKind kind, ParserDslProgram view)
    {
        if (nodeIndex < 0 || nodeIndex >= view.GuardNodes.Count)
        {
            return false;
        }

        var node = view.GuardNodes[nodeIndex];
        if (node.Kind == EmitGuardNodeKind.Atom)
        {
            return node.AtomIndex >= 0 && node.AtomIndex < view.GuardAtoms.Count && view.GuardAtoms[node.AtomIndex].Kind == kind;
        }

        return node.Children.Any(child => GuardUses(child, kind, view));
    }

    private string BuildGuardExpression(int nodeIndex, HashSet<int> usedAtoms, ParserDslProgram view, CSharpDialect dialect)
    {
        if (nodeIndex < 0 || nodeIndex >= view.GuardNodes.Count)
        {
            return "false";
        }

        var node = view.GuardNodes[nodeIndex];
        switch (node.Kind)
        {
            case EmitGuardNodeKind.Or:
                {
                    var children = CollectChildExpressions(node, usedAtoms, view, dialect, out var hasChildren);
                    return hasChildren ? $"({string.Join(" || ", children)})" : "false";
                }
            case EmitGuardNodeKind.And:
                {
                    var children = CollectChildExpressions(node, usedAtoms, view, dialect, out var hasChildren);
                    return hasChildren ? $"({string.Join(" && ", children)})" : "true";
                }
            case EmitGuardNodeKind.Not:
                {
                    if (node.Children.Count == 0)
                    {
                        return "true";
                    }

                    var expr = BuildGuardExpression(node.Children[0], usedAtoms, view, dialect);
                    return $"!({expr})";
                }
            case EmitGuardNodeKind.Split:
                {
                    if (node.Children.Count == 0)
                    {
                        return "false";
                    }

                    // A guard's root split is the plan function's own scope
                    // (EmitGuardsDomain). A split further in scopes only the
                    // expression it wraps.
                    var inner = BuildGuardExpression(node.Children[0], usedAtoms, view, dialect);
                    return node.SplitModeId < 0 ? inner : dialect.GuardInSplitExpression(node.SplitModeId, inner);
                }
            case EmitGuardNodeKind.Atom:
            default:
                {
                    var atomIndex = node.AtomIndex;
                    if (atomIndex < 0 || atomIndex >= view.GuardAtoms.Count)
                    {
                        return "false";
                    }

                    usedAtoms.Add(atomIndex);
                    return GuardAtomCallExpr(atomIndex, dialect);
                }
        }
    }

    private IEnumerable<string> CollectChildExpressions(
        EmitGuardNode node,
        HashSet<int> usedAtoms,
        ParserDslProgram view,
        CSharpDialect dialect,
        out bool hasChildren)
    {
        var list = new List<string>(node.Children.Count);
        foreach (var child in node.Children)
        {
            list.Add(BuildGuardExpression(child, usedAtoms, view, dialect));
        }

        hasChildren = list.Count > 0;
        return list;
    }

    private static string GuardAtomFunctionName(int atomIndex, CSharpDialect dialect)
        => dialect.GuardAtomFunctionName(atomIndex);

    private static string GuardAtomCallExpr(int atomIndex, CSharpDialect dialect)
        => dialect.GuardAtomCallExpression(atomIndex);

    private void EmitGuardAtomFunctions(ISet<int> usedAtoms, ParserDslProgram view, CSharpDialect dialect)
    {
        foreach (var atomIndex in usedAtoms.OrderBy(i => i))
        {
            if (atomIndex < 0 || atomIndex >= view.GuardAtoms.Count)
            {
                continue;
            }

            var atom = view.GuardAtoms[atomIndex];
            var functionName = GuardAtomFunctionName(atomIndex, dialect);
            using (dialect.BeginGuardAtomFunction(functionName))
            {
                EmitGuardAtomBody(atom, dialect);
            }

            dialect.WriteLine();
        }
    }

    private void EmitGuardAtomBody(EmitGuardAtom atom, CSharpDialect dialect)
    {
        switch (atom.Kind)
        {
            case EmitGuardAtomKind.Any:
                EmitGuardAny(atom, dialect);
                break;
            case EmitGuardAtomKind.Sequence:
                EmitGuardSequence(atom, dialect);
                break;
            case EmitGuardAtomKind.Try:
                EmitGuardTry(atom, dialect);
                break;
            case EmitGuardAtomKind.Newline:
                dialect.WriteLine($"return {dialect.GuardNewlineBeforeExpression("basePos")};");
                break;
            case EmitGuardAtomKind.Level:
                dialect.WriteLine($"return OperandAllows(basePos, {atom.Level});");
                break;
            default:
                dialect.WriteLine("return false;");
                break;
        }
    }

    private void EmitGuardAny(EmitGuardAtom atom, CSharpDialect dialect)
    {
        var tokenIds = atom.Args.Where(arg => arg.Kind == EmitGuardArgKind.Token).Select(arg => arg.Id).ToList();
        if (tokenIds.Count == 0)
        {
            dialect.WriteLine("return false;");
            return;
        }

        dialect.EmitGuardAnyLoadKind();

        var expr = BuildTokenComparison("k", tokenIds, dialect);
        dialect.WriteLine($"return {expr};");
    }

    private void EmitGuardSequence(EmitGuardAtom atom, CSharpDialect dialect)
    {
        if (atom.Args.Any(arg => arg.Kind == EmitGuardArgKind.Pattern))
        {
            dialect.WriteLine("return false;");
            return;
        }

        dialect.EmitGuardSequenceStart();
        foreach (var arg in atom.Args)
        {
            dialect.WriteLine($"if (!{dialect.GuardExpectExpression(arg.Id)}) return false;");
        }

        dialect.WriteLine("return true;");
    }

    private void EmitGuardTry(EmitGuardAtom atom, CSharpDialect dialect)
    {
        dialect.EmitGuardSequenceStart();
        foreach (var arg in atom.Args)
        {
            if (arg.Kind == EmitGuardArgKind.Token)
            {
                dialect.WriteLine($"if (!{dialect.GuardExpectExpression(arg.Id)}) return false;");
            }
            else
            {
                dialect.WriteLine($"if (!{dialect.GuardTryPatternExpression(arg.Id)}) return false;");
            }
        }

        dialect.WriteLine("return true;");
    }

    private void EmitGuardParseFunctions(ParserDslProgram view, CSharpDialect dialect)
    {
        var prattSpecs = CollectGuardReachablePrattSpecs(view);
        if (view.GuardRules.Count == 0 && prattSpecs.Count == 0)
        {
            return;
        }

        var rules = view.GuardRules.OrderBy(static r => r.RuleId);

        foreach (var rule in rules)
        {
            if (rule.Decision is { } decision && rule.Productions.Count > 1)
            {
                using (dialect.BeginGuardDecisionFunction(rule.RuleId))
                {
                    trialDecision = true;
                    try
                    {
                        EmitDecisionPlan(decision, dialect);
                    }
                    finally
                    {
                        trialDecision = false;
                    }
                }

                dialect.WriteLine();
            }

            var sealsTrial = rule.Sealed || rule.SealLevel is not null;
            if (sealsTrial)
            {
                // A rule both `@sealed` and `@attach`ed seals the trial fully.
                dialect.EmitSealedGuardParseFunction(rule.RuleId, rule.Sealed ? null : rule.SealLevel, rule.SealLevel);
                dialect.WriteLine();
            }

            using (dialect.BeginGuardParseFunction(rule.RuleId, sealsTrial))
            {
                if (rule.SplitModeId >= 0)
                {
                    dialect.WriteLine(dialect.SplitScopeStatement(rule.SplitModeId));
                }

                EmitGuardParseFunctionBody(rule, dialect);
            }

            dialect.WriteLine();
        }

        foreach (var spec in prattSpecs)
        {
            EmitGuardPrattFunctions(view, spec, dialect);
        }
    }

    // A Pratt rule has no BNF productions, so a guard that trial-parses into one
    // needs a guard-mode walk of its operator table rather than a guard-parse
    // function built from productions.
    private static List<EmitPrattSpec> CollectGuardReachablePrattSpecs(ParserDslProgram view)
    {
        if (view.PrattSpecs.Count == 0)
        {
            return [];
        }

        var referenced = new HashSet<int>();
        foreach (var rule in view.GuardRules)
        {
            foreach (var production in rule.Productions)
            {
                foreach (var symbol in production.Symbols)
                {
                    if (symbol.Kind == EmitGuardSymbolKind.NonTerminal)
                    {
                        referenced.Add(symbol.Id);
                    }
                }
            }
        }

        foreach (var dispatch in view.GuardPatternDispatch)
        {
            referenced.Add(dispatch.RuleId);
        }

        return [.. view.PrattSpecs
            .Where(spec => referenced.Contains(spec.RuleId))
            .OrderBy(spec => spec.RuleId)];
    }

    private void EmitGuardPrattFunctions(ParserDslProgram view, EmitPrattSpec spec, CSharpDialect dialect)
    {
        using (dialect.BeginGuardParseFunction(spec.RuleId))
        {
            dialect.WriteLine("return " + dialect.GuardPrattCallExpression(spec.RuleId, spec.Entry.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ";");
        }

        dialect.WriteLine();

        using (dialect.BeginGuardPrattFunction(spec.RuleId))
        {
            EmitGuardPrattBody(view, spec, dialect);
        }

        dialect.WriteLine();
    }

    private void EmitGuardPrattBody(ParserDslProgram view, EmitPrattSpec spec, CSharpDialect dialect)
    {
        // Prefix operators, then the atom, in the order the parsing walk uses.
        dialect.WriteLine("var prefixBp = -1;");
        if (spec.Leveled)
        {
            dialect.WriteLine("var level = int.MaxValue;");
            if (spec.InfixOps.Count > 0) dialect.WriteLine("var ceiling = int.MaxValue;");
        }

        if (spec.PrefixOps.Count > 0)
        {
            using (dialect.Writer.Switch(dialect.GuardPeekAtExpression("pos", 0)))
            {
                var named = spec.PrefixOps.Select(op => op.TokenId).ToHashSet();
                foreach (var op in spec.PrefixOps)
                {
                    dialect.WriteLine(CaseLine(op.TokenId, named, dialect) + " prefixBp = " + op.Prec + "; break;");
                }

                dialect.WriteLine("default: break;");
            }
        }

        using (dialect.Writer.If("prefixBp >= 0"))
        {
            dialect.EmitGuardAdvance();
            dialect.WriteLine("if (!" + dialect.GuardPrattCallExpression(spec.RuleId, "prefixBp") + ") return false;");
            if (spec.Leveled)
            {
                dialect.WriteLine("level = prefixBp;");
                if (spec.InfixOps.Count > 0) dialect.WriteLine("ceiling = prefixBp;");
            }
        }

        if (spec.Operands)
        {
            // The trial records its operand as the parse does (RDPG-ANALYSIS-021(3)).
            using (dialect.Writer.If("prefixBp < 0"))
            {
                dialect.WriteLine("GuardBeginOperand(pos, minBp);");
                using (dialect.Writer.If("!" + dialect.GuardProductionNonTerminalExpression(spec.AtomRuleId)))
                {
                    dialect.WriteLine("GuardEndOperand();");
                    dialect.WriteLine("return false;");
                }

                dialect.WriteLine("GuardEndOperand();");
            }
        }
        else
        {
            using (dialect.Writer.If("prefixBp < 0 && !" + dialect.GuardProductionNonTerminalExpression(spec.AtomRuleId)))
            {
                dialect.WriteLine("return false;");
            }
        }

        var suffixCalls = spec.TokenSuffixes.Select(s => s.Call.RuleId).ToList();
        suffixCalls.AddRange(spec.VirtualSuffixes.Select(s => s.Call.RuleId));

        using (dialect.Writer.LoopForever())
        {
            if (spec.Operands)
            {
                EmitSealedLevel("GuardSealed", "GuardSealLevel", spec, dialect);
            }
            else if (hasSealedRules)
            {
                dialect.WriteLine("if (GuardSealed) break;");
            }

            dialect.WriteLine("var k = " + dialect.GuardPeekAtExpression("pos", 0) + ";");
            dialect.WriteLine("var bp = -1;");
            dialect.WriteLine("var rightAssoc = false;");
            if (suffixCalls.Count > 0)
            {
                // A table without suffix rules never reads it.
                dialect.WriteLine("var suffixIndex = -1;");
            }

            // step: 0 nothing applies, 1 postfix, 2 suffix rule, 3 infix.
            dialect.WriteLine("var step = 0;");

            EmitGuardPrattClassification(view, spec, dialect);

            using (dialect.Writer.If("step == 0 || bp < minBp"))
            {
                dialect.WriteLine("break;");
            }

            if (spec.Leveled)
            {
                dialect.WriteLine("level = bp;");
            }

            using (dialect.Writer.If("step == 1"))
            {
                dialect.EmitGuardAdvance();
                dialect.WriteLine("continue;");
            }

            using (dialect.Writer.If("step == 3"))
            {
                dialect.EmitGuardAdvance();
                dialect.WriteLine("if (!" + dialect.GuardPrattCallExpression(spec.RuleId, "rightAssoc ? bp : bp + 1") + ") return false;");
                if (spec.Leveled && spec.InfixOps.Count > 0)
                {
                    dialect.WriteLine("ceiling = rightAssoc ? bp : bp + 1;");
                }

                dialect.WriteLine("continue;");
            }

            if (suffixCalls.Count == 0)
            {
                dialect.WriteLine("break;");
            }
            else
            {
                using (dialect.Writer.Switch("suffixIndex"))
                {
                    for (var i = 0; i < suffixCalls.Count; i++)
                    {
                        dialect.WriteLine("case " + i + ": if (!" + dialect.GuardProductionNonTerminalExpression(suffixCalls[i]) + ") return false; break;");
                    }

                    dialect.WriteLine("default: return false;");
                }

                dialect.WriteLine("continue;");
            }
        }

        dialect.WriteLine("return true;");
    }

    private void EmitGuardPrattClassification(ParserDslProgram view, EmitPrattSpec spec, CSharpDialect dialect)
    {
        // In a leveled table a postfix or suffix that binds tighter than the
        // operand so far is no candidate, and the walk goes on to the next.
        string leveled(int prec) => spec.Leveled ? prec + " <= level && " : "";

        foreach (var op in spec.PostfixOps)
        {
            using (dialect.Writer.If("step == 0 && " + leveled(op.Prec) + dialect.KindIs("k", op.TokenId)))
            {
                dialect.WriteLine("step = 1; bp = " + op.Prec + ";");
            }
        }

        for (var i = 0; i < spec.TokenSuffixes.Count; i++)
        {
            using (dialect.Writer.If("step == 0 && " + leveled(spec.TokenSuffixes[i].Prec) + dialect.KindIs("k", spec.TokenSuffixes[i].TokenId)))
            {
                dialect.WriteLine("step = 2; bp = " + spec.TokenSuffixes[i].Prec + "; suffixIndex = " + i + ";");
            }
        }

        // A virtual suffix is selected by its guard, evaluated where the walk is.
        for (var i = 0; i < spec.VirtualSuffixes.Count; i++)
        {
            var virtualSuffix = spec.VirtualSuffixes[i];
            if (virtualSuffix.GuardPlanId < 0)
            {
                continue;
            }

            using (dialect.Writer.If("step == 0 && " + leveled(virtualSuffix.Prec) + dialect.GuardPlanTrialInvocationExpression(virtualSuffix.GuardPlanId)))
            {
                dialect.WriteLine("step = 2; bp = " + virtualSuffix.Prec + "; suffixIndex = " + (spec.TokenSuffixes.Count + i) + ";");
            }
        }

        foreach (var op in spec.InfixOps)
        {
            using (dialect.Writer.If("step == 0 && " + (spec.Leveled ? op.Prec + " < ceiling && " : "") + (spec.Leveled && op.Over > 0 ? "(level < " + op.Prec + " || level >= " + op.Over + ") && " : "") + dialect.KindIs("k", op.TokenId)))
            {
                dialect.WriteLine("step = 3; bp = " + op.Prec + "; rightAssoc = " + (op.RightAssociative ? "true" : "false") + ";");
            }
        }
    }

    private void EmitGuardParseFunctionBody(EmitGuardRulePayload rule, CSharpDialect dialect)
    {
        // The parser's own decision picks the production, so a trial parse takes
        // exactly the path the real parse would.
        if (rule.Decision is not null && rule.Productions.Count > 1 && IsRepeat(rule))
        {
            EmitGuardRepeatBody(rule, dialect);
            return;
        }

        if (rule.Decision is not null && rule.Productions.Count > 1)
        {
            using (dialect.Writer.Switch(dialect.GuardDecisionInvocationExpression(rule.RuleId)))
            {
                for (var index = 0; index < rule.Productions.Count; index++)
                {
                    var productionCondition = BuildGuardProductionCondition(rule.Productions[index], dialect);
                    using (dialect.Writer.Case([index.ToString()]))
                    {
                        dialect.WriteLine(string.IsNullOrEmpty(productionCondition) ? "return true;" : $"return {productionCondition};");
                    }
                }

                // Where the parser would skip an optional or end a repeat on a
                // token its decision does not name, the trial matches nothing too.
                var matchesNothing = rule.Productions.Any(p => string.IsNullOrEmpty(BuildGuardProductionCondition(p, dialect)));
                dialect.WriteLine(matchesNothing ? "default: return true;" : "default: return false;");
            }

            return;
        }

        if (rule.Productions.Count == 0)
        {
            dialect.WriteLine("return false;");
            return;
        }

        if (rule.Productions.Count == 1)
        {
            EmitGuardProduction(rule.Productions[0], dialect);
            dialect.WriteLine("return true;");
            return;
        }

        dialect.EmitGuardParseStartDeclaration();
        foreach (var prod in rule.Productions)
        {
            var condition = BuildGuardProductionCondition(prod, dialect);
            dialect.WriteLine("pos = start;");
            if (string.IsNullOrEmpty(condition))
            {
                dialect.WriteLine("return true;");
                return;
            }

            dialect.WriteLine($"if ({condition}) return true;");
        }

        dialect.WriteLine("pos = start;");
        dialect.WriteLine("return false;");
    }

    // Each body of a repeat ends in the repeat itself.
    private static bool IsRepeat(EmitGuardRulePayload rule) =>
        rule.Productions.Any(static production => production.Symbols.Count > 1) &&
        rule.Productions.All(production => IsEmpty(production) ||
            production.Symbols.Count > 1 && production.Symbols[^1] is { Kind: EmitGuardSymbolKind.NonTerminal } last && last.Id == rule.RuleId);

    private static bool IsEmpty(EmitGuardProduction production) => production.Symbols.All(static symbol => symbol.Kind == EmitGuardSymbolKind.Epsilon);

    // The parser goes round a repeat, and so does a trial parse of it: the items of a list are beside each other, and none is
    // nested in the one before (RDPG-CONTRACT-013(3)).
    private void EmitGuardRepeatBody(EmitGuardRulePayload rule, CSharpDialect dialect)
    {
        using (dialect.Writer.LoopForever())
        {
            dialect.EmitGuardParseStartDeclaration();
            using (dialect.Writer.Switch(dialect.GuardDecisionInvocationExpression(rule.RuleId)))
            {
                for (var index = 0; index < rule.Productions.Count; index++)
                {
                    var production = rule.Productions[index];
                    using (dialect.Writer.Case([index.ToString()]))
                    {
                        if (IsEmpty(production))
                        {
                            dialect.WriteLine("return true;");
                            continue;
                        }

                        EmitGuardProduction(production with { Symbols = [.. production.Symbols.Take(production.Symbols.Count - 1)] }, dialect);
                        dialect.WriteLine("if (pos == start) return true;");
                        dialect.WriteLine("continue;");
                    }
                }

                dialect.WriteLine(rule.Productions.Any(IsEmpty) ? "default: return true;" : "default: return false;");
            }
        }
    }

    private void EmitGuardPatternDispatch(ParserDslProgram view, CSharpDialect dialect)
    {
        if (view.GuardPatternDispatch.Count == 0)
        {
            return;
        }

        using (dialect.BeginGuardPatternDispatchFunction())
        {
            using (dialect.Writer.Switch("patternId"))
            {
                foreach (var dispatch in view.GuardPatternDispatch)
                {
                    using (dialect.Writer.Case([dispatch.PatternId.ToString()]))
                    {
                        dialect.WriteLine($"return {dialect.GuardPatternDispatchCallExpression(dispatch.RuleId)};");
                    }
                }

                using (dialect.Writer.DefaultCase())
                {
                    dialect.WriteLine("return false;");
                }
            }
        }

        dialect.WriteLine();
    }

    private bool UsedAtomsNeedPatterns(ISet<int> usedAtoms, ParserDslProgram view)
    {
        foreach (var atomIndex in usedAtoms)
        {
            if (atomIndex < 0 || atomIndex >= view.GuardAtoms.Count)
            {
                continue;
            }

            if (view.GuardAtoms[atomIndex].Args.Any(arg => arg.Kind == EmitGuardArgKind.Pattern))
            {
                return true;
            }
        }

        return false;
    }

    private void EmitGuardProduction(EmitGuardProduction production, CSharpDialect dialect)
    {
        var condition = BuildGuardProductionCondition(production, dialect);
        if (string.IsNullOrEmpty(condition))
        {
            return;
        }

        dialect.WriteLine($"if (!({condition})) return false;");
    }

    private string BuildGuardProductionCondition(EmitGuardProduction production, CSharpDialect dialect)
    {
        var parts = new List<string>();
        foreach (var symbol in production.Symbols)
        {
            switch (symbol.Kind)
            {
                case EmitGuardSymbolKind.Terminal:
                    parts.Add(dialect.GuardProductionTerminalExpression(symbol.Id));
                    break;
                case EmitGuardSymbolKind.NonTerminal:
                    parts.Add(dialect.GuardProductionNonTerminalExpression(symbol.Id));
                    break;
            }
        }

        return string.Join(" && ", parts);
    }

    private string BuildTokenComparison(string tokenVar, IReadOnlyList<int> tokenIds, CSharpDialect dialect)
    {
        if (tokenIds.Count == 0)
        {
            return "false";
        }

        return string.Join(" || ", tokenIds.Select(id => dialect.KindIs(tokenVar, id)));
    }

    private void EmitDecisionDomain(ParserDslProgram view, CSharpDialect dialect)
    {
        var functions = view.DecisionFunctions.OrderBy(static f => f.RuleId);

        foreach (var function in functions)
        {
            if (!view.DecisionById.TryGetValue(function.PlanId, out var plan))
            {
                continue;
            }

            using (dialect.BeginDecisionFunction(function.RuleId))
            {
                EmitDecisionPlan(plan, dialect);
            }

            dialect.WriteLine();
        }
    }

    private void EmitDecisionPlan(EmitDecisionPlan plan, CSharpDialect dialect)
    {
        switch (plan.Kind)
        {
            case EmitDispatchKind.Switch1:
                EmitSwitch1(plan.Entries, dialect);
                return;
            case EmitDispatchKind.IfChain1:
                EmitIfChain1(plan.Entries, plan.DefaultProdIndex, dialect);
                return;
            case EmitDispatchKind.SwitchK:
                EmitSwitchK(plan.LookaheadEntries, dialect);
                return;
            case EmitDispatchKind.GuardedDispatch:
                EmitGuardedDispatch(plan.Entries, plan.DefaultProdIndex, plan.CoverageSetId, dialect);
                return;
            case EmitDispatchKind.Guarded:
                EmitGuarded(plan.Entries, plan.GuardEntries ?? [], dialect);
                return;
            case EmitDispatchKind.Fallback:
                EmitFallback(plan.Entries, plan.DefaultProdIndex, plan.CoverageSetId, dialect);
                return;
            default:
                dialect.WriteLine("return -1;");
                return;
        }
    }

    private void EmitSwitch1(IReadOnlyList<EmitDecisionEntry> entries, CSharpDialect dialect)
    {
        if (entries.Count == 0)
        {
            dialect.WriteLine("return -1;");
            return;
        }

        using (dialect.Writer.Switch(PeekKindAt(0, dialect)))
        {
            EmitSwitchByProd(entries, Named(entries), dialect);
            dialect.WriteLine("default: return -1;");
        }
    }

    private void EmitIfChain1(IReadOnlyList<EmitDecisionEntry> entries, int defaultProd, CSharpDialect dialect)
    {
        if (entries.Count == 0)
        {
            dialect.WriteLine($"return {defaultProd};");
            return;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var prefix = i == 0 ? "if" : "else if";
            dialect.WriteLine($"{prefix} ({dialect.KindIs(PeekKindAt(0, dialect), entry.LookaheadTokenId)}) return {entry.ProdIndex};");
        }
        dialect.WriteLine($"return {defaultProd};");
    }

    private void EmitSwitchK(IReadOnlyList<EmitDecisionLookaheadEntry> entries, CSharpDialect dialect)
    {
        if (entries.Count == 0)
        {
            dialect.WriteLine("return -1;");
            return;
        }

        EmitLookaheadSwitch(entries, depth: 0, dialect);
    }

    // Switches on the token at `depth` below a prefix every entry here shares. A
    // token that settles its production is a grouped case; one that needs more
    // lookahead nests the next switch; the entry that is the prefix itself, if
    // any, takes every other token.
    private void EmitLookaheadSwitch(IReadOnlyList<EmitDecisionLookaheadEntry> entries, int depth, CSharpDialect dialect)
    {
        var groups = entries
            .Where(entry => entry.LookaheadTokenIds.Count > depth)
            .GroupBy(entry => entry.LookaheadTokenIds[depth])
            .OrderBy(group => group.Key)
            .ToList();
        var settled = groups
            .Where(group => group.Count() == 1 && group.Single().LookaheadTokenIds.Count == depth + 1)
            .Select(group => new EmitDecisionEntry(group.Key, group.Single().ProdIndex))
            .ToList();
        var fallback = entries.FirstOrDefault(entry => entry.LookaheadTokenIds.Count == depth)?.ProdIndex ?? -1;

        using (dialect.Writer.Switch(PeekKindAt(depth, dialect)))
        {
            var named = groups.Select(group => group.Key).ToHashSet();
            EmitSwitchByProd(settled, named, dialect);
            foreach (var group in groups.Where(group => settled.All(entry => entry.LookaheadTokenId != group.Key)))
            {
                using (dialect.Writer.Case(CaseLabels([group.Key], named, dialect)))
                {
                    EmitLookaheadSwitch([.. group], depth + 1, dialect);
                }
            }

            dialect.WriteLine($"default: return {fallback};");
        }
    }

    // A token with guarded candidates gets its own case body: each guard in
    // declaration order, then the ordinary LL(1) choice left when every guard has
    // failed. Tokens without guards keep the plain grouped-by-production shape.
    private void EmitGuarded(
        IReadOnlyList<EmitDecisionEntry> entries,
        IReadOnlyList<EmitDecisionGuardEntry> guardEntries,
        CSharpDialect dialect)
    {
        if (entries.Count == 0 && guardEntries.Count == 0)
        {
            dialect.WriteLine("return -1;");
            return;
        }

        using (dialect.Writer.Switch(PeekKindAt(0, dialect)))
        {
            var named = Named(entries);
            named.UnionWith(guardEntries.Where(e => e.LookaheadTokenId >= 0).Select(e => e.LookaheadTokenId));
            EmitSwitchByProd(entries, named, dialect);

            // Tokens whose whole chain is identical share one case body, the way
            // EmitSwitchByProd shares a body across tokens taking one production.
            var chains = guardEntries
                .Where(e => e.LookaheadTokenId >= 0)
                .GroupBy(e => e.LookaheadTokenId)
                .Select(g => (Token: g.Key, Chain: g.ToArray()))
                .GroupBy(
                    item => string.Join(
                        ";",
                        item.Chain.Select(entry => $"{entry.GuardPlanId}:{entry.ProdIndex}:{FormatContinuations(entry)}")),
                    StringComparer.Ordinal)
                .Select(g => (Tokens: g.Select(item => item.Token).OrderBy(id => id).ToArray(), g.First().Chain))
                .OrderBy(g => g.Tokens[0]);

            foreach (var (tokens, chain) in chains)
            {
                using (dialect.Writer.Case(CaseLabels(tokens, named, dialect)))
                {
                    foreach (var entry in chain)
                    {
                        if (entry.GuardPlanId >= 0)
                        {
                            dialect.WriteLine($"if ({GuardCall(entry.GuardPlanId, dialect)}) return {entry.ProdIndex};");
                            continue;
                        }

                        if (entry.Continuations is { } continuations)
                        {
                            dialect.WriteLine($"if ({ContinuationCondition(continuations, dialect)}) return {entry.ProdIndex};");
                            continue;
                        }

                        dialect.WriteLine($"return {entry.ProdIndex};");
                    }
                }
            }

            // A @virtual production claims no token; its guard decides whatever
            // token no case above claims.
            var virtualEntries = guardEntries.Where(e => e.LookaheadTokenId < 0).ToList();
            if (virtualEntries.Count == 0)
            {
                dialect.WriteLine("default: return -1;");
                return;
            }

            using (dialect.Writer.DefaultCase())
            {
                foreach (var entry in virtualEntries)
                {
                    dialect.WriteLine($"if ({GuardCall(entry.GuardPlanId, dialect)}) return {entry.ProdIndex};");
                }

                dialect.WriteLine("return -1;");
            }
        }
    }

    private static string FormatContinuations(EmitDecisionGuardEntry entry) =>
        entry.Continuations is null
            ? ""
            : string.Join("|", entry.Continuations.Select(continuation => string.Join(",", continuation)));

    // The tokens after the switched-on one begin one of the continuations.
    private string ContinuationCondition(IReadOnlyList<IReadOnlyList<int>> continuations, CSharpDialect dialect) =>
        SequenceCondition(continuations, 0, 1, dialect);

    private void EmitGuardedDispatch(IReadOnlyList<EmitDecisionEntry> entries, int defaultProd, int coverageSetId, CSharpDialect dialect)
    {
        using (dialect.Writer.Switch(PeekKindAt(0, dialect)))
        {
            EmitSwitchByProd(entries, Named(entries), dialect);
            var fallback = defaultProd >= 0 ? $"{defaultProd}" : "-1";
            if (coverageSetId >= 0)
            {
                fallback = $"{dialect.InSetExpression(PeekKindAt(0, dialect), coverageSetId)} ? {defaultProd} : -1";
            }

            dialect.WriteLine($"default: return {fallback};");
        }
    }

    private void EmitFallback(IReadOnlyList<EmitDecisionEntry> entries, int defaultProd, int coverageSetId, CSharpDialect dialect)
    {
        using (dialect.Writer.Switch(PeekKindAt(0, dialect)))
        {
            EmitSwitchByProd(entries, Named(entries), dialect);
            if (defaultProd < 0)
            {
                dialect.WriteLine("default: return -1;");
            }
            else if (coverageSetId >= 0)
            {
                dialect.WriteLine($"default: return {dialect.InSetExpression(PeekKindAt(0, dialect), coverageSetId)} ? {defaultProd} : -1;");
            }
            else
            {
                dialect.WriteLine($"default: return {defaultProd};");
            }
        }
    }

    private static HashSet<int> Named(IReadOnlyList<EmitDecisionEntry> entries) =>
        entries.Select(entry => entry.LookaheadTokenId).ToHashSet();

    // A case's labels, and each soft token of a labelled token that no case of
    // the switch names (RDPG-CONTRACT-012(2)). `named` holds every token the
    // switch has a case for, and grows as soft tokens are placed.
    private static string[] CaseLabels(IEnumerable<int> tokenIds, HashSet<int> named, CSharpDialect dialect)
    {
        var labels = new List<int>();
        foreach (var tokenId in tokenIds)
        {
            labels.Add(tokenId);
            foreach (var soft in dialect.SoftTokensOf(tokenId))
            {
                if (named.Add(soft))
                {
                    labels.Add(soft);
                }
            }
        }

        return [.. labels.Select(dialect.TokenEnumRef)];
    }

    private static string CaseLine(int tokenId, HashSet<int> named, CSharpDialect dialect) =>
        string.Join(" ", CaseLabels([tokenId], named, dialect).Select(label => $"case {label}:"));

    private void EmitSwitchByProd(IReadOnlyList<EmitDecisionEntry> entries, HashSet<int> named, CSharpDialect dialect)
    {
        foreach (var group in entries.GroupBy(e => e.ProdIndex).OrderBy(g => g.Key))
        {
            var labels = CaseLabels(group.Select(entry => entry.LookaheadTokenId), named, dialect);
            using (dialect.Writer.Case(labels))
            {
                dialect.WriteLine($"return {group.Key};");
            }
        }
    }

    private void EmitRecoveryDomain(ParserDslProgram view, CSharpDialect dialect)
    {
        if (view.RecoveryFuncs.Count == 0)
        {
            return;
        }

        foreach (var recovery in view.RecoveryFuncs)
        {
            var followSpan = dialect.SetSpanExpr(recovery.FollowSetId);
            var syncSpan = dialect.SetSpanExpr(recovery.SyncSetId);
            var expectedSpan = dialect.SetSpanExpr(recovery.ExpectedSetId);

            using (dialect.BeginSyncFunction(recovery.RuleId))
            {
                dialect.EmitSyncRecoverCall(syncSpan, followSpan);
            }
            dialect.WriteLine();
            dialect.EmitExpectedFunction(recovery.RuleId, expectedSpan);
            dialect.WriteLine();
        }
    }

    private void EmitPratt(EmitPrattSpec spec, CSharpDialect dialect)
    {
        var parserFunction = dialect.ParseFunctionNameForRule(spec.RuleId);
        var bpFunction = $"{parserFunction}_bp";

        using (dialect.Block(dialect.PrattEntryHeader(parserFunction)))
        {
            dialect.WriteLine($"{bpFunction}({spec.Entry});");
        }
        dialect.WriteLine();

        using (dialect.Block(dialect.PrattBpHeader(bpFunction)))
        {
            EmitPrattBody(spec, bpFunction, dialect);
        }

        dialect.WriteLine();
    }

    // The left operand is built before the loop knows whether an operator
    // follows. Its place among the open node's children is marked first, and
    // each operator that binds opens its node over it (RDPG-CONTRACT-013(2)).
    private void EmitPrattBody(EmitPrattSpec spec, string bpFunction, CSharpDialect dialect)
    {
        dialect.WriteLine("var mark = Mark();");
        if (spec.Leveled)
        {
            // How tightly the operand built so far was bound: an atom as
            // tightly as can be, then by the last operator that took it.
            dialect.WriteLine("var level = int.MaxValue;");

            // What an operand's own loop was offered and did not take is not
            // taken here either: an infix operator must bind looser than the
            // least binding power the last operand was parsed at.
            if (spec.InfixOps.Count > 0) dialect.WriteLine("var ceiling = int.MaxValue;");
        }

        EmitPrattPrefix(spec, bpFunction, dialect);
        dialect.WriteLine();
        using (dialect.Writer.LoopForever())
        {
            // A sealed rule ended the operand: no operator continues it
            // (RDPG-CONTRACT-013(4)); an `@attach` rule did: no operator tighter
            // than its level does (RDPG-RECOVERY-022).
            if (spec.Operands)
            {
                EmitSealedLevel("Sealed", "SealLevel", spec, dialect);
            }
            else if (hasSealedRules)
            {
                dialect.WriteLine("if (Sealed) break;");
            }

            EmitPrattPostfix(spec, dialect);
            EmitPrattTokenSuffix(spec, dialect);
            EmitPrattVirtualSuffix(spec, dialect);
            EmitPrattInfix(spec, bpFunction, dialect);
            dialect.WriteLine("break;");
        }
    }

    // While sealed, the operand is as loosely bound as the seal's level: no
    // postfix, suffix or infix operator tighter than it applies (RDPG-RECOVERY-022).
    private static void EmitSealedLevel(string sealedExpr, string levelExpr, EmitPrattSpec spec, CSharpDialect dialect)
    {
        using (dialect.Writer.If(sealedExpr))
        {
            dialect.WriteLine($"if ({levelExpr} < level) level = {levelExpr};");
            if (spec.InfixOps.Count > 0)
            {
                dialect.WriteLine($"if ({levelExpr} < ceiling - 1) ceiling = {levelExpr} + 1;");
            }
        }
    }

    // A loop that records its operand marks where the atom begins and the
    // binding power it is read at (RDPG-ANALYSIS-021(2)).
    private static void EmitPrattAtom(EmitPrattSpec spec, CSharpDialect dialect)
    {
        if (spec.Operands)
        {
            dialect.WriteLine("BeginOperand(minBp);");
        }

        dialect.WriteLine($"{dialect.ParseCallLL(spec.AtomCall)};");
        if (spec.Operands)
        {
            dialect.WriteLine("EndOperand();");
        }
    }

    private void EmitPrattPrefix(EmitPrattSpec spec, string bpFunction, CSharpDialect dialect)
    {
        if (spec.PrefixOps.Count == 0)
        {
            EmitPrattAtom(spec, dialect);
            return;
        }

        dialect.WriteLine("var prefixBp = -1;");
        dialect.WriteLine($"var prefixOp = {dialect.DefaultTokenExpression()};");

        using (dialect.Writer.Switch(dialect.PeekKindExpression()))
        {
            var named = spec.PrefixOps.Select(op => op.TokenId).ToHashSet();
            foreach (var op in spec.PrefixOps)
            {
                dialect.WriteLine($"{CaseLine(op.TokenId, named, dialect)} prefixBp = {op.Prec}; prefixOp = {dialect.TokenEnumRef(op.TokenId)}; break;");
            }
            dialect.WriteLine("default: break;");
        }

        using (dialect.Block("if (prefixBp >= 0)"))
        {
            dialect.WriteLine(dialect.EnterNodeStatement(spec.RuleId));
            dialect.WriteLine("Expect(prefixOp);");
            dialect.WriteLine($"{bpFunction}(prefixBp);");
            dialect.WriteLine(dialect.ExitNodeStatement(spec.RuleId));
            if (spec.Leveled)
            {
                dialect.WriteLine("level = prefixBp;");
                if (spec.InfixOps.Count > 0) dialect.WriteLine("ceiling = prefixBp;");
            }
        }
        using (dialect.Block("else"))
        {
            EmitPrattAtom(spec, dialect);
        }
    }

    private void EmitPrattPostfix(EmitPrattSpec spec, CSharpDialect dialect)
    {
        if (spec.PostfixOps.Count == 0)
        {
            return;
        }

        dialect.WriteLine("{");
        using (dialect.Indent())
        {
            dialect.WriteLine("var bp = -1;");
            dialect.WriteLine($"var op = {dialect.DefaultTokenExpression()};");

            using (dialect.Writer.Switch(dialect.PeekKindExpression()))
            {
                var named = spec.PostfixOps.Select(op => op.TokenId).ToHashSet();
                foreach (var op in spec.PostfixOps)
                {
                    dialect.WriteLine($"{CaseLine(op.TokenId, named, dialect)} bp = {op.Prec}; op = {dialect.TokenEnumRef(op.TokenId)}; break;");
                }
                dialect.WriteLine("default: break;");
            }
            dialect.WriteLine();

            using (dialect.Block(spec.Leveled ? "if (bp >= minBp && bp != -1 && bp <= level)" : "if (bp >= minBp && bp != -1)"))
            {
                dialect.WriteLine(dialect.EnterAtStatement(spec.RuleId));
                dialect.WriteLine("Expect(op);");
                dialect.WriteLine(dialect.ExitNodeStatement(spec.RuleId));
                if (spec.Leveled)
                {
                    dialect.WriteLine("level = bp;");
                }

                dialect.WriteLine("continue;");
            }
        }
        dialect.WriteLine("}");

        dialect.WriteLine();
    }

    private void EmitPrattTokenSuffix(EmitPrattSpec spec, CSharpDialect dialect)
    {
        if (spec.TokenSuffixes.Count == 0)
        {
            return;
        }

        dialect.WriteLine("{");
        using (dialect.Indent())
        {
            dialect.WriteLine("var bp = -1;");
            dialect.WriteLine("var suffixIndex = -1;");

            using (dialect.Writer.Switch(dialect.PeekKindExpression()))
            {
                var named = spec.TokenSuffixes.Select(suffix => suffix.TokenId).ToHashSet();
                for (var i = 0; i < spec.TokenSuffixes.Count; i++)
                {
                    var suffix = spec.TokenSuffixes[i];
                    dialect.WriteLine($"{CaseLine(suffix.TokenId, named, dialect)} bp = {suffix.Prec}; suffixIndex = {i}; break;");
                }
                dialect.WriteLine("default: break;");
            }
            dialect.WriteLine();

            using (dialect.Block(spec.Leveled ? "if (bp >= minBp && suffixIndex != -1 && bp <= level)" : "if (bp >= minBp && suffixIndex != -1)"))
            {
                dialect.WriteLine(dialect.EnterAtStatement(spec.RuleId));

                using (dialect.Writer.Switch("suffixIndex"))
                {
                    for (var i = 0; i < spec.TokenSuffixes.Count; i++)
                    {
                        var suffix = spec.TokenSuffixes[i];
                        dialect.WriteLine($"case {i}: {dialect.ParseCallLL(suffix.Call)}; break;");
                    }
                    dialect.WriteLine("default: break;");
                }

                dialect.WriteLine(dialect.ExitNodeStatement(spec.RuleId));
                if (spec.Leveled)
                {
                    dialect.WriteLine("level = bp;");
                }

                dialect.WriteLine("continue;");
            }
        }
        dialect.WriteLine("}");

        dialect.WriteLine();
    }

    private void EmitPrattVirtualSuffix(EmitPrattSpec spec, CSharpDialect dialect)
    {
        if (spec.VirtualSuffixes.Count == 0)
        {
            return;
        }

        dialect.WriteLine("{");
        using (dialect.Indent())
        {
            var ordered = spec.VirtualSuffixes
                .Select(static (suffix, index) => (suffix, index))
                .OrderByDescending(static x => x.suffix.Prec)
                .ThenBy(static x => x.index)
                .Select(static x => x.suffix);

            foreach (var suffix in ordered)
            {
                var guardExpr = suffix.GuardPlanId < 0 ? "true" : dialect.GuardPlanInvocationExpression(suffix.GuardPlanId);
                var levelTest = spec.Leveled ? $" && {suffix.Prec} <= level" : "";
                using (dialect.Block($"if ({suffix.Prec} >= minBp{levelTest} && {guardExpr})"))
                {
                    dialect.WriteLine(dialect.EnterAtStatement(spec.RuleId));
                    dialect.WriteLine($"{dialect.ParseCallLL(suffix.Call)};");
                    dialect.WriteLine(dialect.ExitNodeStatement(spec.RuleId));
                    if (spec.Leveled)
                    {
                        dialect.WriteLine($"level = {suffix.Prec};");
                    }

                    dialect.WriteLine("continue;");
                }
            }
        }
        dialect.WriteLine("}");
        dialect.WriteLine();
    }

    private void EmitPrattInfix(EmitPrattSpec spec, string bpFunction, CSharpDialect dialect)
    {
        if (spec.InfixOps.Count == 0)
        {
            return;
        }

        dialect.WriteLine("{");
        using (dialect.Indent())
        {
            dialect.WriteLine("var bp = -1;");
            dialect.WriteLine("var rightAssoc = false;");
            var anyOver = spec.Leveled && spec.InfixOps.Any(static op => op.Over > 0);
            if (anyOver)
            {
                dialect.WriteLine("var over = 0;");
            }

            using (dialect.Writer.Switch(dialect.PeekKindExpression()))
            {
                var named = spec.InfixOps.Select(op => op.TokenId).ToHashSet();
                foreach (var op in spec.InfixOps)
                {
                    var overSet = spec.Leveled && op.Over > 0 ? $" over = {op.Over};" : "";
                    dialect.WriteLine($"{CaseLine(op.TokenId, named, dialect)} bp = {op.Prec}; rightAssoc = {(op.RightAssociative ? "true" : "false")};{overSet} break;");
                }
                dialect.WriteLine("default: break;");
            }
            dialect.WriteLine();

            using (dialect.Block(spec.Leveled
                ? (anyOver ? "if (bp >= minBp && bp != -1 && bp < ceiling && (level < bp || level >= over))" : "if (bp >= minBp && bp != -1 && bp < ceiling)")
                : "if (bp >= minBp && bp != -1)"))
            {
                dialect.WriteLine(dialect.EnterAtStatement(spec.RuleId));
                dialect.WriteLine($"Expect({dialect.PeekKindExpression()});");
                dialect.WriteLine($"{bpFunction}(rightAssoc ? bp : (bp + 1));");
                dialect.WriteLine(dialect.ExitNodeStatement(spec.RuleId));
                if (spec.Leveled)
                {
                    dialect.WriteLine("level = bp;");
                    dialect.WriteLine("ceiling = rightAssoc ? bp : (bp + 1);");
                }

                dialect.WriteLine("continue;");
            }
        }
        dialect.WriteLine("}");

        dialect.WriteLine();
    }
}
