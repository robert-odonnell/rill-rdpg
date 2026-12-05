using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

public sealed class StartRuleValidator : IGrammarValidator
{
    public void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        var startRules = grammarModel.RulePolicies.Where(p => p.IsStart).ToList();
        if (startRules.Count > 1)
        {
            foreach (var policy in startRules)
            {
                diags.Error(policy.Span, "DUPLICATE_START", "Multiple @start rules defined. Only one @start rule is allowed.");
            }
        }
        else if (startRules.Count == 0)
        {
            diags.Warn(new(0, 0), "NO_START", "No @start rule defined in grammar.");
        }
    }
}

