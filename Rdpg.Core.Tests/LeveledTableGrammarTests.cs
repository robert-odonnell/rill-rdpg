using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

// The grammar-language side of a leveled operator table: the `@leveled` rule
// attribute and an infix operator's `@over(N)`. What they mean for a parse is
// RDPG-ANALYSIS-020, tested in OperandPlanningTests and OperandTests.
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

    private static (AstGrammar Grammar, IInterner Interner, DiagSink Diags) Parse(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner);
        return (parser.Parse(), interner, diags);
    }
}
