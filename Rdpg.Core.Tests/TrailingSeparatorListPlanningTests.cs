using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class TrailingSeparatorListPlanningTests
{
    private const string Grammar = """
        @tokens
        {
          Special
          {
            EndOfInput: EndOfInput;
            Error: Error;
          }
          Main
          {
            Integer: Integer;
            "[": LeftBracket;
            "]": RightBracket;
            ",": Comma;
            "+": Plus;
          }
        }

        @ll
        {
          Start @start = Expr, $EndOfInput;
          Expr @op @first($Integer, "[") = ;
        }

        @op Expr
        {
          @left 10: "+";

          Atom @atom = $Integer | ArrayLiteral;
          ArrayLiteral = "[", [ ArrayElementList ], "]";
          ArrayElementList = Expr, { ",", Expr }@loop, [ "," ];
        }
        """;

    // spec: RDPG-ANALYSIS-005(1), RDPG-ANALYSIS-005(2), RDPG-CONFORM-007(2), RDPG-ANALYSIS-003(1), RDPG-ANALYSIS-004(2)
    [Fact]
    public void PrattLocalSeparatedRepeatUsesTwoTokenBoundaryPlan()
    {
        var (model, plan, _, interner) = TestPipelineHelpers.BuildParserProgramFromGrammar(Grammar);
        var comma = FindToken(model, interner, "Comma");
        var integer = FindToken(model, interner, "Integer");
        var rightBracket = FindToken(model, interner, "RightBracket");

        var loop = Assert.Single(plan.Functions.SelectMany(function => function.Ops.OfType<PlanLoop>()));

        Assert.Empty(loop.BodyEntries);
        Assert.Contains(loop.BodyLookaheadEntries, entry =>
            entry.Lookahead.SequenceEqual([comma, integer]));
        Assert.Contains(loop.ExitLookaheadEntries, entry =>
            entry.Lookahead.SequenceEqual([comma, rightBracket]));
        Assert.Contains(loop.ExitLookaheadEntries, entry =>
            entry.Lookahead.SequenceEqual([comma, comma]));
    }

    // spec: RDPG-ANALYSIS-005(2), RDPG-CONFORM-007(2), RDPG-ANALYSIS-003(1)
    [Fact]
    public void CSharpEmissionChecksSecondTokenBeforeConsumingSeparator()
    {
        var parser = TestPipelineHelpers.GenerateParserProgramCSharp(Grammar);

        Assert.Contains(
            "PeekKind(0) == TokenKind.Comma && PeekKind(1) == TokenKind.Integer",
            parser,
            StringComparison.Ordinal);
        Assert.Contains(
            "PeekKind(0) == TokenKind.Comma && PeekKind(1) == TokenKind.RightBracket",
            parser,
            StringComparison.Ordinal);
        Assert.DoesNotContain("break;\n            break;", parser, StringComparison.Ordinal);
    }


    private static TokenId FindToken(
        GrammarModel model,
        Rdpg.Core.Text.StringInterner interner,
        string kindName)
    {
        return Assert.Single(model.Tokens, token =>
            interner.Get(token.KindNameTextId) == kindName).Id;
    }
}
