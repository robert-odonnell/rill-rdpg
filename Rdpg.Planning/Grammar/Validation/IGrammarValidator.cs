using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

public interface IGrammarValidator
{
    void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner);
}

