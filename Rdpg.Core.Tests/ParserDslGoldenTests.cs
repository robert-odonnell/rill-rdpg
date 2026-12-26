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

        Start @start = Item, [Item] ;
        Item = $A | $B ;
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

        Start @start = Expr ;
        Expr @op(Expr) = Atom ;

        @operators Expr
        {
          @level p10 { @left: "+"; }
          @level p20 { @left: "*"; }
          @level p30 { @suffix: CallSuffix @virtual; }
        }

        Atom = $Number | "(", Expr, ")" ;
        CallSuffix = "(", ")" ;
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

            Start @start = Expr ;
            Expr @op(Expr) = Atom ;

            @operators Expr
            {
              @level p95
              {
                @suffix: TypeArgsCall @virtual @guard
                {
                  @split(angle, @any("<") && @try(TypeArgs, "("))
                };
              }
            }

            Atom = $Identifier ;
            TypeArgs = "<", $Identifier, ">" ;
            TypeArgsCall = TypeArgs, "(", ")" ;
            """;

#pragma verifies RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void GeneratedDsl_MatchesGolden()
    {
        var actual = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDsl(Grammar));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "parser.events.golden.dsl")));
        Assert.Equal(expected, actual);
    }

#pragma verifies RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void GeneratedPrattDsl_MatchesGolden()
    {
        var actual = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDsl(PrattGrammar));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "parser.pratt.events.golden.dsl")));
        Assert.Equal(expected, actual);
    }

#pragma verifies RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void SplitDsl_MatchesGolden()
    {
        var actual = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDsl(SplitGrammar));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "parser.split.events.golden.dsl")));
        Assert.Equal(expected, actual);
    }

#pragma verifies RDPG-CONTRACT-001(1)
    [SnapshotGuardFact]
    public void DslSections_AreStable()
    {
        var decisions = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDslSection(PrattGrammar, ParserDslSectionKind.Decisions));
        var parsers = TestPipelineHelpers.Normalize(TestPipelineHelpers.GenerateParserDslSection(PrattGrammar, ParserDslSectionKind.Units));

        Assert.Contains("section Decisions", decisions);
        Assert.Contains("section Units", parsers);
    }
}
