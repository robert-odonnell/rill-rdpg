using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

// The grammar-language side of an operator table: `@operators Name [@leveled]`, its
// `@level name { ... }` blocks, an infix operator's `@over(name)`, and the
// `@attach(name)` of a rule that stands only at that level or of an entry entered
// there. What they mean for a parse is RDPG-ANALYSIS-020 and RDPG-ANALYSIS-021,
// tested in OperandPlanningTests, OperandTests and LevelTests.
public sealed class LeveledTableGrammarTests
{
    private const string Tokens = """
        @tokens { Main { A: A; "+": Plus; "=": Assign; "(": LeftParen; ")": RightParen; "!": Bang; EndOfInput: EndOfInput; } }
        """;

#pragma verifies RDPG-GRAMMAR-014(1), RDPG-GRAMMAR-007(1)
    [Fact]
    public void LeveledIsATableAttributeWithNoArgument()
    {
        const string source = Tokens + """
            Start @start = Expr, Plain, $EndOfInput ;
            Expr @op(Bound) = Atom ;
            Plain @op(Free) = Atom ;
            Atom = $A ;
            @operators Bound @leveled { @level additive { @left: "+"; } }
            @operators Free { @level plus { @left: "+"; } }
            """;

        var (grammar, interner, diags) = Parse(source);
        Assert.Empty(diags.Items);
        var tables = grammar.Blocks.OfType<AstOperatorsBlock>().ToDictionary(table => interner.Get(table.Name.TextId));
        Assert.True(tables["Bound"].Leveled);
        Assert.False(tables["Free"].Leveled);

        // An entry of a leveled table binds by level; an entry of another table does not.
        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var names = model.LeveledRules.Select(rule => modelInterner.Get(model.Rules[rule].NameTextId)).ToArray();
        Assert.Equal(["Expr"], names);
    }

#pragma verifies RDPG-GRAMMAR-014(1)
    [Theory]
    [InlineData("@leveled(20)")]
    [InlineData("@leveled @leveled")]
    public void LeveledIsGivenOnceWithoutArguments(string attribute)
    {
        var (_, _, diags) = Parse(Tokens + "@operators Expr " + attribute + " { @level additive { @left: \"+\"; } }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-GRAMMAR-007(1), RDPG-ANALYSIS-017(1)
    [Fact]
    public void LevelsBindInBlockOrderLoosestFirst()
    {
        var (model, interner) = TestPipelineHelpers.ParseAndLower(Tokens + LevelEntry + LevelTable);
        var names = model.LevelNames.ToDictionary(pair => interner.Get(pair.Key), pair => pair.Value);
        Assert.Equal(new Dictionary<string, int> { ["assignment"] = 10, ["additive"] = 20, ["postfix"] = 30 }, names);

        // Operators in one level tie; a later level binds tighter.
        var plan = Assert.Single(model.PrattPlans);
        Assert.Equal(10, Assert.Single(plan.InfixOps, op => op.Fixity == PrattFixity.InfixR).Prec);
        Assert.Equal(20, Assert.Single(plan.InfixOps, op => op.Fixity == PrattFixity.InfixL).Prec);
        Assert.Equal(30, Assert.Single(plan.PostfixOps).Prec);
    }

#pragma verifies RDPG-GRAMMAR-007(4)
    [Theory]
    [InlineData("@left")]
    [InlineData("@right")]
    public void OverFollowsTheFixityOfALeftOrRightOperator(string fixity)
    {
        var source = Tokens + LevelEntry + LevelTable.Replace("@right @over(postfix)", fixity + " @over(postfix)", StringComparison.Ordinal);
        var (grammar, interner, diags) = Parse(source);
        Assert.Empty(diags.Items);
        var block = Assert.Single(grammar.Blocks.OfType<AstOperatorsBlock>());
        Assert.Equal("postfix", interner.Get(Assert.Single(block.Levels[0].Decls).Over!.TextId));
        // An operator that does not say `@over` has none.
        Assert.Null(Assert.Single(block.Levels[1].Decls).Over);

        // It stands for the binding power of the level it names.
        var (model, _) = TestPipelineHelpers.ParseAndLower(source);
        var plan = Assert.Single(model.PrattPlans);
        Assert.Equal(30, Assert.Single(plan.InfixOps, op => op.Prec == 10).Over);
        Assert.Equal(0, Assert.Single(plan.InfixOps, op => op.Prec == 20).Over);
    }

#pragma verifies RDPG-GRAMMAR-007(4)
    [Theory]
    [InlineData("@prefix @over(postfix): \"!\";")]
    [InlineData("@postfix @over(postfix): \"!\";")]
    [InlineData("@suffix @over(postfix): \"(\" -> Call;")]
    // It follows the fixity, not the operator list.
    [InlineData("@right: \"=\" @over(postfix);")]
    public void OverOnAnyOtherFixityOrPositionIsAParseError(string declaration)
    {
        var (_, _, diags) = Parse(Tokens + "@operators Expr { @level assignment { " + declaration + " } @level postfix { @postfix: \"!\"; } }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE");
    }

#pragma verifies RDPG-GRAMMAR-007(4)
    [Fact]
    public void OverIsGivenOnce()
    {
        var (_, _, diags) = Parse(Tokens + "@operators Expr { @level assignment { @right @over(postfix) @over(additive): \"=\"; } @level postfix { @postfix: \"!\"; } }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE" && d.Message.Contains("@over is given once", StringComparison.Ordinal));
    }

#pragma verifies RDPG-GRAMMAR-007(4)
    [Fact]
    public void OverNamesALevelOfItsOwnTable()
    {
        var source = Tokens + LevelEntry + LevelTable.Replace("@over(postfix)", "@over(elsewhere)", StringComparison.Ordinal)
            + "\nOther @op(Others) = Atom ; @operators Others { @level elsewhere { @left: \"+\"; } }";
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.Contains(diags.Items, d => d.Code == "LEVEL_NOT_IN_TABLE" && d.Severity == DiagSeverity.Error);
    }

    private const string LevelTable = """
        @operators Expr @leveled
        {
          @level assignment { @right @over(postfix): "="; }
          @level additive { @left: "+"; }
          @level postfix { @postfix: "!"; }
        }
        Atom = Form | $A ;
        Form @attach(assignment) = "(", ")" ;
        """;

    private const string LevelEntry = """
        Start @start = Expr, $EndOfInput ; Expr @op(Expr) = Atom ;
        """;

#pragma verifies RDPG-GRAMMAR-007(1), RDPG-GRAMMAR-007(5)
    [Theory]
    [InlineData("@level additive sum { @left: \"+\"; }")]
    [InlineData("@level 5 { @left: \"+\"; }")]
    [InlineData("@level { @left: \"+\"; }")]
    [InlineData("@left: \"+\";")]
    public void ALevelIsNamedByOneName(string level)
    {
        var (_, _, diags) = Parse(Tokens + "@operators Expr { " + level + " }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE");
    }

#pragma verifies RDPG-GRAMMAR-007(5)
    [Fact]
    public void ALevelDeclaresAnOperator()
    {
        var (_, _, diags) = Parse(Tokens + "@operators Expr { @level additive { } }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "LEVEL_EMPTY");
    }

#pragma verifies RDPG-GRAMMAR-007(5)
    [Theory]
    // In one table, or in two: `@attach` names a level of the grammar.
    [InlineData("@operators Expr @leveled { @level additive { @left: \"+\"; } @level additive { @left: \"=\"; } }")]
    [InlineData("@operators Expr @leveled { @level additive { @left: \"+\"; } } @operators Other @leveled { @level additive { @left: \"+\"; } }")]
    public void ALevelNameIsDeclaredOnce(string tables)
    {
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(Tokens + LevelEntry + "Atom = $A ;\n" + tables);
        Assert.Contains(diags.Items, d => d.Code == "LEVEL_DUPLICATE" && d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-GRAMMAR-015(2)
    [Fact]
    public void AttachIsARuleAttributeNamingTheLevelItStandsAt()
    {
        const string source = Tokens + LevelEntry + LevelTable;

        var (grammar, interner, diags) = Parse(source);
        Assert.Empty(diags.Items);
        var form = grammar.Blocks.OfType<AstRuleDecl>().Single(rule => interner.Get(rule.Name.TextId) == "Form");
        var attach = Assert.Single(form.Attrs, attr => attr.Name == AstAttrName.Attach);
        var name = Assert.IsType<AstRuleRef>(Assert.IsType<AstRefAttrArg>(Assert.Single(attach.Args)).Ref);
        Assert.Equal("assignment", interner.Get(name.Identifier.TextId));

        // The name stands for the binding power: nothing past the grammar repeats it.
        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var levels = model.RuleLevels.ToDictionary(pair => modelInterner.Get(model.Rules[pair.Key].NameTextId), pair => pair.Value);
        Assert.Equal(new Dictionary<string, int> { ["Form"] = 10 }, levels);
        Assert.Empty(model.LeveledEntries);

        // It guards the rule with the operand's level, and seals the operand at that level after it.
        var dsl = TestPipelineHelpers.GenerateParserDsl(source);
        Assert.Contains("level=10", dsl);
        Assert.Contains("seal-at level=10", dsl);
        Assert.Contains(" operands", dsl);
    }

#pragma verifies RDPG-ANALYSIS-021(5)
    [Fact]
    public void ATableWithoutAnAttachedRuleRecordsNoOperand()
    {
        var attached = Tokens + LevelEntry + LevelTable;
        var plain = attached.Replace("@attach(assignment) ", "", StringComparison.Ordinal);

        // The same grammar but for the attribute: what the attribute adds to its loop is all there is to leave out.
        Assert.Contains("BeginOperand(", TestPipelineHelpers.GenerateParserProgramCSharp(attached));
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(plain);
        foreach (var recorded in new[] { "BeginOperand", "EndOperand", "RequireLevel", "SealLevel" })
            Assert.DoesNotContain(recorded, csharp);
        var dsl = TestPipelineHelpers.GenerateParserDsl(plain);
        foreach (var recorded in new[] { " operands", "seal-at", "require-level" })
            Assert.DoesNotContain(recorded, dsl);
    }

#pragma verifies RDPG-ANALYSIS-021(1)
    [Fact]
    public void AnAttachedRuleChecksItsLevelWhereItBegins()
    {
        // Reached through a rule with one production, which makes no decision, so no
        // decision asks its level: the rule and its trial parse check it themselves.
        var source = Tokens + LevelEntry + LevelTable.Replace("Atom = Form | $A ;", "Atom = Lead | $A ; Lead = Form ;", StringComparison.Ordinal);

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        Assert.Contains("require-level level=10", TestPipelineHelpers.GenerateParserDsl(source));
        Assert.Contains("RequireLevel(10);", TestPipelineHelpers.GenerateParserProgramCSharp(source));
    }

#pragma verifies RDPG-ANALYSIS-021(1), RDPG-RECOVERY-019, RDPG-RECOVERY-022
    [Fact]
    public void ARuleBothSealedAndAttachedStandsAtItsLevelAndIsSealed()
    {
        // `@sealed` stops every operator after the rule, so it holds the level's seal too;
        // the level still decides where the rule stands.
        var source = Tokens + LevelEntry + LevelTable.Replace("Form @attach(assignment)", "Form @attach(assignment) @sealed", StringComparison.Ordinal);

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        var dsl = TestPipelineHelpers.GenerateParserDsl(source);
        Assert.Contains("require-level level=10", dsl);
        Assert.DoesNotContain("seal-at", dsl);
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(source);
        Assert.Contains("RequireLevel(10);", csharp);
        Assert.Contains("Seal();", csharp);
        Assert.DoesNotContain("SealAt(", csharp);
    }

#pragma verifies RDPG-GRAMMAR-015(3), RDPG-GRAMMAR-016(2), RDPG-GRAMMAR-014(1)
    [Fact]
    public void AnEntryAttachedToALevelIsEnteredThere()
    {
        const string source = Tokens + """
            Start @start = Expr, Tight, $EndOfInput ;
            Expr @op(Expr) = Atom ;
            Tight @op(Expr) @attach(unary) = Atom ;
            Atom = $A ;
            @operators Expr @leveled { @level additive { @left: "+"; } @level unary { @prefix: "!"; } @level postfix { @postfix: "!"; } }
            """;

        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var entries = model.LeveledEntries.ToDictionary(pair => modelInterner.Get(model.Rules[pair.Key].NameTextId), pair => pair.Value);
        Assert.Equal(new Dictionary<string, int> { ["Tight"] = 20 }, entries);
        Assert.Empty(model.RuleLevels);
        // The entry selects the operators from that level on.
        var tight = model.PrattPlans.Single(plan => modelInterner.Get(model.Rules[plan.TargetRule.Value].NameTextId) == "Tight");
        Assert.Empty(tight.InfixOps);
        Assert.Single(tight.PrefixOps);
        Assert.Single(tight.PostfixOps);
        // An entry reads the table from that binding power.
        Assert.Contains("Parse_Tight_bp(20);", TestPipelineHelpers.GenerateParserProgramCSharp(source));
    }

#pragma verifies RDPG-GRAMMAR-015(2), RDPG-GRAMMAR-015(3), RDPG-GRAMMAR-014(1)
    [Theory]
    [InlineData("@attach", "ATTACH_ARG")]
    [InlineData("@attach(assignment, additive)", "ATTACH_ARG")]
    [InlineData("@attach(5)", "ATTACH_ARG")]
    [InlineData("@attach(\"assignment\")", "ATTACH_ARG")]
    [InlineData("@attach($A)", "ATTACH_ARG")]
    [InlineData("@attach(assignment) @attach(additive)", "ATTACH_DUPLICATE")]
    // A name no table gives is an error.
    [InlineData("@attach(multiplicative)", "ATTACH_UNKNOWN_LEVEL")]
    public void AttachNamesOneLevelATableGives(string attribute, string code)
    {
        var source = Tokens + LevelEntry + LevelTable.Replace("@attach(assignment)", attribute, StringComparison.Ordinal);

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.Contains(diags.Items, d => d.Code == code && d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-GRAMMAR-014(1), RDPG-GRAMMAR-015(3)
    [Fact]
    public void OnlyAnEntryOfALeveledTableIsEnteredAtALevel()
    {
        // A table that is not leveled is entered at its loosest.
        var source = Tokens + "Start @start = Expr, $EndOfInput ; Expr @op(Expr) @attach(additive) = Atom ;\n"
            + LevelTable.Replace("@operators Expr @leveled", "@operators Expr", StringComparison.Ordinal);

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.Contains(diags.Items, d => d.Code == "ATTACH_NOT_LEVELED" && d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-GRAMMAR-015(4)
    [Theory]
    // Read only from an LL rule: it never begins an operand.
    [InlineData("""
        Start @start = Expr, Form, $EndOfInput ; Expr @op(Expr) = Atom ; Form @attach(assignment) = "(", ")" ;
        @operators Expr @leveled { @level assignment { @left: "+"; } } Atom = $A ;
        """, true)]
    // The atom of a table that is not leveled.
    [InlineData("""
        Start @start = Expr, $EndOfInput ; Expr @op(Expr) = Atom ;
        @operators Expr { @level assignment { @left: "+"; } } Atom = Form | $A ; Form @attach(assignment) = "(", ")" ;
        """, true)]
    // Inside an operand, not at its start.
    [InlineData("""
        Start @start = Expr, $EndOfInput ; Expr @op(Expr) = Atom ;
        @operators Expr @leveled { @level assignment { @left: "+"; } } Atom = $A | "!", Form ; Form @attach(assignment) = "(", ")" ;
        """, true)]
    // Through a rule that leads the atom, and through the operand of an entry that is the operand.
    [InlineData("""
        Start @start = Outer, $EndOfInput ; Outer @op(Outer) = Inner ; Inner @op(Inner) = Atom ; Lead = Form ;
        @operators Outer @leveled { @level assignment { @left: "+"; } }
        @operators Inner @leveled { @level postfix { @postfix: "!"; } } Atom = Lead | $A ; Form @attach(postfix) = "(", ")" ;
        """, false)]
    public void AnAttachedRuleMustBeAbleToBeginTheOperandOfALeveledTable(string body, bool refused)
    {
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(Tokens + body);
        if (refused)
            Assert.Contains(diags.Items, d => d.Code == "LEVEL_NOT_OPERAND" && d.Severity == DiagSeverity.Error);
        else
            Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
    }

#pragma verifies RDPG-GRAMMAR-015(4)
    [Theory]
    // A rule read by an entry of another table: the innermost @leveled entry reads it.
    [InlineData("""
        Start @start = Outer, $EndOfInput ; Outer @op(Outer) = Inner ; Inner @op(Inner) = Atom ; Lead = Form ;
        @operators Outer @leveled { @level assignment { @left: "+"; } }
        @operators Inner @leveled { @level postfix { @postfix: "!"; } } Atom = Lead | $A ; Form @attach(assignment) = "(", ")" ;
        """, true)]
    // An entry attached to a level of its own table, read as the operand of another table's entry.
    [InlineData("""
        Start @start = Outer, $EndOfInput ; Outer @op(Outer) = Inner ; Inner @op(Inner) @attach(postfix) = Atom ;
        @operators Outer @leveled { @level assignment { @left: "+"; } }
        @operators Inner @leveled { @level prefix { @prefix: "!"; } @level postfix { @postfix: "!"; } } Atom = $A ;
        """, true)]
    // An entry of a table that is not @leveled reads no level, so the @leveled entry around it reads the rule.
    [InlineData("""
        Start @start = Outer, $EndOfInput ; Outer @op(Outer) = Inner ; Inner @op(Inner) = Atom ;
        @operators Outer @leveled { @level assignment { @left: "+"; } }
        @operators Inner { @level postfix { @postfix: "!"; } } Atom = Form | $A ; Form @attach(assignment) = "(", ")" ;
        """, false)]
    // An entry read as the operand of another entry of its own table.
    [InlineData("""
        Start @start = Expr, $EndOfInput ; Expr @op(Expr) = Unary ; Unary @op(Expr) @attach(prefix) = Atom ;
        @operators Expr @leveled { @level assignment { @left: "+"; } @level prefix { @prefix: "!"; } } Atom = $A ;
        """, false)]
    public void AnAttachedLevelIsALevelOfTheTableWhoseEntryReadsIt(string body, bool refused)
    {
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(Tokens + body);
        if (refused)
            Assert.Contains(diags.Items, d => d.Code == "LEVEL_NOT_IN_TABLE" && d.Severity == DiagSeverity.Error);
        else
            Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
    }

    private static (AstGrammar Grammar, IInterner Interner, DiagSink Diags) Parse(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner);
        return (parser.Parse(), interner, diags);
    }
}
