using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

public sealed class OPBlockValidator : IGrammarValidator
{
    public void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        foreach (var spec in grammarModel.OPSpecs)
        {
            if (!sym.AtomRuleByOPSpec.ContainsKey(spec.Id))
            {
                diags.Warn(spec.Span, "NO_ATOM", "@op block has no @atom rule. At least one rule should be marked with @atom.");
            }
        }
    }
}

