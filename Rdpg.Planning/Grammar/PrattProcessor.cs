using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public sealed class PrattProcessor(
    AstGrammar ast,
    SymbolContext sym,
    SymbolResolver resolver,
    IInterner interner,
    DiagSink diags,
    GrammarModel grammarModel)
{
    private readonly GuardCompiler guardCompiler = new(ast, sym, resolver, interner, diags, grammarModel);

    // A table's operators and `@over`s, resolved once for every entry that selects
    // them (RDPG-GRAMMAR-007(1)).
    private readonly Dictionary<AstOPOperator, ResolvedOperator> resolvedOperators = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AstOPPrecDecl, int> resolvedOvers = new(ReferenceEqualityComparer.Instance);

    // Valid is false for an operator that reported why it cannot be lowered. A
    // token suffix whose own rule did not resolve is still valid: an entry may
    // give it a production of its own.
    private readonly record struct ResolvedOperator(bool Valid, TokenId Token, RuleId SuffixRule, int PatternNameTextId);

    // RDPG-GRAMMAR-016: each `@op(Table)` entry is planned as a Pratt table of its
    // own: the levels it selects, at the binding powers the table gives them,
    // less what it excepts, with its own productions for the suffixes it names.
    public void LowerOperatorEntries()
    {
        foreach (var table in ast.Blocks.OfType<AstOperatorsBlock>())
        {
            ResolveTable(table);
        }

        foreach (var (specId, (entry, table)) in sym.EntryBySpec.OrderBy(pair => pair.Key.Value))
        {
            if (!sym.GlobalRuleByName.TryGetValue(entry.Name.TextId, out var targetRule) || table is null)
            {
                continue;
            }

            var atomRule = ResolveAtom(entry);
            if (atomRule.Value < 0 || !TrySelectLevels(entry, table, out var low, out var high))
            {
                continue;
            }

            var excepted = ReadExcepted(entry);
            var replaced = ReadSuffixProductions(entry);

            var prefixOps = new List<PrattOp>();
            var infixOps = new List<PrattOp>();
            var postfixOps = new List<PrattOp>();
            var suffixOps = new List<PrattSuffix>();

            for (var levelIndex = low; levelIndex <= high; levelIndex++)
            {
                var prec = OperatorTablesCollector.BindingPower(levelIndex);
                foreach (var pd in table.Levels[levelIndex].Decls)
                {
                    var over = resolvedOvers[pd];
                    foreach (var op in pd.Operators)
                    {
                        if (IsExcepted(op, pd.Fixity, excepted))
                        {
                            continue;
                        }

                        var infixBefore = infixOps.Count;
                        LowerOneOperator(op, pd.Fixity, prec, specId, replaced, prefixOps, infixOps, postfixOps, suffixOps);
                        if (over > 0)
                        {
                            for (var added = infixBefore; added < infixOps.Count; added++)
                            {
                                infixOps[added] = infixOps[added] with { Over = over };
                            }
                        }
                    }
                }
            }

            foreach (var (arg, _) in excepted.Where(pair => !pair.Value.Used))
            {
                diags.Error(arg.Span, "OP_EXCEPT_UNKNOWN", "@except names no operator the entry selects from its table.");
            }

            foreach (var (_, map) in replaced.Where(pair => !pair.Value.Used))
            {
                diags.Error(map.Arg.Span, "OP_SUFFIX_UNKNOWN", "@suffix names a token that is no token suffix the entry selects from its table.");
            }

            if (prefixOps.Count + infixOps.Count + postfixOps.Count + suffixOps.Count == 0)
            {
                diags.Error(entry.Name.Span, "OP_EMPTY_SELECTION", "The entry selects no operator from its table.");
            }

            grammarModel.PrattPlans.Add(new(
                specId,
                targetRule,
                [.. prefixOps],
                [.. infixOps],
                [.. postfixOps],
                [.. suffixOps],
                atomRule));
        }
    }

    // The entry's right-hand side is one rule: the operand its table reads.
    private RuleId ResolveAtom(AstRuleDecl entry)
    {
        if (entry.RhsExpr is { Alts: [{ Items: [AstRefPrimary { Ref: AstRuleRef atomRef }] }] })
        {
            // An unknown operand is reported by the resolver; the entry is then not planned.
            var known = sym.GlobalRuleByName.ContainsKey(StripHash(atomRef.Identifier.TextId));
            var atom = resolver.ResolveRuleGlobal(atomRef.Identifier.TextId, atomRef.Span);
            return known ? atom : new(-1);
        }

        diags.Error(entry.Span, "OP_ENTRY_ATOM", $"The entry '{interner.Get(entry.Name.TextId)}' names one rule as its operand: Entry @op(Table) = Operand ;");
        return new(-1);
    }

    private int StripHash(int textId)
    {
        var text = interner.Get(textId);
        return text.StartsWith('#') ? interner.Intern(text[1..]) : textId;
    }

    // `@attach(level)` begins the selection at that level and `@below(level)` ends
    // it before that level; otherwise the entry has the whole table.
    private bool TrySelectLevels(AstRuleDecl entry, AstOperatorsBlock table, out int low, out int high)
    {
        low = 0;
        high = table.Levels.Count - 1;
        if (LevelArg(entry, AstAttrName.Attach, table) is { } attach)
        {
            low = attach;
        }

        if (LevelArg(entry, AstAttrName.Below, table) is { } below)
        {
            high = below - 1;
        }

        if (low > high)
        {
            diags.Error(entry.Name.Span, "BELOW_NOT_TIGHTER", "@below names a level no tighter than the first level the entry selects (its @attach level, or the table's loosest), so the entry selects no level.");
            return false;
        }

        return true;
    }

    private int? LevelArg(AstRuleDecl entry, AstAttrName name, AstOperatorsBlock table)
    {
        var attrs = entry.Attrs.Where(attr => attr.Name == name).ToList();
        if (attrs.Count == 0)
        {
            return null;
        }

        if (name == AstAttrName.Below && attrs.Count > 1)
        {
            diags.Error(attrs[1].Span, "BELOW_DUPLICATE", "An entry takes at most one @below.");
        }

        if (attrs[0].Args is not [AstRefAttrArg { Ref: AstRuleRef { Identifier: var level } }])
        {
            if (name == AstAttrName.Below)
            {
                diags.Error(attrs[0].Span, "BELOW_ARG", "@below takes one argument: the name of a level of the entry's table.");
            }

            return null;
        }

        if (!sym.LevelByName.TryGetValue(level.TextId, out var found))
        {
            if (name == AstAttrName.Below)
            {
                diags.Error(level.Span, "LEVEL_UNKNOWN", $"No @operators table declares the level '{interner.Get(level.TextId)}'.");
            }

            return null;
        }

        if (!ReferenceEquals(found.Table, table))
        {
            diags.Error(level.Span, "LEVEL_NOT_IN_TABLE", $"The level '{interner.Get(level.TextId)}' is not a level of the entry's table '{interner.Get(table.Name.TextId)}'.");
            return null;
        }

        return found.Index;
    }

    private int ResolveOver(AstOPPrecDecl pd, AstOperatorsBlock table)
    {
        if (pd.Over is not { } over)
        {
            return 0;
        }

        if (sym.LevelByName.TryGetValue(over.TextId, out var found) && ReferenceEquals(found.Table, table))
        {
            return OperatorTablesCollector.BindingPower(found.Index);
        }

        diags.Error(over.Span, "LEVEL_NOT_IN_TABLE", $"@over names '{interner.Get(over.TextId)}', which is not a level of this table.");
        return 0;
    }

    private sealed class Use(AstSuffixMapAttrArg? arg = null)
    {
        public bool Used { get; set; }
        public AstSuffixMapAttrArg Arg { get; } = arg!;
    }

    // `@except(...)`: tokens and suffix rule names, each of which must name an
    // operator the entry selects.
    private Dictionary<AstAttrArg, Use> ReadExcepted(AstRuleDecl entry)
    {
        var excepted = new Dictionary<AstAttrArg, Use>();
        foreach (var attr in entry.Attrs.Where(attr => attr.Name == AstAttrName.Except))
        {
            if (attr.Args.Count == 0)
            {
                diags.Error(attr.Span, "EXCEPT_ARG", "@except names at least one operator token or suffix rule.");
            }

            foreach (var arg in attr.Args)
            {
                if (arg is AstRefAttrArg { Ref: AstTokenRef or AstStringRef or AstRuleRef } or AstStringAttrArg)
                {
                    excepted[arg] = new Use();
                }
                else
                {
                    diags.Error(arg.Span, "EXCEPT_ARG", "@except names an operator token ($name or \"literal\") or a suffix rule.");
                }
            }
        }

        return excepted;
    }

    private bool IsExcepted(AstOPOperator op, AstOPFixity fixity, Dictionary<AstAttrArg, Use> excepted)
    {
        var hit = false;
        foreach (var (arg, use) in excepted)
        {
            var matches = arg switch
            {
                AstRefAttrArg { Ref: AstRuleRef rule } => fixity == AstOPFixity.Suffix && SameName(rule.Identifier.TextId, op.IsVirtual ? op.Ref : op.SuffixRuleRef),
                AstRefAttrArg { Ref: var reference } => !(fixity == AstOPFixity.Suffix && op.IsVirtual) && SameToken(reference, op.Ref),
                AstStringAttrArg literal => !(fixity == AstOPFixity.Suffix && op.IsVirtual) && op.Ref is AstStringRef opLiteral && opLiteral.Literal.TextId == literal.Value.TextId,
                _ => false,
            };
            if (matches)
            {
                use.Used = true;
                hit = true;
            }
        }

        return hit;
    }

    // `@suffix("tok" -> Rule, ...)`: the entry's own production for a token suffix.
    private Dictionary<TokenId, Use> ReadSuffixProductions(AstRuleDecl entry)
    {
        var replaced = new Dictionary<TokenId, Use>();
        foreach (var attr in entry.Attrs.Where(attr => attr.Name == AstAttrName.Suffix))
        {
            if (attr.Args.Count == 0)
            {
                diags.Error(attr.Span, "SUFFIX_ARG", "@suffix maps at least one token suffix to a rule: @suffix(\"?\" -> Rule).");
            }

            foreach (var arg in attr.Args)
            {
                if (arg is not AstSuffixMapAttrArg { Rule: AstRuleRef } map)
                {
                    diags.Error(arg.Span, "SUFFIX_ARG", "@suffix maps a token to a rule: @suffix(\"?\" -> Rule).");
                    continue;
                }

                var token = ResolveToken(map.Token);
                if (token.Value < 0)
                {
                    continue;
                }

                if (!replaced.TryAdd(token, new Use(map)))
                {
                    diags.Error(map.Span, "SUFFIX_DUPLICATE", "@suffix gives one production for each token suffix.");
                }
            }
        }

        return replaced;
    }

    private TokenId ResolveToken(AstRef reference) => reference switch
    {
        AstTokenRef tokenRef => resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span),
        AstStringRef stringRef => resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span),
        _ => ReportBadToken(reference),
    };

    private TokenId ReportBadToken(AstRef reference)
    {
        diags.Error(reference.Span, "SUFFIX_ARG", "A token suffix is named by its token ($name or \"literal\").");
        return new(-1);
    }

    private bool SameName(int textId, AstRef? reference) => reference switch
    {
        AstRuleRef rule => Stripped(rule.Identifier.TextId) == Stripped(textId),
        AstPatternRef pattern => Stripped(pattern.Identifier.TextId) == Stripped(textId),
        _ => false,
    };

    private string Stripped(int textId)
    {
        var text = interner.Get(textId);
        return text.Length > 0 && text[0] is '$' or '#' or '%' ? text[1..] : text;
    }

    private bool SameToken(AstRef a, AstRef b) => (a, b) switch
    {
        (AstTokenRef x, AstTokenRef y) => x.Identifier.TextId == y.Identifier.TextId,
        (AstStringRef x, AstStringRef y) => x.Literal.TextId == y.Literal.TextId,
        _ => false,
    };

    // RDPG-GRAMMAR-007(1): every operator of every table is checked once, whether
    // or not an entry selects it.
    private void ResolveTable(AstOperatorsBlock table)
    {
        foreach (var level in table.Levels)
        {
            foreach (var pd in level.Decls)
            {
                resolvedOvers[pd] = ResolveOver(pd, table);
                foreach (var op in pd.Operators)
                {
                    resolvedOperators[op] = ResolveOperator(op, pd.Fixity);
                }
            }
        }
    }

    private ResolvedOperator ResolveOperator(AstOPOperator op, AstOPFixity fixity)
    {
        var rf = op.Ref;
        var invalid = new ResolvedOperator(false, default, new(-1), -1);

        if (fixity == AstOPFixity.Suffix && op.IsVirtual)
        {
            if (op.SuffixRuleRef is not null)
            {
                diags.Error(op.Span, "OP_SUFFIX_RULE", "Virtual suffixes do not use token->rule mappings.");
                return invalid;
            }

            int nameTextId;
            switch (rf)
            {
                case AstPatternRef patternRef:
                    nameTextId = patternRef.Identifier.TextId;
                    break;
                case AstRuleRef ruleRef:
                    nameTextId = ruleRef.Identifier.TextId;
                    break;
                default:
                    diags.Error(rf.Span, "OP_BAD_VIRTUAL", "Virtual suffix operator name must be an identifier or %pattern.");
                    return invalid;
            }

            var text = interner.Get(nameTextId);
            if (text.StartsWith('%'))
            {
                text = text[1..];
            }

            return new(true, default, new(-1), interner.Intern(text));
        }

        // Only a virtual suffix consults its guard; any other operator is
        // decided by its token alone.
        if (op.Guard is not null)
        {
            diags.Error(op.Guard.Span, "OP_GUARD_NOT_VIRTUAL", "Only an @virtual suffix takes a @guard; other operators are chosen by their token.");
        }

        if (fixity == AstOPFixity.Suffix && op.SuffixRuleRef is null)
        {
            diags.Error(op.Span, "OP_SUFFIX_RULE", "A token suffix maps its token to a rule: 'tok -> Rule'.");
            return invalid;
        }

        TokenId token;
        switch (rf)
        {
            case AstTokenRef tokenRef:
                token = resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span);
                break;
            case AstStringRef stringRef:
                token = resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span);
                break;
            default:
                diags.Error(rf.Span, "OP_BAD_REF", fixity == AstOPFixity.Suffix
                    ? "Token suffix entries must start with token refs ($name or \"literal\")."
                    : "Operator entries must be token refs ($name or \"literal\"), except virtual suffixes which are %patterns.");
                return invalid;
        }

        if (fixity != AstOPFixity.Suffix)
        {
            return new(true, token, new(-1), -1);
        }

        var suffixRule = new RuleId(-1);
        if (op.SuffixRuleRef is AstRuleRef suffixRuleRef)
        {
            suffixRule = resolver.ResolveRuleGlobal(suffixRuleRef.Identifier.TextId, suffixRuleRef.Span);
            if (!sym.GlobalRuleByName.ContainsKey(StripHash(suffixRuleRef.Identifier.TextId)))
            {
                suffixRule = new(-1);
            }
        }
        else
        {
            diags.Error(op.SuffixRuleRef!.Span, "OP_SUFFIX_RULE", "Suffix rule references must be identifiers (rule names).");
        }

        return new(true, token, suffixRule, -1);
    }

    private void LowerOneOperator(
        AstOPOperator op,
        AstOPFixity fixity,
        int prec,
        OPSpecId specId,
        Dictionary<TokenId, Use> replaced,
        List<PrattOp> prefixOps,
        List<PrattOp> infixOps,
        List<PrattOp> postfixOps,
        List<PrattSuffix> suffixOps)
    {
        var resolved = resolvedOperators[op];
        if (!resolved.Valid)
        {
            return;
        }

        if (fixity == AstOPFixity.Suffix && op.IsVirtual)
        {
            var patNameTextId = resolved.PatternNameTextId;
            if (!sym.PatternByName.TryGetValue((specId, patNameTextId), out var pid))
            {
                pid = new(grammarModel.Patterns.Count);
                var backingRule = TryResolvePatternRule(patNameTextId);
                grammarModel.Patterns.Add(new(pid, patNameTextId, specId, backingRule, op.Ref.Span));
                sym.PatternByName[(specId, patNameTextId)] = pid;
            }
            else if (pid.Value >= 0 && pid.Value < grammarModel.Patterns.Count)
            {
                var existing = grammarModel.Patterns[pid.Value];
                if (existing.BackingRule.Value < 0)
                {
                    var backingRule = TryResolvePatternRule(patNameTextId);
                    if (backingRule.Value >= 0)
                    {
                        grammarModel.Patterns.Set(pid.Value, existing with { BackingRule = backingRule });
                    }
                }
            }

            var guardPlanIndex = -1;
            if (op.Guard is not null)
            {
                guardPlanIndex = guardCompiler.RequestGuardPlan(op.Guard, specId);
            }

            // A guard's @split governs only the lookahead it reads. The backing
            // rule parses under its own split policy, so a generic call's
            // arguments are not split just because its type arguments were.
            suffixOps.Add(new(SuffixKind.Virtual, prec, pid.Value, guardPlanIndex, new RuleId(-1), op.Span));
            return;
        }

        var tok = resolved.Token;
        switch (fixity)
        {
            case AstOPFixity.Suffix:
            {
                // The entry may give the suffix its own production (`@suffix(tok -> Rule)`).
                var suffixRule = resolved.SuffixRule;
                if (tok.Value >= 0 && replaced.TryGetValue(tok, out var replacement))
                {
                    replacement.Used = true;
                    var replacementRef = (AstRuleRef)replacement.Arg.Rule;
                    suffixRule = resolver.ResolveRuleGlobal(replacementRef.Identifier.TextId, replacementRef.Span);
                    if (!sym.GlobalRuleByName.ContainsKey(StripHash(replacementRef.Identifier.TextId)))
                    {
                        return;
                    }
                }

                if (suffixRule.Value < 0)
                {
                    return;
                }

                suffixOps.Add(new(SuffixKind.Token, prec, tok.Value, -1, suffixRule, op.Span));
                break;
            }
            case AstOPFixity.Prefix:
                prefixOps.Add(new(PrattFixity.Prefix, prec, tok, op.Span));
                break;
            case AstOPFixity.Left:
                infixOps.Add(new(PrattFixity.InfixL, prec, tok, op.Span));
                break;
            case AstOPFixity.Right:
                infixOps.Add(new(PrattFixity.InfixR, prec, tok, op.Span));
                break;
            case AstOPFixity.Postfix:
                postfixOps.Add(new(PrattFixity.Postfix, prec, tok, op.Span));
                break;
        }
    }

    private RuleId TryResolvePatternRule(int nameTextId)
    {
        // A virtual suffix is parsed by the rule of its name.
        return sym.GlobalRuleByName.TryGetValue(nameTextId, out var rule) ? rule : new(-1);
    }
}


