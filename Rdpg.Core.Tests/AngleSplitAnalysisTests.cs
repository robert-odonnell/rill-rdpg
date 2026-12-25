using Rdpg.Core.Ast;
using Rdpg.Core.Emit;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class SplitPolicyAnalysisTests
{
    private const string Grammar = """
        @tokens
        {
          Main
          {
            Identifier: Identifier;
            "<": LessThan;
            ">": GreaterThan;
            "=": Equal;
            ">>": RightShift;
            ">>>": RightShift3;
            ">=": GreaterThanOrEqual;
            ">>=": RightShiftAssign;
            "(": LeftParen;
            ")": RightParen;
          }
        }

        @split
        {
          angle: ">>" -> ">", ">";
          angle: ">>>" -> ">", ">", ">";
          angle: ">=" -> ">", "=";
          angle: ">>=" -> ">", ">", "=";
        }

        Expr @op(Expr) = Atom ;
        Start @start = Expr;

        @operators Expr
        {
          @level p95
          {
            @suffix: TypeArgsCall @virtual @guard @limit(64)
            {
              @split(angle, @any("<") && @try(TypeArgs, "("))
            };
          }
        }

        Atom = $Identifier ;
        TypeArgs = "<", $Identifier, ">" ;
        TypeArgsCall = TypeArgs, "(", ")" ;
        """;

#pragma verifies RDPG-ANALYSIS-009, RDPG-GRAMMAR-003(1), RDPG-GRAMMAR-004(1), RDPG-GRAMMAR-004(2)
    [SnapshotGuardFact]
    public void Analyze_DerivesSplitMappings_FromExplicitDeclarations()
    {
        var (grammarModel, analysis, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(Grammar);
        var mappings = analysis.SplitMappings
            .Select(mapping => Literal(grammarModel, interner, mapping.CompositeToken.Value))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        Assert.Contains(">>", mappings);
        Assert.Contains(">>>", mappings);
        Assert.Contains(">=", mappings);
        Assert.Contains(">>=", mappings);

        Assert.All(analysis.SplitMappings, mapping =>
        {
            Assert.Equal(mapping.Parts.Length, mapping.PartWidths.Length);
            Assert.All(mapping.PartWidths, width => Assert.Equal(1, width));
        });
    }

#pragma verifies RDPG-ANALYSIS-006(2)
    [SnapshotGuardFact]
    public void PlanAndEmit_PropagateSplitModes_AndScopeTheGuardOnly()
    {
        var (_, parserPlan, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(Grammar);
        Assert.NotEmpty(parserPlan.SplitModes);
        Assert.NotEmpty(parserPlan.SplitMappings);
        Assert.Single(parserPlan.PrattExprs.SelectMany(expr => expr.VirtualSuffixes));

        var emittedPolicy = Assert.Single(program.OfType<EmitSplitPoliciesTable>());
        Assert.NotEmpty(emittedPolicy.Modes);
        Assert.NotEmpty(emittedPolicy.Mappings);
        Assert.All(emittedPolicy.Mappings, mapping =>
            Assert.Equal(mapping.Parts.Count, mapping.PartWidths.Count));

        // The guard's split reads the lookahead; the suffix itself parses
        // under its backing rule's own split policy.
        var guardsTable = Assert.Single(program.OfType<EmitGuardsTable>());
        Assert.Contains(guardsTable.GuardNodes, node => node.Kind == EmitGuardNodeKind.Split);
        Assert.Single(program.OfType<EmitPrattTable>()
            .SelectMany(table => table.PrattSpecs)
            .SelectMany(spec => spec.VirtualSuffixes));
    }

#pragma verifies RDPG-ANALYSIS-009, RDPG-CONFORM-006(2)
    [SnapshotGuardFact]
    public void Analyze_DuplicateSplitDecl_ReportsDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                ">": Gt;
                ">>": Gt2;
              }
            }

            @split
            {
              angle: ">>" -> ">", ">";
              angle: ">>" -> ">", ">";
            }

            Start @start = ">";
            """;

        var diags = ParseAndAnalyze(source);
        Assert.Contains(diags.Items, d => d.Code == "SPLIT_DECL_DUP");
    }

#pragma verifies RDPG-ANALYSIS-009, RDPG-CONFORM-006(2)
    [SnapshotGuardFact]
    public void Analyze_SplitDeclArity_ReportsDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                ">": Gt;
                ">>": Gt2;
              }
            }

            @split
            {
              angle: ">>" -> ">";
            }

            Start @start = ">";
            """;

        var diags = ParseAndAnalyze(source);
        Assert.Contains(diags.Items, d => d.Code == "SPLIT_DECL_ARITY");
    }

#pragma verifies RDPG-ANALYSIS-009, RDPG-CONFORM-006(2)
    [SnapshotGuardFact]
    public void Analyze_SplitDeclThatDoesNotReconstructComposite_ReportsDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                ">": Gt;
                "=": Equal;
                ">>=": ShiftAssign;
              }
            }

            @split
            {
              angle: ">>=" -> ">", "=";
            }

            Start @start = ">";
            """;

        var diags = ParseAndAnalyze(source);
        Assert.Contains(diags.Items, d => d.Code == "SPLIT_DECL_TEXT");
    }

#pragma verifies RDPG-ANALYSIS-009, RDPG-CONFORM-006(2)
    [SnapshotGuardFact]
    public void Analyze_SplitDeclWithVariableWidthToken_ReportsDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Composite: Composite;
                Part: Part;
              }
            }

            @split
            {
              custom: $Composite -> $Part, $Part;
            }

            Start @start = $Part;
            """;

        var diags = ParseAndAnalyze(source);
        Assert.Contains(diags.Items, d => d.Code == "SPLIT_DECL_WIDTH");
    }

#pragma verifies RDPG-ANALYSIS-006(2)
    [SnapshotGuardFact]
    public void Analyze_VirtualSuffixWithMultipleSplitModes_IsAccepted()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Identifier: Identifier;
                "<": Lt;
                ">": Gt;
                ">>": Gt2;
              }
            }

            @split
            {
              angle: ">>" -> ">", ">";
              other: ">>" -> ">", ">";
            }

            Start @start = Expr;
            Expr @op(Expr) = Atom ;

            @operators Expr
            {
              @level p95
              {
                @suffix: TypeArgsCall @virtual @guard
                {
                  @split(angle, @any("<")) && @split(other, @any("<"))
                };
              }
            }

            Atom = $Identifier ;
            TypeArgsCall = ;
            """;

        var diags = ParseAndAnalyze(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
    }

    private static string Literal(GrammarModel grammarModel, StringInterner interner, int tokenId)
    {
        var token = grammarModel.Tokens[tokenId];
        var raw = token.Key switch
        {
            AstTokenStringKey stringKey => interner.Get(stringKey.Literal.TextId),
            _ => string.Empty
        };

        if (raw.Length >= 2 && raw[0] == raw[^1] && (raw[0] == '"' || raw[0] == '\''))
        {
            return raw[1..^1];
        }

        return raw;
    }

    private static DiagSink ParseAndAnalyze(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var stream = new TokenStream(lexer);
        var parser = new Parser(stream, memory, diags, interner);
        var grammar = parser.Parse();
        var grammarModel = new GrammarPipeline(interner, diags).Lower(grammar);
        _ = new AnalysisPipeline(interner, diags).Analyze(grammarModel);
        return diags;
    }
}
