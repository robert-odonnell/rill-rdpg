using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

public class RepeatBodyValidator : IGrammarValidator
{
    public void Validate(SymbolContext context, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        if (grammarModel.RepeatRules.Count == 0)
        {
            return;
        }

        foreach (var repRuleId in grammarModel.RepeatRules)
        {
            var bnfRule = grammarModel.BnfRules.FirstOrDefault(r => r.Rule.Value == repRuleId);
            if (bnfRule is null || bnfRule.Productions.Count == 0)
            {
                continue;
            }

            BnfProduction? bodyProd = null;
            var selfIndex = -1;
            for (var pi = 0; pi < bnfRule.Productions.Count; pi++)
            {
                var prod = bnfRule.Productions[pi];
                for (var si = 0; si < prod.Symbols.Count; si++)
                {
                    var sym = prod.Symbols[si];
                    if (sym.Kind == SymbolKind.NonTerminal && sym.Id == repRuleId)
                    {
                        bodyProd = prod;
                        selfIndex = si;
                        break;
                    }
                }
                if (bodyProd is not null)
                {
                    break;
                }
            }

            if (bodyProd is null || selfIndex <= 0)
            {
                continue;
            }

            var prodValue = bodyProd;
            var bodyNullable = true;
            for (var si = 0; si < selfIndex && bodyNullable; si++)
            {
                var sym = prodValue.Symbols[si];
                switch (sym.Kind)
                {
                    case SymbolKind.Epsilon:
                        break;
                    case SymbolKind.Terminal:
                        bodyNullable = false;
                        break;
                    case SymbolKind.NonTerminal:
                        if (!grammarModel.Nullable.Contains(sym.Id))
                        {
                            bodyNullable = false;
                        }
                        break;
                }
            }
            if (bodyNullable)
            {
                var rule = grammarModel.Rules[repRuleId];
                var name = interner.Get(rule.NameTextId);
                diags.Error(prodValue.Span, "REPEAT_NULLABLE", $"Repeat body for '{name}' is nullable; this can cause infinite loops.");
            }
        }
    }
}


