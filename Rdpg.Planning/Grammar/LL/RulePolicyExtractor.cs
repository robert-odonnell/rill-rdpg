using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.LL;

public sealed class RulePolicyExtractor(
    GrammarModel grammarModel,
    DiagSink diags,
    AttributeTokenResolver tokenResolver)
{
    public void Extract(in AstRuleDecl ruleDecl, RuleId ruleId)
    {
        var isStart = false;
        var llk = 0;
        var splitModeId = -1;
        var firstTokens = new List<FirstToken>();
        var recoverTokens = new List<RecoverToken>();
        (int Power, SourceSpan Span)? attached = null;

        foreach (var attr in ruleDecl.Attrs)
        {
            switch (attr.Name)
            {
                case AstAttrName.Expected:
                case AstAttrName.Reject:
#pragma implements RDPG-RECOVERY-023(2)
                    if (attr.Args is not [AstIntAttrArg { Value: > 0 } code, AstStringAttrArg message])
                    {
                        diags.Error(attr.Span, "RULE_DIAGNOSTIC_ARG", "@expected and @reject take a positive integer code and a message string.");
                        break;
                    }

#pragma implements RDPG-RECOVERY-023(2)
                    if (grammarModel.RuleDiagnostics.ContainsKey(ruleId.Value))
                    {
                        diags.Error(attr.Span, "RULE_DIAGNOSTIC_DUPLICATE", "A rule takes at most one of @expected and @reject.");
                        break;
                    }

                    grammarModel.RuleDiagnostics.Set(ruleId.Value, new(code.Value, message.Value.TextId, attr.Name == AstAttrName.Reject));
                    break;

                case AstAttrName.Start:
                    isStart = true;
                    break;

                case AstAttrName.LL:
                    llk = TryReadSingleIntArg(attr, "@ll");
                    break;

                case AstAttrName.Recover:
                    foreach (var arg in attr.Args)
                    {
                        if (!tokenResolver.TryResolveAttrToken(arg, "@recover", "RECOVER_BAD_ARG", out var tok))
                        {
                            continue;
                        }

                        recoverTokens.Add(new(tok, arg.Span));
                    }

                    break;

                case AstAttrName.First:
                    foreach (var arg in attr.Args)
                    {
                        if (!tokenResolver.TryResolveAttrToken(arg, "@first", "FIRST_BAD_ARG", out var tok))
                        {
                            continue;
                        }

                        firstTokens.Add(new(tok, arg.Span));
                    }

                    break;

                // RDPG-GRAMMAR-016: what an entry selects from its table.
                case AstAttrName.Below:
                case AstAttrName.Except:
                case AstAttrName.Suffix:
                    if (!ruleDecl.Attrs.Any(other => other.Name == AstAttrName.OP))
                    {
                        diags.Error(attr.Span, "OP_ENTRY_ATTR", "@below, @except and @suffix select from an operator table, so only an @op(Table) entry takes them.");
                    }

                    break;

                // RDPG-GRAMMAR-015(2), (3)
                case AstAttrName.Attach:
                    if (attr.Args is not [AstRefAttrArg { Ref: AstRuleRef { Identifier: var name } }])
                    {
                        diags.Error(attr.Span, "ATTACH_ARG", "@attach takes one argument: the name of a @level an @operators table declares.");
                        break;
                    }

                    if (attached is not null)
                    {
                        diags.Error(attr.Span, "ATTACH_DUPLICATE", "A rule takes at most one @attach.");
                        break;
                    }

                    if (!grammarModel.LevelNames.TryGetValue(name.TextId, out var power))
                    {
                        diags.Error(name.Span, "ATTACH_UNKNOWN_LEVEL", "@attach names a level no @operators table declares.");
                        break;
                    }

                    attached = (power, attr.Span);
                    break;

                // RDPG-GRAMMAR-012(1)
                case AstAttrName.Sealed:
                    if (attr.Args.Count != 0)
                    {
                        diags.Error(attr.Span, "SEALED_ARG_COUNT", "@sealed takes no argument.");
                        break;
                    }

                    grammarModel.SealedRules.Add(ruleId.Value);
                    break;

                case AstAttrName.Split:
                    if (attr.Args.Count != 1)
                    {
                        diags.Error(attr.Span, "SPLIT_ARG_COUNT", "@split expects exactly 1 mode name argument.");
                        break;
                    }

                    splitModeId = ResolveSplitMode(attr.Args[0], attr.Span);
                    break;
            }
        }

        // A table is entered at the level; any other rule stands at it as an operand.
        if (attached is { } attach)
        {
            if (ruleDecl.Attrs.Any(attr => attr.Name == AstAttrName.OP))
            {
                if (grammarModel.LeveledRules.Contains(ruleId.Value))
                    grammarModel.LeveledEntries.Set(ruleId.Value, attach.Power);
                else
                    diags.Error(attach.Span, "ATTACH_NOT_LEVELED", "An entry is entered at a level only when its @operators table is @leveled.");
            }
            else
            {
                grammarModel.RuleLevels.Set(ruleId.Value, attach.Power);
            }
        }

        grammarModel.RulePolicies.Add(new(ruleId, isStart, llk, [.. firstTokens], [.. recoverTokens], ruleDecl.Span, splitModeId));

        if (splitModeId >= 0)
        {
            grammarModel.RuleSplitScopes.Set(ruleId.Value, new SplitModeId(splitModeId));
        }
    }

    private int ResolveSplitMode(AstAttrArg arg, SourceSpan attrSpan)
    {
        int textId;
        if (arg is AstStringAttrArg stringArg)
            textId = stringArg.Value.TextId;
        else if (arg is AstRefAttrArg refArg)
        {
            textId = refArg.Ref switch
            {
                AstRuleRef ruleRef => ruleRef.Identifier.TextId,
                AstTokenRef tokenRef => tokenRef.Identifier.TextId,
                _ => -1
            };
            if (textId < 0)
            {
                diags.Error(arg.Span, "SPLIT_BAD_ARG", "@split argument must be a mode name (e.g., @split(angle)).");
                return -1;
            }
        }
        else
        {
            diags.Error(arg.Span, "SPLIT_BAD_ARG", "@split argument must be a mode name (e.g., @split(angle)).");
            return -1;
        }

        for (var i = 0; i < grammarModel.SplitModes.Count; i++)
        {
            if (grammarModel.SplitModes[i].NameTextId == textId)
                return i;
        }

        diags.Error(arg.Span, "SPLIT_UNKNOWN_MODE", "@split references an unknown split mode.");
        return -1;
    }

    private int TryReadSingleIntArg(AstAttr attr, string attrName)
    {
        if (attr.Args.Count != 1)
        {
            diags.Error(attr.Span, "ATTR_ARG_COUNT", $"{attrName} expects exactly 1 integer argument, got {attr.Args.Count}.");
            return 0;
        }

        if (attr.Args[0] is not AstIntAttrArg intArg)
        {
            diags.Error(attr.Args[0].Span, "ATTR_ARG_TYPE", $"{attrName} expects an integer argument.");
            return 0;
        }

        return intArg.Value;
    }
}


