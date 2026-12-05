using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GuardAtomValidationTests
{
    // spec: RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
    [SnapshotGuardFact]
    public void AnyPatternArg_IsRejected()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                A: A;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @suffix 10: Call @virtual @guard { @any(%Pat) };
              Call = $Plus;
              Pat @pattern = ;
              Atom @atom = ;
            }
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

    // spec: RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
    [SnapshotGuardFact]
    public void SequencePatternArg_IsRejected()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                A: A;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @suffix 10: Call @virtual @guard { @sequence(Pat) };
              Call = $Plus;
              Pat @pattern = ;
              Atom @atom = ;
            }
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

    // spec: RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
    [SnapshotGuardFact]
    public void TryPatternArg_IsAllowed()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                A: A;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @suffix 10: Call @virtual @guard { @try(%Pat, $A) };
              Call = $Plus;
              Pat @pattern = ;
              Atom @atom = ;
            }
            """;

        var diags = ParseAndLower(source);

        Assert.DoesNotContain(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

    // spec: RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
    [SnapshotGuardFact]
    public void AnyAndSequenceTokenArgs_AreAllowed()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                A: A;
                B: B;
                "b": B;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @suffix 10: Call @virtual @guard { @any($A, "b") && @sequence($A, $B) };
              Call = $Plus;
              Atom @atom = ;
            }
            """;

        var diags = ParseAndLower(source);

        Assert.DoesNotContain(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

    // spec: RDPG-ANALYSIS-006(2)
    [SnapshotGuardFact]
    public void GuardOnANonVirtualOperator_ReportsDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                A: A;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @left 10: $Plus @guard { @any($A) };
              Atom @atom = $A;
            }
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "OP_GUARD_NOT_VIRTUAL");
    }

    // spec: RDPG-CONFORM-006(2)
    [SnapshotGuardFact]
    public void SplitWrapper_WithUnknownMode_ReportsDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                Lt: Lt;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @suffix 10: Call @virtual @guard { @split(unknown, @any($Lt)) };
              Call = $Plus;
              Atom @atom = ;
            }
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "SPLIT_MODE_UNK");
    }

    private static DiagSink ParseAndLower(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var grammar = parser.Parse();
        var grammarProgram = new GrammarPipeline(interner, diags).Lower(grammar);
        _ = new AnalysisPipeline(interner, diags).Analyze(grammarProgram);
        return diags;
    }
}
