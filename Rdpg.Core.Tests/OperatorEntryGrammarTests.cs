using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

// Entries to an operator table: `Rule @op(Table) [@attach] [@below] [@except] [@suffix] = Operand ;`.
// Each entry selects operators from the table and gets a Pratt loop of its own.
public sealed class OperatorEntryGrammarTests
{
    private const string Tokens = """
        @tokens { Main { EndOfInput: EndOfInput; A: A; "+": Plus; "-": Minus; "*": Star; "=": Assign; "?": Question; ":": Colon; "(": LeftParen; ")": RightParen; "!": Bang; "as": As; } }
        """;

    private const string Table = """
        @operators Expressions @leveled
        {
          @level assignment     { @right: "="; }
          @level conditional    { @suffix: "?" -> ConditionalSuffix; }
          @level additive       { @left: "+", "-"; }
          @level multiplicative { @left: "*"; }
          @level unary          { @prefix: "-", "!"; }
          @level postfix
          {
            @postfix: "!";
            @suffix: "(" -> CallSuffix;
            @suffix: CastSuffix @virtual @guard { @any("as") };
          }
        }
        Atom = $A | "(", Expr, ")" ;
        ConditionalSuffix = "?", Expr, ":", Expr ;
        CallSuffix = "(", ")" ;
        CastSuffix = "as", $A ;
        Other = "(", Expr, ")" ;
        """;

