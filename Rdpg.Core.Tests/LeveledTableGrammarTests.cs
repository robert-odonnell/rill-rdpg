using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

// The grammar-language side of a leveled operator table: the `@leveled` rule
// attribute, an infix operator's `@over(N)`, the `@level(name)` that names a
// precedence, and the `@attach(name)` of a rule that stands only at that level or
// of a table entered there. What they mean for a parse is RDPG-ANALYSIS-020
// and RDPG-ANALYSIS-021, tested in OperandPlanningTests, OperandTests and LevelTests.
public sealed class LeveledTableGrammarTests
{
    private const string Tokens = """
        @tokens { Main { A: A; "+": Plus; "=": Assign; "(": LeftParen; ")": RightParen; "!": Bang; EndOfInput: EndOfInput; } }
        """;

    // spec: RDPG-GRAMMAR-014(1), RDPG-GRAMMAR-006(1)
    [Fact]
    public void LeveledIsAnOperatorRuleAttributeWithNoArgument()
    {
        const string source = Tokens + """
            @ll {
              Start @start = Expr, $EndOfInput ;
              Expr @op @leveled @first($A) = ;
              Plain @op @first($A) = ;
            }
            @op Expr { @left 10: "+"; Atom @atom = $A ; }
            @op Plain { @left 10: "+"; Atom @atom = $A ; }
            """;

        var (grammar, interner, diags) = Parse(source);
        Assert.Empty(diags.Items);
        var rules = grammar.Blocks.OfType<AstLLBlock>().Single().Rules;
        var leveled = Assert.Single(rules.Single(rule => interner.Get(rule.Name.TextId) == "Expr").Attrs, attr => attr.Name == AstAttrName.Leveled);
        Assert.Empty(leveled.Args);
        Assert.DoesNotContain(rules.Single(rule => interner.Get(rule.Name.TextId) == "Plain").Attrs, attr => attr.Name == AstAttrName.Leveled);

        // Only the rule that declares it is leveled; the table that rule names binds by level.
        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var names = model.LeveledRules.Select(rule => modelInterner.Get(model.Rules[rule].NameTextId)).ToArray();
        Assert.Equal(["Expr"], names);
    }

    // spec: RDPG-GRAMMAR-007(4)
    [Theory]
    [InlineData("@left", 130)]
    [InlineData("@right", 130)]
    public void OverFollowsThePrecedenceOfALeftOrRightOperator(string fixity, int over)
    {
        var (grammar, _, diags) = Parse(Tokens + "@op Expr { " + fixity + " 10 @over(" + over + "): \"=\"; @left 20: \"+\"; Atom @atom = $A ; }");
        Assert.Empty(diags.Items);
        var block = Assert.IsType<AstOPBlock>(Assert.Single(grammar.Blocks.OfType<AstOPBlock>()));
        Assert.Equal(over, Assert.IsType<AstOPPrecDeclItem>(block.Items[0]).PrecDecl.Over);
        // An operator that does not say `@over` has none.
        Assert.Equal(0, Assert.IsType<AstOPPrecDeclItem>(block.Items[1]).PrecDecl.Over);
    }

    // spec: RDPG-GRAMMAR-007(4)
    [Theory]
    [InlineData("@prefix 10 @over(130): \"!\";")]
    [InlineData("@postfix 10 @over(130): \"!\";")]
    [InlineData("@suffix 10 @over(130): \"(\" -> Call;")]
    // It follows the precedence, not the operator list.
    [InlineData("@right 10: \"=\" @over(130);")]
    public void OverOnAnyOtherFixityOrPositionIsAParseError(string declaration)
    {
        var (_, _, diags) = Parse(Tokens + "@op Expr { " + declaration + " Atom @atom = $A ; Call = \"(\", \")\" ; }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE");
    }

    // spec: RDPG-GRAMMAR-007(4)
    [Theory]
    [InlineData("@right 10 @over(130) @over(140): \"=\";")]
    [InlineData("@right 10 @over(130) @level(assignment) @over(130): \"=\";")]
    public void OverIsGivenOnce(string declaration)
    {
        var (_, _, diags) = Parse(Tokens + "@op Expr { " + declaration + " Atom @atom = $A ; }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE" && d.Message.Contains("@over is given once", StringComparison.Ordinal));
    }

    private const string LevelTable = """
        @op Expr {
          @right 5 @over(30) @level(assignment): "=";
          @left 10 @level(additive): "+";
          @postfix 25: "!";
          Atom @atom = Form | $A ;
          Form @attach(assignment) = "(", ")" ;
        }
        """;

    private const string LevelEntry = """
        @ll { Start @start = Expr, $EndOfInput ; Expr @op @leveled @first($A, "(") = ; }
        """;

