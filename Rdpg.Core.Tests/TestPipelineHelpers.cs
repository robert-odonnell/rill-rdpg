using Rdpg.Core.Diag;
using Rdpg.Core.Emit;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Emit.CSharp;
using Rdpg.Planning.Emit;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Lexing;
using Rdpg.Planning.Plan;
using System.IO;
using Xunit;

namespace Rdpg.Core.Tests;

public static class TestPipelineHelpers
{
    // The program the source generator renders for a grammar, its @lexer block included.
    public static (GrammarModel GrammarModel, ParserPlan ParserPlan, EmitParserProgram Program, StringInterner Interner) BuildParserProgramFromGrammar(string grammar)
    {
        var (grammarProgram, analysis, lexer, interner) = ParseLowerAnalyzeAndLex(grammar);
        var parserPlan = new PlanBuilder(grammarProgram, analysis, interner, new DiagSink()).Build();
        var program = new EmitParserProgramBuilder(parserPlan, interner, lexer).Build();
        return (grammarProgram, parserPlan, program, interner);
    }

    public static (GrammarModel GrammarModel, AnalysisResult Analysis, StringInterner Interner) ParseLowerAndAnalyze(string source)
    {
        var (grammarProgram, analysis, _, interner) = ParseLowerAnalyzeAndLex(source);
        return (grammarProgram, analysis, interner);
    }

    public static (GrammarModel GrammarModel, AnalysisResult Analysis, EmitLexer? Lexer, StringInterner Interner) ParseLowerAnalyzeAndLex(string source)
    {
        var (grammarProgram, analysis, lexer, interner, diags) = RunFrontEnd(source);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        return (grammarProgram, analysis, lexer, interner);
    }

    // Every stage before planning, diagnostics returned rather than checked.
    public static (GrammarModel GrammarModel, AnalysisResult Analysis, EmitLexer? Lexer, StringInterner Interner, DiagSink Diags) RunFrontEnd(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer, diags);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var grammar = parser.Parse();
        var grammarProgram = new GrammarPipeline(interner, diags).Lower(grammar);
        var analysis = new AnalysisPipeline(interner, diags).Analyze(grammarProgram);
        var generatedLexer = new LexerBuilder(interner, diags).Build(grammar, grammarProgram);
        return (grammarProgram, analysis, generatedLexer, interner, diags);
    }

    public static string GenerateParserProgramCSharp(string grammar)
    {
        var (_, _, program, _) = BuildParserProgramFromGrammar(grammar);
        return GenerateParserProgramCSharp(program);
    }

    // A public GeneratedParser in the global namespace, which the goldens use.
    public static readonly CSharpEmitOptions ParserOnly = new() { Parser = new CSharpPartialType(null, "GeneratedParser", IsPublic: true) };

    public static string GenerateParserProgramCSharp(IEnumerable<EmitSection> program) =>
        CSharpCodeGenerator.Render(program, ParserOnly).Parser!;

    public static ParserDslProgram BuildParserDslProgram(string grammar)
    {
        var (_, _, program, _) = BuildParserProgramFromGrammar(grammar);
        return ParserDslProgram.Build(program);
    }

    public static string GenerateParserDsl(string grammar)
    {
        var dsl = BuildParserDslProgram(grammar);
        return ParserDslPrettyPrinter.Print(dsl);
    }

    public static string GenerateParserDslSection(string grammar, ParserDslSectionKind section)
    {
        var dsl = BuildParserDslProgram(grammar);
        return ParserDslPrettyPrinter.PrintSection(dsl, section);
    }

    public static (GrammarModel GrammarModel, StringInterner Interner) ParseAndLower(string source)
    {
        var (grammarProgram, _, interner) = ParseLowerAndAnalyze(source);
        return (grammarProgram, interner);
    }

    public static string Normalize(string value) => value.Replace("\r\n", "\n").Trim();

    // The tokens a generated kind test accepts, as its switch names them.
    internal static string[] KindTestTokens(string csharp, string name)
    {
        var body = System.Text.RegularExpressions.Regex.Match(
            csharp, @"private static bool " + name + @"\(TokenKind kind\)\s+\{\s+switch \(kind\)\s+\{\s+(?:case TokenKind\.(\w+):\s+)+return true;");
        Xunit.Assert.True(body.Success, name + " is not generated.");
        return [.. body.Groups[1].Captures.Select(capture => capture.Value)];
    }
}