    private static string Grammar(string entry) =>
        Tokens + "Start @start = Expr, Probe, $EndOfInput ;\nExpr @op(Expressions) = Atom ;\n" + entry + "\n" + Table;

#pragma verifies RDPG-GRAMMAR-016(1), RDPG-GRAMMAR-016(2)
    [Fact]
    public void AnEntryWithoutSelectionTakesTheWholeTable()
    {
        var ops = Operators(Grammar("Probe @op(Expressions) = Atom ;"), "Probe");
        Assert.Equal(
            ["prefix 50 \"-\"", "prefix 50 \"!\"", "infix 10 \"=\"", "infix 30 \"+\"", "infix 30 \"-\"", "infix 40 \"*\"",
             "postfix 60 \"!\"", "suffix 20 \"?\" -> ConditionalSuffix", "suffix 60 \"(\" -> CallSuffix", "suffix 60 CastSuffix"],
            ops);
    }

#pragma verifies RDPG-GRAMMAR-016(2)
    [Theory]
    // Listed prefix, infix, postfix, then suffix operators.
    // `@below(x)`: only the levels looser than x.
    [InlineData("@below(unary)", "\"=\" \"+\" \"-\" \"*\" ConditionalSuffix")]
    // `@attach(x)`: from x on.
    [InlineData("@attach(unary)", "\"-\" \"!\" \"!\" CallSuffix CastSuffix")]
    // Both: the levels between.
    [InlineData("@attach(additive) @below(unary)", "\"+\" \"-\" \"*\"")]
    public void AttachAndBelowSelectARunOfLevels(string attributes, string selected)
    {
        var ops = Operators(Grammar("Probe @op(Expressions) " + attributes + " = Atom ;"), "Probe");
        Assert.Equal(selected, string.Join(" ", ops.Select(Name)));
    }

#pragma verifies RDPG-GRAMMAR-016(3)
    [Theory]
    // A token drops every operator that is not a virtual suffix with that token.
    [InlineData("@except(\"-\")", "\"!\" \"=\" \"+\" \"*\" \"!\" ConditionalSuffix CallSuffix CastSuffix")]
    [InlineData("@except(\"!\")", "\"-\" \"=\" \"+\" \"-\" \"*\" ConditionalSuffix CallSuffix CastSuffix")]
    // A token suffix is dropped by its token or its rule; a virtual suffix by its name.
    [InlineData("@except(\"(\")", "\"-\" \"!\" \"=\" \"+\" \"-\" \"*\" \"!\" ConditionalSuffix CastSuffix")]
    [InlineData("@except(CallSuffix, CastSuffix)", "\"-\" \"!\" \"=\" \"+\" \"-\" \"*\" \"!\" ConditionalSuffix")]
    public void ExceptDropsOperatorsFromTheSelection(string attribute, string selected)
    {
        var ops = Operators(Grammar("Probe @op(Expressions) " + attribute + " = Atom ;"), "Probe");
        Assert.Equal(selected, string.Join(" ", ops.Select(Name)));
    }

#pragma verifies RDPG-GRAMMAR-016(4), RDPG-GRAMMAR-016(5)
    [Fact]
    public void SuffixReplacesATokenSuffixRuleForOneEntry()
    {
        var source = Grammar("Probe @op(Expressions) @suffix(\"(\" -> Other) = Atom ;");
        Assert.Contains("suffix 60 \"(\" -> Other", Operators(source, "Probe"));
        // The rule the table names stays for every other entry.
        Assert.Contains("suffix 60 \"(\" -> CallSuffix", Operators(source, "Expr"));
    }

#pragma verifies RDPG-GRAMMAR-016(1)
    [Theory]
    [InlineData("Probe @op = Atom ;", "OP_ARG")]
    [InlineData("Probe @op(Expressions, Others) = Atom ;", "OP_ARG")]
    [InlineData("Probe @op(Missing) = Atom ;", "OP_UNKNOWN_TABLE")]
    [InlineData("Probe @op(Expressions) @op(Expressions) = Atom ;", "OP_DUPLICATE")]
    // The right side is one rule: the operand.
    [InlineData("Probe @op(Expressions) = $A ;", "OP_ENTRY_ATOM")]
    [InlineData("Probe @op(Expressions) = Atom | Other ;", "OP_ENTRY_ATOM")]
    [InlineData("Probe @op(Expressions) = Atom, Other ;", "OP_ENTRY_ATOM")]
    [InlineData("Probe @op(Expressions) = ;", "OP_ENTRY_ATOM")]
    public void AnEntryNamesOneTableAndOneOperand(string entry, string code) => AssertError(Grammar(entry), code);

#pragma verifies RDPG-GRAMMAR-016(2)
    [Theory]
    [InlineData("@below(unary) @below(postfix)", "BELOW_DUPLICATE")]
    [InlineData("@below", "BELOW_ARG")]
    [InlineData("@below(\"unary\")", "BELOW_ARG")]
    [InlineData("@below(unknown)", "LEVEL_UNKNOWN")]
    [InlineData("@below(elsewhere)", "LEVEL_NOT_IN_TABLE")]
    [InlineData("@attach(unary) @below(unary)", "BELOW_NOT_TIGHTER")]
    [InlineData("@attach(unary) @below(additive)", "BELOW_NOT_TIGHTER")]
    [InlineData("@attach(elsewhere)", "LEVEL_NOT_IN_TABLE")]
    // Without @attach the first level selected is the table's loosest.
    [InlineData("@below(assignment)", "BELOW_NOT_TIGHTER")]
    public void AttachAndBelowNameLevelsOfTheEntrysTable(string attributes, string code) =>
        AssertError(Grammar("Probe @op(Expressions) " + attributes + " = Atom ;") + "\nOutside @op(Others) = Atom ; @operators Others @leveled { @level elsewhere { @left: \"+\"; } }", code);

#pragma verifies RDPG-GRAMMAR-016(3), RDPG-GRAMMAR-016(4), RDPG-GRAMMAR-016(6)
    [Theory]
    // Every name drops an operator the entry would select.
    [InlineData("@except(\"?\") @attach(additive)", "OP_EXCEPT_UNKNOWN")]
    [InlineData("@except(\":\")", "OP_EXCEPT_UNKNOWN")]
    [InlineData("@except(Other)", "OP_EXCEPT_UNKNOWN")]
    [InlineData("@except", "EXCEPT_ARG")]
    [InlineData("@except(1)", "EXCEPT_ARG")]
    // Every mapping replaces a token suffix the entry selects, once.
    [InlineData("@suffix(\"+\" -> Other)", "OP_SUFFIX_UNKNOWN")]
    [InlineData("@suffix(\"(\" -> Other) @below(postfix)", "OP_SUFFIX_UNKNOWN")]
    [InlineData("@suffix(\"(\" -> Other, \"(\" -> CallSuffix)", "SUFFIX_DUPLICATE")]
    [InlineData("@suffix(\"(\" -> Missing)", "REF_UNK_RULE")]
    [InlineData("@suffix(Other)", "PARSE")]
    [InlineData("@suffix", "SUFFIX_ARG")]
    [InlineData("@suffix(Other -> Other)", "SUFFIX_ARG")]
    [InlineData("@suffix(\"(\" -> $A)", "SUFFIX_ARG")]
    // An entry selects at least one operator.
    [InlineData("@attach(postfix) @except(\"!\", CallSuffix, CastSuffix)", "OP_EMPTY_SELECTION")]
    public void ExceptAndSuffixNameWhatTheEntrySelects(string attributes, string code) =>
        AssertError(Grammar("Probe @op(Expressions) " + attributes + " = Atom ;"), code);

#pragma verifies RDPG-GRAMMAR-007(1), RDPG-GRAMMAR-007(4)
    [Theory]
    // A table no entry reads, and a level no entry selects, are checked all the same.
    [InlineData("@operators Unread { @level unreadAdditive { @left: \"+\", $Missing; } }", "REF_UNK_TOKEN")]
    [InlineData("@operators Unread { @level unreadAdditive { @left @over(unary): \"+\"; } }", "LEVEL_NOT_IN_TABLE")]
    [InlineData("@operators Unread { @level unreadSuffix { @suffix: \"(\" -> Missing; } }", "REF_UNK_RULE")]
    [InlineData("@operators Unread { @level unreadSuffix { @suffix: \"(\" @guard { @any(\"(\") }; } }", "OP_SUFFIX_RULE")]
    public void ATableIsCheckedWhetherOrNotAnEntryReadsIt(string table, string code) =>
        AssertError(Grammar("Probe @op(Expressions) = Atom ;") + "\n" + table, code);

#pragma verifies RDPG-GRAMMAR-007(1)
    [Fact]
    public void AnErrorInATableIsReportedOnceForEveryEntryThatReadsIt()
    {
        var source = Grammar("Probe @op(Expressions) = Atom ;").Replace("@left: \"+\", \"-\";", "@left: \"+\", \"-\", $Missing;", StringComparison.Ordinal);
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.Single(diags.Items, d => d.Code == "REF_UNK_TOKEN");
    }

#pragma verifies RDPG-GRAMMAR-016(5)
    [Theory]
    // A virtual suffix's guard is compiled for each entry that selects it: the
    // `@pattern` rule becomes a pattern of that entry.
    [InlineData("Probe @op(Expressions) = Atom ;", "@try(%Pat)", false)]
    // A guard outside any entry has no patterns.
    [InlineData("Probe @guard { @try(%Pat) } = Atom ;", "@any(\"as\")", true)]
    public void OnlyAnEntrysGuardNamesAPattern(string entry, string castGuard, bool refused)
    {
        var source = Grammar(entry).Replace("@any(\"as\")", castGuard, StringComparison.Ordinal) + "\nPat @pattern = \"as\" ;";
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        if (refused)
            Assert.Contains(diags.Items, d => d.Code == "REF_UNK_PAT" && d.Severity == DiagSeverity.Error);
        else
            Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-GRAMMAR-016(5)
    [Fact]
    public void APatternReferenceInAProductionIsRefused()
    {
        var source = Grammar("Probe @op(Expressions) = Atom ;") + "\nPat @pattern = \"as\" ;\nUser = %Pat ;";
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        var error = Assert.Single(diags.Items, d => d.Code == "LL_BAD_REF");
        Assert.Equal(DiagSeverity.Error, error.Severity);
        Assert.Contains("operator entry's guard", error.Message, StringComparison.Ordinal);
    }

#pragma verifies RDPG-GRAMMAR-016(6)
    [Theory]
    [InlineData("@below(unary)")]
    [InlineData("@except(\"+\")")]
    [InlineData("@suffix(\"(\" -> Other)")]
    public void OnlyAnEntrySelectsFromATable(string attribute) =>
        AssertError(Grammar("Probe " + attribute + " = Atom ;"), "OP_ENTRY_ATTR");

#pragma verifies RDPG-GRAMMAR-016(1)
    [Fact]
    public void AnEntryArgumentIsParsed()
    {
        var source = Grammar("Probe @op(Expressions) @suffix(\"(\" -> Other) = Atom ;");
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);

        // `->` maps a token only inside an entry's @suffix.
        var (_, _, _, _, misplaced) = TestPipelineHelpers.RunFrontEnd(Grammar("Probe @op(Expressions) @except(\"(\" -> Other) = Atom ;"));
        Assert.Contains(misplaced.Items, d => d.Code == "PARSE" && d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-ANALYSIS-003(1), RDPG-GRAMMAR-016(5)
    [Theory]
    // The operand's tokens and the prefix operators the entry selects.
    [InlineData("Probe @op(Expressions) = Atom ;", "\"!\" \"(\" \"-\" $A")]
    [InlineData("Probe @op(Expressions) @below(unary) = Atom ;", "\"(\" $A")]
    [InlineData("Probe @op(Expressions) @except(\"-\") = Atom ;", "\"!\" \"(\" $A")]
    // A declared @first is the entry's FIRST.
    [InlineData("Probe @op(Expressions) @first($A) = Atom ;", "$A")]
    public void AnEntryBeginsWithItsOperandOrASelectedPrefixOperator(string entry, string first)
    {
        var (model, _, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(Grammar(entry));
        var probe = RuleId(model, interner, "Probe");
        var tokens = Enumerable.Range(0, model.Tokens.Count).Where(token => model.First[probe].Contains(token)).Select(token => TokenName(model, interner, token)).Order(StringComparer.Ordinal);
        Assert.Equal(first, string.Join(" ", tokens));
    }

    private static void AssertError(string source, string code)
    {
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.Contains(diags.Items, d => d.Code == code && d.Severity == DiagSeverity.Error);
    }

    private static string Name(string op)
    {
        var parts = op.Split(' ');
        return parts[^1];
    }

    private static List<string> Operators(string source, string entry)
    {
        var (model, _, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(source);
        var plan = model.PrattPlans.Single(plan => interner.Get(model.Rules[plan.TargetRule.Value].NameTextId) == entry);
        var ops = new List<string>();
        ops.AddRange(plan.PrefixOps.Select(op => $"prefix {op.Prec} {TokenName(model, interner, op.Token.Value)}"));
        ops.AddRange(plan.InfixOps.Select(op => $"infix {op.Prec} {TokenName(model, interner, op.Token.Value)}"));
        ops.AddRange(plan.PostfixOps.Select(op => $"postfix {op.Prec} {TokenName(model, interner, op.Token.Value)}"));
        foreach (var suffix in plan.SuffixOps)
        {
            ops.Add(suffix.Kind == SuffixKind.Token
                ? $"suffix {suffix.Prec} {TokenName(model, interner, suffix.TokenOrPatternId)} -> {interner.Get(model.Rules[suffix.SuffixRule.Value].NameTextId)}"
                : $"suffix {suffix.Prec} {interner.Get(model.Patterns[suffix.TokenOrPatternId].NameTextId)}");
        }

        return ops;
    }

    private static int RuleId(GrammarModel model, Rdpg.Core.Text.IInterner interner, string name) =>
        model.Rules.Single(rule => interner.Get(rule.NameTextId) == name).Id.Value;

    private static string TokenName(GrammarModel model, Rdpg.Core.Text.IInterner interner, int token) =>
        model.Tokens[token].Key switch
        {
            AstTokenStringKey literal => interner.Get(literal.Literal.TextId),
            AstTokenIdentKey ident => "$" + interner.Get(ident.Identifier.TextId),
            _ => "?",
        };
}