    // spec: RDPG-GRAMMAR-015(1)
    [Theory]
    [InlineData("@right 5 @over(30) @level(assignment)")]
    [InlineData("@right 5 @level(assignment) @over(30)")]
    public void APrecedenceIsNamedWithLevel(string declaration)
    {
        var source = Tokens + LevelEntry + LevelTable.Replace("@right 5 @over(30) @level(assignment)", declaration, StringComparison.Ordinal);

        var (grammar, interner, diags) = Parse(source);
        Assert.Empty(diags.Items);
        var decls = grammar.Blocks.OfType<AstOPBlock>().Single().Items.OfType<AstOPPrecDeclItem>().Select(item => item.PrecDecl).ToArray();
        Assert.Equal(["assignment", "additive", null], decls.Select(decl => decl.LevelName is { } name ? interner.Get(name.TextId) : null));
        Assert.Equal(30, decls[0].Over);

        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var names = model.LevelNames.ToDictionary(pair => modelInterner.Get(pair.Key), pair => pair.Value);
        Assert.Equal(new Dictionary<string, int> { ["assignment"] = 5, ["additive"] = 10 }, names);
    }

    // spec: RDPG-GRAMMAR-015(1)
    [Theory]
    [InlineData("@left 10 @level(additive) @level(sum): \"+\";")]
    [InlineData("@left 10 @level(5): \"+\";")]
    [InlineData("@left 10 @level(): \"+\";")]
    public void ALevelNameIsOneName(string declaration)
    {
        var (_, _, diags) = Parse(Tokens + "@op Expr { " + declaration + " Atom @atom = $A ; }");
        Assert.Contains(diags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE");
    }

    // spec: RDPG-GRAMMAR-015(1)
    [Fact]
    public void ANameStandsForOneBindingPower()
    {
        // Two tables may give the same name to the same binding power, not to two.
        const string body = """
            @ll { Start @start = Expr, Other, $EndOfInput ; Expr @op @leveled @first($A) = ; Other @op @leveled @first($A) = ; }
            @op Expr { @left 10 @level(additive): "+"; Atom @atom = $A ; }
            @op Other { @left 10 @level(additive): "+"; OtherAtom @atom = $A ; }
            """;
        var (_, _, _, _, same) = TestPipelineHelpers.RunFrontEnd(Tokens + body);
        Assert.DoesNotContain(same.Items, d => d.Severity == DiagSeverity.Error);

        var (_, _, _, _, two) = TestPipelineHelpers.RunFrontEnd(Tokens + body.Replace("@left 10 @level(additive): \"+\"; OtherAtom", "@left 12 @level(additive): \"+\"; OtherAtom", StringComparison.Ordinal));
        Assert.Contains(two.Items, d => d.Code == "LEVEL_NAME_CONFLICT" && d.Severity == DiagSeverity.Error);
    }

    // spec: RDPG-GRAMMAR-015(2)
    [Fact]
    public void AttachIsARuleAttributeNamingTheLevelItStandsAt()
    {
        const string source = Tokens + LevelEntry + LevelTable;

        var (grammar, interner, diags) = Parse(source);
        Assert.Empty(diags.Items);
        var form = grammar.Blocks.OfType<AstOPBlock>().Single().Items.OfType<AstOPRuleDeclItem>()
            .Select(item => item.RuleDecl).Single(rule => interner.Get(rule.Name.TextId) == "Form");
        var attach = Assert.Single(form.Attrs, attr => attr.Name == AstAttrName.Attach);
        var name = Assert.IsType<AstRuleRef>(Assert.IsType<AstRefAttrArg>(Assert.Single(attach.Args)).Ref);
        Assert.Equal("assignment", interner.Get(name.Identifier.TextId));

        // The name stands for the binding power: nothing past the grammar repeats it.
        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var levels = model.RuleLevels.ToDictionary(pair => modelInterner.Get(model.Rules[pair.Key].NameTextId), pair => pair.Value);
        Assert.Equal(new Dictionary<string, int> { ["Form"] = 5 }, levels);
        Assert.Empty(model.LeveledEntries);

        // It guards the rule with the operand's level, and seals the operand at that level after it.
        var dsl = TestPipelineHelpers.GenerateParserDsl(source);
        Assert.Contains("level=5", dsl);
        Assert.Contains("seal-at level=5", dsl);
        Assert.Contains(" operands", dsl);
    }

    // spec: RDPG-ANALYSIS-021(1)
    [Fact]
    public void AnAttachedRuleChecksItsLevelWhereItBegins()
    {
        // Reached through a rule with one production, which makes no decision, so no
        // decision asks its level: the rule and its trial parse check it themselves.
        var source = Tokens + LevelEntry + LevelTable.Replace("Atom @atom = Form | $A ;", "Atom @atom = Lead | $A ; Lead = Form ;", StringComparison.Ordinal);

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        Assert.Contains("require-level level=5", TestPipelineHelpers.GenerateParserDsl(source));
        Assert.Contains("RequireLevel(5);", TestPipelineHelpers.GenerateParserProgramCSharp(source));
    }

    // spec: RDPG-ANALYSIS-021(1), RDPG-RECOVERY-019, RDPG-RECOVERY-022
    [Fact]
    public void ARuleBothSealedAndAttachedStandsAtItsLevelAndIsSealed()
    {
        // `@sealed` stops every operator after the rule, so it holds the level's seal too;
        // the level still decides where the rule stands.
        var source = Tokens + LevelEntry + LevelTable.Replace("Form @attach(assignment)", "Form @attach(assignment) @sealed", StringComparison.Ordinal);

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        var dsl = TestPipelineHelpers.GenerateParserDsl(source);
        Assert.Contains("require-level level=5", dsl);
        Assert.DoesNotContain("seal-at", dsl);
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(source);
        Assert.Contains("RequireLevel(5);", csharp);
        Assert.Contains("Seal();", csharp);
        Assert.DoesNotContain("SealAt(", csharp);
    }

    // spec: RDPG-GRAMMAR-015(3), RDPG-GRAMMAR-014(1)
    [Fact]
    public void ALeveledTableAttachedToALevelIsEnteredThere()
    {
        const string source = Tokens + """
            @ll {
              Start @start = Expr, Tight, $EndOfInput ;
              Expr @op @leveled @first($A) = ;
              Tight @op @leveled @attach(unary) @first($A) = ;
            }
            @op Expr { @left 10: "+"; @prefix 20 @level(unary): "!"; Atom @atom = $A ; }
            @op Tight { @postfix 25: "!"; TightAtom @atom = $A ; }
            """;

        var (model, modelInterner) = TestPipelineHelpers.ParseAndLower(source);
        var entries = model.LeveledEntries.ToDictionary(pair => modelInterner.Get(model.Rules[pair.Key].NameTextId), pair => pair.Value);
        Assert.Equal(new Dictionary<string, int> { ["Tight"] = 20 }, entries);
        Assert.Empty(model.RuleLevels);
        // An entry reads the table from that binding power.
        Assert.Contains("Parse_Tight_bp(20);", TestPipelineHelpers.GenerateParserProgramCSharp(source));
    }

    // spec: RDPG-GRAMMAR-015(2), RDPG-GRAMMAR-015(3), RDPG-GRAMMAR-014(1)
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

    // spec: RDPG-GRAMMAR-014(1), RDPG-GRAMMAR-015(3)
    [Theory]
    // @leveled takes no binding power: an entry names its level.
    [InlineData("Expr @op @leveled(20) @first($A) = ;", "LEVELED_ARG_COUNT")]
    // A table that is not leveled is entered at its loosest.
    [InlineData("Expr @op @attach(additive) @first($A) = ;", "ATTACH_NOT_LEVELED")]
    public void OnlyALeveledTableIsEnteredAtALevel(string rule, string code)
    {
        var source = Tokens + "@ll { Start @start = Expr, $EndOfInput ; " + rule + " }\n" + LevelTable;

        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(source);
        Assert.Contains(diags.Items, d => d.Code == code && d.Severity == DiagSeverity.Error);
    }

    // spec: RDPG-GRAMMAR-015(4)
    [Theory]
    // Read only from an LL rule: it never begins an operand.
    [InlineData("""
        @ll { Start @start = Expr, Form, $EndOfInput ; Expr @op @leveled @first($A) = ; Form @attach(assignment) = "(", ")" ; }
        @op Expr { @left 10 @level(assignment): "+"; Atom @atom = $A ; }
        """, true)]
    // The atom of a table that is not leveled.
    [InlineData("""
        @ll { Start @start = Expr, $EndOfInput ; Expr @op @first($A, "(") = ; }
        @op Expr { @left 10 @level(assignment): "+"; Atom @atom = Form | $A ; Form @attach(assignment) = "(", ")" ; }
        """, true)]
    // Inside an operand, not at its start.
    [InlineData("""
        @ll { Start @start = Expr, $EndOfInput ; Expr @op @leveled @first($A, "!") = ; }
        @op Expr { @left 10 @level(assignment): "+"; Atom @atom = $A | "!", Form ; Form @attach(assignment) = "(", ")" ; }
        """, true)]
    // Through a rule that leads the atom, and through the atom of a table that is the atom.
    [InlineData("""
        @ll { Start @start = Outer, $EndOfInput ; Outer @op @leveled @first($A, "(") = ; Inner @op @leveled @first($A, "(") = ; Lead = Form ; }
        @op Outer { @left 10 @level(assignment): "+"; OuterAtom @atom = Inner ; }
        @op Inner { @postfix 25: "!"; Atom @atom = Lead | $A ; Form @attach(assignment) = "(", ")" ; }
        """, false)]
    public void AnAttachedRuleMustBeAbleToBeginTheOperandOfALeveledTable(string body, bool refused)
    {
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(Tokens + body);
        if (refused)
            Assert.Contains(diags.Items, d => d.Code == "LEVEL_NOT_OPERAND" && d.Severity == DiagSeverity.Error);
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
