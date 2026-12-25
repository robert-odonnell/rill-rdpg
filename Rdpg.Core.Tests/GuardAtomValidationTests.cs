using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GuardAtomValidationTests
{
#pragma verifies RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @suffix: Call @virtual @guard { @any(%Pat) }; }
            }

            Call = $Plus;
            Pat @pattern = ;
            Atom = ;
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

#pragma verifies RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @suffix: Call @virtual @guard { @sequence(Pat) }; }
            }

            Call = $Plus;
            Pat @pattern = ;
            Atom = ;
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

#pragma verifies RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @suffix: Call @virtual @guard { @try(%Pat, $A) }; }
            }

            Call = $Plus;
            Pat @pattern = ;
            Atom = ;
            """;

        var diags = ParseAndLower(source);

        Assert.DoesNotContain(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

#pragma verifies RDPG-CONFORM-006(1), RDPG-GRAMMAR-005(1)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @suffix: Call @virtual @guard { @any($A, "b") && @sequence($A, $B) }; }
            }

            Call = $Plus;
            Atom = ;
            """;

        var diags = ParseAndLower(source);

        Assert.DoesNotContain(diags.Items, d => d.Code == "GUARD_ARG_KIND");
    }

#pragma verifies RDPG-ANALYSIS-006(2)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @left: $Plus @guard { @any($A) }; }
            }

            Atom = $A;
            """;

        var diags = ParseAndLower(source);
        Assert.Contains(diags.Items, d => d.Code == "OP_GUARD_NOT_VIRTUAL");
    }

#pragma verifies RDPG-CONFORM-006(2)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @suffix: Call @virtual @guard { @split(unknown, @any($Lt)) }; }
            }

            Call = $Plus;
            Atom = ;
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
