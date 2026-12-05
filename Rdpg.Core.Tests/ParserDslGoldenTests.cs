using System.IO;
using Rdpg.Core.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class ParserDslGoldenTests
{
    private const string Grammar = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
          }
        }

        @ll
        {
          Start @start = Item, [Item] ;
          Item = $A | $B ;
        }
""";

    private const string PrattGrammar = """
        @tokens
        {
          Main
          {
            Number: Number;
            "(": LeftParen;
            ")": RightParen;
            "+": Plus;
            "*": Star;
          }
        }

        @ll
        {
          Start @start = Expr ;
          Expr @op = ;
        }

        @op Expr
        {
          Atom @atom = $Number | "(", Expr, ")" ;
          CallSuffix = "(", ")" ;
          @left 10: "+";
          @left 20: "*";
          @suffix 30: CallSuffix @virtual;
        }
        """;

    private const string SplitGrammar = """
            @tokens
            {
              Main
              {
                Identifier: Identifier;
                "<": LessThan;
                ">": GreaterThan;
                ">>": RightShift;
                ">>>": RightShift3;
                "(": LeftParen;
                ")": RightParen;
              }
            }

            @split
            {
              angle: ">>" -> ">", ">";
              angle: ">>>" -> ">", ">", ">";
            }

            @ll
            {
              Start @start = Expr ;
              Expr @op = ;
            }

            @op Expr
            {
              @suffix 95: TypeArgsCall @virtual @guard
              {
                @split(angle, @any("<") && @try(TypeArgs, "("))
              };

              Atom @atom = $Identifier ;
              TypeArgs = "<", $Identifier, ">" ;
              TypeArgsCall = TypeArgs, "(", ")" ;
            }
            """;

    // spec: RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void GeneratedDsl_MatchesGolden()
    {
        var actual = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDsl(Grammar));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "parser.events.golden.dsl")));
        Assert.Equal(expected, actual);
    }

    // spec: RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void GeneratedPrattDsl_MatchesGolden()
    {
        var actual = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDsl(PrattGrammar));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "parser.pratt.events.golden.dsl")));
        Assert.Equal(expected, actual);
    }

    // spec: RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void SplitDsl_MatchesGolden()
    {
        var actual = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDsl(SplitGrammar));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "parser.split.events.golden.dsl")));
        Assert.Equal(expected, actual);
    }

    [SnapshotGuardFact]
    public void DslSections_AreStable()
    {
        var decisions = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDslSection(PrattGrammar, ParserDslSectionKind.Decisions));
        var parsers = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDslSection(PrattGrammar, ParserDslSectionKind.Units));

        Assert.Contains("section Decisions", decisions);
        Assert.Contains("section Units", parsers);
    }
}
