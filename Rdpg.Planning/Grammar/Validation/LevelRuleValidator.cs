using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

// RDPG-GRAMMAR-015(4): an `@attach` rule restricts where it stands as an operand,
// so it must be able to begin the operand of a leveled table: be that table's
// atom, or lead one of its productions, or a rule that does, and so on. A rule
// nothing reads there would carry a level that never applies.
public sealed class LevelRuleValidator : IGrammarValidator
{
    public void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        if (grammarModel.RuleLevels.Count == 0)
        {
            return;
        }

        var productions = grammarModel.BnfRules.ToDictionary(rule => rule.Rule.Value);
        // A table entered where an operand begins reads its own atom there.
        var atomOf = grammarModel.PrattPlans.ToDictionary(plan => plan.TargetRule.Value, plan => plan.AtomRule.Value);
        var leading = new HashSet<int>();
        var work = new Stack<int>();
        foreach (var plan in grammarModel.PrattPlans)
        {
            if (grammarModel.LeveledRules.Contains(plan.TargetRule.Value) && leading.Add(plan.AtomRule.Value))
            {
                work.Push(plan.AtomRule.Value);
            }
        }

        while (work.Count > 0)
        {
            var rule = work.Pop();
            if (atomOf.TryGetValue(rule, out var atom) && leading.Add(atom))
            {
                work.Push(atom);
            }

            if (!productions.TryGetValue(rule, out var bnf))
            {
                continue;
            }

            foreach (var production in bnf.Productions)
            {
                if (production.Symbols is [{ Kind: SymbolKind.NonTerminal } first, ..] && leading.Add(first.Id))
                {
                    work.Push(first.Id);
                }
            }
        }

        foreach (var (rule, _) in grammarModel.RuleLevels)
        {
            if (leading.Contains(rule))
            {
                continue;
            }

            var span = grammarModel.RulePolicies.FirstOrDefault(policy => policy.Rule.Value == rule)?.Span ?? SourceSpan.Empty;
            diags.Error(span, "LEVEL_NOT_OPERAND",
                $"'{interner.Get(grammarModel.Rules[rule].NameTextId)}' declares @attach but cannot begin the operand of a @leveled table.");
        }
    }
}
