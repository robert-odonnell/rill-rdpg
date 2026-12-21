using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

public class GrammarValidator
{
    private readonly IGrammarValidator[] validators =
    [
        new RepeatBodyValidator(),
        new StartRuleValidator(),
        new OPBlockValidator(),
        new VirtualSuffixValidator(),
        new LevelRuleValidator()
    ];

    public void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        foreach (var validator in validators)
        {
            validator.Validate(sym, diags, grammarModel, interner);
        }
    }
}


