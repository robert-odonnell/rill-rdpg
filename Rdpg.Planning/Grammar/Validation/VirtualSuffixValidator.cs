using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

public sealed class VirtualSuffixValidator : IGrammarValidator
{
    public void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        foreach (var plan in grammarModel.PrattPlans)
        {
            foreach (var suffix in plan.SuffixOps)
            {
                if (suffix.Kind == SuffixKind.Token)
                {
                    if (suffix.SuffixRule.Value < 0 || suffix.SuffixRule.Value >= grammarModel.Rules.Count)
                    {
                        diags.Error(suffix.Span, "OP_SUFFIX_RULE", "Token suffix is missing a valid suffix rule.");
                    }
                    else if (grammarModel.Rules[suffix.SuffixRule.Value].Scope != RuleScope.OPLocal)
                    {
                        diags.Error(suffix.Span, "OP_SUFFIX_RULE", "Token suffix rule must be OP-local.");
                    }
                }
                else if (suffix.Kind == SuffixKind.Virtual)
                {
                    if (suffix.TokenOrPatternId < 0 || suffix.TokenOrPatternId >= grammarModel.Patterns.Count)
                    {
                        diags.Error(suffix.Span, "UNKNOWN_PATTERN", $"Virtual suffix references unknown pattern (id={suffix.TokenOrPatternId}).");
                    }

                    if (suffix.GuardPlanIndex >= 0 && suffix.GuardPlanIndex >= grammarModel.GuardPlans.Count)
                    {
                        diags.Error(suffix.Span, "INVALID_GUARD", "Virtual suffix has invalid guard plan reference.");
                    }
                }
            }
        }
    }
}


