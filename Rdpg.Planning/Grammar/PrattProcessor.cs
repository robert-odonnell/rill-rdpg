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

    public void LowerOPBlocks()
    {
        foreach (var block in ast.Blocks)
        {
            if (block is not AstOPBlock ob)
            {
                continue;
            }

            var specId = sym.OPSpecForBlock[ob.NodeId];
            var targetNameTextId = ob.TargetRuleName.TextId;

            if (!sym.GlobalRuleByName.TryGetValue(targetNameTextId, out var targetRule))
            {
                diags.Error(ob.Span, "OP_NO_TARGET", $"@op target rule '{interner.Get(targetNameTextId)}' is not declared in @ll.");
                continue;
            }

            var prefixOps = new List<PrattOp>();
            var infixOps = new List<PrattOp>();
            var postfixOps = new List<PrattOp>();
            var suffixOps = new List<PrattSuffix>();

            RuleId atomRule = default;
            var hasAtom = false;

            DiscoverPatternsAndAtomRule(ob, specId);

            if (sym.AtomRuleByOPSpec.TryGetValue(specId, out var ar))
            {
                atomRule = ar;
                hasAtom = true;
            }

            foreach (var item in ob.Items)
            {
                if (item is not AstOPPrecDeclItem precItem)
                {
                    continue;
                }

                var pd = precItem.PrecDecl;
                var prec = (int)pd.Precedence.Value;

                foreach (var op in pd.Operators)
                {
                    var infixBefore = infixOps.Count;
                    LowerOneOperator(op, pd.Fixity, prec, specId, prefixOps, infixOps, postfixOps, suffixOps);
                    if (pd.Over > 0)
                    {
                        for (var added = infixBefore; added < infixOps.Count; added++)
                        {
                            infixOps[added] = infixOps[added] with { Over = pd.Over };
                        }
                    }
                }
            }

            if (!hasAtom)
            {
                diags.Error(ob.Span, "OP_NO_ATOM", $"@op '{interner.Get(targetNameTextId)}' is missing an Atom @atom rule.");
            }

            grammarModel.PrattPlans.Add(new(
                specId,
                targetRule,
                [.. prefixOps],
                [.. infixOps],
                [.. postfixOps],
                [.. suffixOps],
                atomRule,
                []));
        }
    }

    private void DiscoverPatternsAndAtomRule(AstOPBlock ob, OPSpecId specId)
    {
        foreach (var item in ob.Items)
        {
            if (item is not AstOPRuleDeclItem ruleItem)
            {
                continue;
            }

            var rd = ruleItem.RuleDecl;
            var isPattern = HasAttr(rd, AstAttrName.Pattern);
            var isAtom = HasAttr(rd, AstAttrName.Atom);

            var nameTextId = rd.Name.TextId;

            if (!sym.OPLocalRuleByName.TryGetValue((specId, nameTextId), out var ruleId))
            {
                continue;
            }

            if (isPattern)
            {
                if (!sym.PatternByName.TryGetValue((specId, nameTextId), out var pid))
                {
                    pid = new(grammarModel.Patterns.Count);
                    grammarModel.Patterns.Add(new(pid, nameTextId, specId, ruleId, rd.Span));
                    sym.PatternByName[(specId, nameTextId)] = pid;
                }
                else if (pid.Value >= 0 && pid.Value < grammarModel.Patterns.Count)
                {
                    var existing = grammarModel.Patterns[pid.Value];
                    if (existing.BackingRule.Value < 0)
                    {
                        grammarModel.Patterns.Set(pid.Value, existing with { BackingRule = ruleId });
                    }
                }
            }

            if (isAtom)
            {
                if (!sym.AtomRuleByOPSpec.TryAdd(specId, ruleId))
                {
                    diags.Error(rd.Span, "OP_MULTI_ATOM", "Multiple rules tagged @atom in the same @op block.");
                }
            }
        }
    }

    private void LowerOneOperator(
        AstOPOperator op,
        AstOPFixity fixity,
        int prec,
        OPSpecId specId,
        List<PrattOp> prefixOps,
        List<PrattOp> infixOps,
        List<PrattOp> postfixOps,
        List<PrattSuffix> suffixOps)
    {
        var rf = op.Ref;

        if (fixity == AstOPFixity.Suffix && op.IsVirtual)
        {
            if (op.SuffixRuleRef is not null)
            {
                diags.Error(op.Span, "OP_SUFFIX_RULE", "Virtual suffixes do not use token->rule mappings.");
                return;
            }

            int patNameTextId;
            switch (rf)
            {
                case AstPatternRef patternRef:
                {
                    var text = interner.Get(patternRef.Identifier.TextId);
                    if (text.StartsWith('%'))
                    {
                        text = text[1..];
                    }

                    patNameTextId = interner.Intern(text);
                    break;
                }
                case AstRuleRef ruleRef:
                {
                    var text = interner.Get(ruleRef.Identifier.TextId);
                    if (text.StartsWith('%'))
                    {
                        text = text[1..];
                    }

                    patNameTextId = interner.Intern(text);
                    break;
                }
                default:
                    diags.Error(rf.Span, "OP_BAD_VIRTUAL", "Virtual suffix operator name must be an identifier or %pattern.");
                    return;
            }

            if (!sym.PatternByName.TryGetValue((specId, patNameTextId), out var pid))
            {
                pid = new(grammarModel.Patterns.Count);
                var backingRule = TryResolvePatternRule(specId, patNameTextId);
                grammarModel.Patterns.Add(new(pid, patNameTextId, specId, backingRule, rf.Span));
                sym.PatternByName[(specId, patNameTextId)] = pid;
            }
            else if (pid.Value >= 0 && pid.Value < grammarModel.Patterns.Count)
            {
                var existing = grammarModel.Patterns[pid.Value];
                if (existing.BackingRule.Value < 0)
                {
                    var backingRule = TryResolvePatternRule(specId, patNameTextId);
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

        // Only a virtual suffix consults its guard; any other operator is
        // decided by its token alone.
        if (op.Guard is not null)
        {
            diags.Error(op.Guard.Span, "OP_GUARD_NOT_VIRTUAL", "Only an @virtual suffix takes a @guard; other operators are chosen by their token.");
        }

        if (fixity == AstOPFixity.Suffix)
        {
            if (op.SuffixRuleRef is null)
            {
                diags.Error(op.Span, "OP_SUFFIX_RULE", "Token suffixes must map to an OP-local rule via 'tok -> Rule'.");
                return;
            }

            TokenId suffixTok;
            switch (rf)
            {
                case AstTokenRef tokenRef:
                    suffixTok = resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span);
                    break;
                case AstStringRef stringRef:
                    suffixTok = resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span);
                    break;
                default:
                    diags.Error(rf.Span, "OP_BAD_REF", "Token suffix entries must start with token refs ($name or \"literal\").");
                    return;
            }

            if (op.SuffixRuleRef is not AstRuleRef suffixRuleRef)
            {
                diags.Error(op.SuffixRuleRef.Span, "OP_SUFFIX_RULE", "Suffix rule references must be identifiers (rule names).");
                return;
            }

            var suffixNameTextId = suffixRuleRef.Identifier.TextId;
            var suffixNameText = interner.Get(suffixNameTextId);
            var stripped = suffixNameText.Length > 0 && (suffixNameText[0] == '$' || suffixNameText[0] == '#' || suffixNameText[0] == '%')
                ? suffixNameText[1..]
                : suffixNameText;
            var strippedTextId = interner.Intern(stripped);

            if (!sym.OPLocalRuleByName.TryGetValue((specId, strippedTextId), out var suffixRule))
            {
                diags.Error(suffixRuleRef.Span, "OP_SUFFIX_RULE", $"Unknown OP-local suffix rule '{stripped}'.");
                return;
            }

            suffixOps.Add(new(SuffixKind.Token, prec, suffixTok.Value, -1, suffixRule, op.Span));
            return;
        }

        TokenId tok;
        switch (rf)
        {
            case AstTokenRef tokenRef:
                tok = resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span);
                break;
            case AstStringRef stringRef:
                tok = resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span);
                break;
            default:
                diags.Error(rf.Span, "OP_BAD_REF", "Operator entries must be token refs ($name or \"literal\"), except virtual suffixes which are %patterns.");
                return;
        }

        switch (fixity)
        {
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

    private RuleId TryResolvePatternRule(OPSpecId specId, int nameTextId)
    {
        if (sym.OPLocalRuleByName.TryGetValue((specId, nameTextId), out var local))
        {
            return local;
        }

        var name = interner.Get(nameTextId);
        if (name.EndsWith("Call", StringComparison.Ordinal))
        {
            var callSuffixId = interner.Intern("CallSuffix");
            if (sym.OPLocalRuleByName.TryGetValue((specId, callSuffixId), out var callSuffix))
            {
                return callSuffix;
            }
        }

        return new(-1);
    }

    private static bool HasAttr(in AstRuleDecl rd, AstAttrName name)
    {
        foreach (var a in rd.Attrs)
        {
            if (a.Name == name)
            {
                return true;
            }
        }

        return false;
    }
}


