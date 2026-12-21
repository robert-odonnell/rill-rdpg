using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Validation;

// RDPG-GRAMMAR-015(4): an `@attach` rule restricts where it stands as an operand,
// so it must be able to begin the operand of a leveled table: be that table's
// atom, or lead one of its productions, or a rule that does, and so on. A rule
// nothing reads there would carry a level that never applies. Its level, and an
// entry's, is compared with the binding powers of the table whose entry reads it,
// so it must be a level of that table.
public sealed class LevelRuleValidator : IGrammarValidator
{
    public void Validate(SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner)
    {
        if (grammarModel.RuleLevels.Count == 0 && grammarModel.LeveledEntries.Count == 0)
        {
            return;
        }

        var productions = grammarModel.BnfRules.ToDictionary(rule => rule.Rule.Value);
        // A table entered where an operand begins reads its own atom there.
        var atomOf = grammarModel.PrattPlans.ToDictionary(plan => plan.TargetRule.Value, plan => plan.AtomRule.Value);
        CheckLevelsBelongToTheReadingTable(sym, diags, grammarModel, interner, productions, atomOf);
        if (grammarModel.RuleLevels.Count == 0)
        {
            return;
        }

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

    // RDPG-GRAMMAR-015(4): the entries that read a rule as an operand are those of
    // @leveled tables whose operand it can begin. A @leveled entry reached on the
    // way records its own operand, so the walk reads no further through it; an
    // entry of a table that is not @leveled records none, so the walk goes on.
    private static void CheckLevelsBelongToTheReadingTable(
        SymbolContext sym, DiagSink diags, GrammarModel grammarModel, IInterner interner,
        Dictionary<int, BnfRule> productions, Dictionary<int, int> atomOf)
    {
        var reported = new HashSet<(int Rule, AstOperatorsBlock Table)>();
        foreach (var plan in grammarModel.PrattPlans)
        {
            if (!grammarModel.LeveledRules.Contains(plan.TargetRule.Value)
                || !sym.EntryBySpec.TryGetValue(plan.Spec, out var reader)
                || reader.Table is not { } table)
            {
                continue;
            }

            var seen = new HashSet<int> { plan.AtomRule.Value };
            var work = new Stack<int>();
            work.Push(plan.AtomRule.Value);
            while (work.Count > 0)
            {
                var rule = work.Pop();
                if (Attached(sym, grammarModel, rule) is { } attach
                    && !ReferenceEquals(attach.Table, table)
                    && reported.Add((rule, table)))
                {
                    diags.Error(attach.Span, "LEVEL_NOT_IN_TABLE",
                        $"'{interner.Get(grammarModel.Rules[rule].NameTextId)}' attaches to the level '{interner.Get(attach.LevelTextId)}', " +
                        $"which is not a level of the table '{interner.Get(table.Name.TextId)}' whose entry '{interner.Get(reader.Entry.Name.TextId)}' reads it as an operand.");
                }

                if (grammarModel.LeveledRules.Contains(rule))
                {
                    continue;
                }

                if (atomOf.TryGetValue(rule, out var atom) && seen.Add(atom))
                {
                    work.Push(atom);
                }

                if (!productions.TryGetValue(rule, out var bnf))
                {
                    continue;
                }

                foreach (var production in bnf.Productions)
                {
                    if (production.Symbols is [{ Kind: SymbolKind.NonTerminal } first, ..] && seen.Add(first.Id))
                    {
                        work.Push(first.Id);
                    }
                }
            }
        }
    }

    private static (AstOperatorsBlock Table, int LevelTextId, SourceSpan Span)? Attached(SymbolContext sym, GrammarModel grammarModel, int rule)
    {
        if (!grammarModel.RuleLevels.ContainsKey(rule) && !grammarModel.LeveledEntries.ContainsKey(rule))
        {
            return null;
        }

        if (!sym.RuleDeclByName.TryGetValue(grammarModel.Rules[rule].NameTextId, out var decl)
            || decl.Attrs.FirstOrDefault(attr => attr.Name == AstAttrName.Attach) is not { Args: [AstRefAttrArg { Ref: AstRuleRef { Identifier: var level } }] } attr
            || !sym.LevelByName.TryGetValue(level.TextId, out var found))
        {
            return null;
        }

        return (found.Table, level.TextId, attr.Span);
    }
}
