using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Xunit;

namespace Rdpg.Core.Tests;

// What the emitter writes for the runtime contract: host node kinds, soft
// acceptance, and the shape of parse functions.
public sealed class RuntimeContractEmissionTests
{
    private const string Tokens = """
        @tokens
        {
          Special { EndOfInput: EndOfInput; Error: Error; }
          Main { Identifier: Identifier; ",": Comma; "[": LeftBracket; "]": RightBracket; "+": Plus; }
          Words @soft($Identifier) { "type": Type; }
        }
        """;

#pragma verifies RDPG-GRAMMAR-011(1), RDPG-CONTRACT-011(1)
    [Fact]
    public void HostNodeKindsFollowTheRulesKinds()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            Start @start = $Identifier ;
            @nodes { Lowered; AlsoLowered; }
            """);

        Assert.Contains("    Start = 0,\n    // Built by the host (@nodes); no rule produces them.\n    Lowered = 1,\n    AlsoLowered = 2,\n", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("Enter(NodeKind.Lowered)", csharp, StringComparison.Ordinal);
    }

#pragma verifies RDPG-GRAMMAR-011(2)
    [Theory]
    [InlineData("@nodes { Start; }")]
    [InlineData("@nodes { Twice; Twice; }")]
    public void AHostNodeKindMayNotRepeatANodeKind(string nodes)
    {
        var diagnostics = Analyze(Tokens + "Start @start = $Identifier ;\n" + nodes);

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "NODES_DUPLICATE");
    }

#pragma verifies RDPG-CONTRACT-012(1), RDPG-CONTRACT-012(2)
    [Fact]
    public void KindsWithSoftTokensAreTestedThroughTheRuntime()
    {
        // A trailing-separator list decides its exit on two tokens, and a guard
        // trial parse copies that decision; each names the soft tokens beside their base.
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            Start @start = ( Guarded | List ), $EndOfInput ;
            Guarded @guard { @try(List, "+") } = List, "+" ;
            List = "[", [ $Identifier, { ",", $Identifier }@loop, [ "," ] ], "]" ;
            """);

        Assert.DoesNotContain("== TokenKind.Identifier", csharp, StringComparison.Ordinal);
        var test = System.Text.RegularExpressions.Regex.Match(csharp, @"PeekKind\(0\) == TokenKind\.Comma && (IsAny_\d+)\(PeekKind\(1\)\)").Groups[1].Value;
        Assert.Equal(["Identifier", "Type"], TestPipelineHelpers.KindTestTokens(csharp, test).Order());
        Assert.Contains(
            "switch (GuardPeekAhead(pos, 1, limitPos))\n                {\n                    case TokenKind.Identifier:\n                    case TokenKind.Type:\n",
            csharp,
            StringComparison.Ordinal);
        Assert.Contains("new SoftToken((ushort)TokenKind.Type, (ushort)TokenKind.Identifier)", csharp, StringComparison.Ordinal);
    }

#pragma verifies RDPG-CONTRACT-009(7)
    [Fact]
    public void TheParserExposesItsTablesAndNoSpellingList()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + "Start @start = $Identifier ;");

        Assert.Contains("public static readonly ParserTables Tables = ContractV1.Tables(", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("TokenSpellings", csharp, StringComparison.Ordinal);
    }

#pragma verifies RDPG-CONTRACT-013(1), RDPG-CONTRACT-013(2), RDPG-CONTRACT-013(3)
    [Fact]
    public void ParseFunctionsReportStructureAndReturnNothing()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            Start @start = Sum, [ Tried ], $EndOfInput ;
            Tried @guard { @try(Sum, ",") } = Sum, "," ;
            Sum @op(Sum) @first($Identifier) = Atom ;

            @operators Sum
            {
              @level p10 { @left: "+"; }
            }

            Atom = $Identifier ;
            """);

        Assert.Contains("public void Parse_Start()\n    {\n        Enter(NodeKind.Start);", csharp, StringComparison.Ordinal);
        Assert.Contains("Exit(NodeKind.Start);\n    }", csharp, StringComparison.Ordinal);
        Assert.Contains("var mark = Mark();", csharp, StringComparison.Ordinal);
        Assert.Contains("EnterAt(mark, NodeKind.Sum);", csharp, StringComparison.Ordinal);
        Assert.Contains("using var guardScope = EnterGuard();", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("NodeId", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("Splice(", csharp, StringComparison.Ordinal);
        Assert.DoesNotContain("SpanOf(", csharp, StringComparison.Ordinal);
    }

    private static IReadOnlyList<Rdpg.Core.Diag.Diag> Analyze(string source)
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        var memory = source.AsMemory();
        var grammar = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diagnostics, interner).Parse();
        var model = new GrammarPipeline(interner, diagnostics).Lower(grammar);
        new AnalysisPipeline(interner, diagnostics).Analyze(model);
        return diagnostics.Items;
    }
}
