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

        Start @start = Expr, $EndOfInput;
        Expr @op(Expr) @first($Integer, "[") = Atom ;

        @operators Expr
        {
          @level p10 { @left: "+"; }
        }

        Atom = $Integer | ArrayLiteral;
        ArrayLiteral = "[", [ ArrayElementList ], "]";
        ArrayElementList = Expr, { ",", Expr }@loop, [ "," ];
        """;

#pragma verifies RDPG-ANALYSIS-005(1), RDPG-ANALYSIS-005(2), RDPG-CONFORM-007(2), RDPG-ANALYSIS-003(1), RDPG-ANALYSIS-004(2)
    [Fact]
    public void ASeparatedListOfEntriesLooksTwoTokensPastEachSeparator()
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

#pragma verifies RDPG-ANALYSIS-005(2), RDPG-CONFORM-007(2), RDPG-ANALYSIS-003(1)
    [Fact]
    public void CSharpEmissionChecksSecondTokenBeforeConsumingSeparator()
    {
        var parser = TestPipelineHelpers.GenerateParserProgramCSharp(Grammar);

        // The separator is read once, then every token that begins an element at once.
        var test = System.Text.RegularExpressions.Regex.Match(
            parser, @"if \(PeekKind\(0\) == TokenKind\.Comma && (IsAny_\d+)\(PeekKind\(1\)\)\)").Groups[1].Value;
        Assert.Equal(["Integer", "LeftBracket"], TestPipelineHelpers.KindTestTokens(parser, test).Order());
        // A separator that ends the list leaves the loop as every other token does,
        // so nothing tests for it.
        Assert.DoesNotContain("PeekKind(1) == TokenKind.RightBracket", parser, StringComparison.Ordinal);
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
