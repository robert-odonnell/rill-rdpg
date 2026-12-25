using System.Reflection;
using Rdpg.Runtime;

namespace Rdpg.SourceGenerator.Tests;

// What the generator adds to a compilation whose targets and grammar are
// right (RDPG-SOURCEGEN-001 to 004).
public sealed class GenerationTests
{
    private static readonly (string, string) Grammar = (GeneratorHarness.TinyGrammarPath, GeneratorHarness.TinyGrammar);

    // The roadmap's own bootstrap: classes named Lexer and Parser, as the
    // runtime's base classes are.
    private const string Bootstrap = """
        using System;
        using Rdpg.Runtime;

        namespace Acme.Compiler;

        [RdpgLexer]
        public partial class Lexer
        {
        }

        [RdpgParser]
        public partial class Parser
        {
        }

        public static class Runner
        {
            public static string Run(string text)
            {
                var lexer = new Lexer(text.AsMemory());
                var tokens = lexer.Tokenize();
                var sink = new CountingSink();
                new Parser(tokens, sink).Parse();
                return $"{tokens.Count} tokens, {sink.Nodes} nodes, {sink.Problems} problems";
            }
        }

        public sealed class CountingSink : IParseSink
        {
            public int Nodes;
            public int Problems;
            public void StartNode(ushort kind, int start) => Nodes++;
            public void StartNodeAt(int firstChild, ushort kind, int start) => Nodes++;
            public void FinishNode(int endOffset) { }
            public void Token(in TokenEvent token) { }
            public void Skipped(in TokenEvent token, int run, SkipKind kind) { }
            public void Missing(MissingKind kind, ushort[] expected, int position) { }
            public void Problem(in ParseProblem problem) => Problems++;
        }
        """;

#pragma verifies RDPG-SOURCEGEN-004(1), RDPG-CONTRACT-010(6)
    [Fact]
    public void ALexerAndParserNamedLikeTheRuntimesClassesCompileAndRun()
    {
        var assembly = GeneratorHarness.CompileAndLoad(Bootstrap, Grammar);

        Assert.Equal("6 tokens, 6 nodes, 0 problems", Run(assembly, "print 1 + 2;"));
        Assert.EndsWith("1 problems", Run(assembly, "print 1 +;"), StringComparison.Ordinal);
    }

    // The parser's API is Parse() and the grammar's own rules: Atom is local
    // to Expr's operator table, and the rules rdpg makes are its own.
#pragma verifies RDPG-CONTRACT-010(7)
    [Fact]
    public void TheParsersApiIsParseAndTheGrammarsOwnRules()
    {
        var parser = GeneratorHarness.CompileAndLoad(Bootstrap, Grammar).GetType("Acme.Compiler.Parser")!;

        var api = parser.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal);
        // Every rule is a grammar rule, the operand of an operator entry included.
        Assert.Equal(["Parse", "Parse_Atom", "Parse_Expr", "Parse_Let", "Parse_Print", "Parse_Program", "Parse_Statement"], api);
    }

#pragma verifies RDPG-CONTRACT-010(7)
    [Fact]
    public void AGrammarWithoutAStartRuleHasNoParse()
    {
        var run = GeneratorHarness.Run(
            "[Rdpg.Runtime.RdpgParser] partial class P { }",
            ("/project/NoStart.ebnf", GeneratorHarness.TinyGrammar.Replace("Program @start =", "Program =", StringComparison.Ordinal)));

        Assert.Empty(run.CompileErrors);
        var parser = run.Output.GetTypeByMetadataName("P")!;
        Assert.Empty(parser.GetMembers("Parse"));
        Assert.NotEmpty(parser.GetMembers("Parse_Program"));
    }

#pragma verifies RDPG-SOURCEGEN-004(1), RDPG-CONTRACT-010(1)
    [Fact]
    public void EachTargetGetsOneFileNamedForIt()
    {
        var run = GeneratorHarness.Run(Bootstrap, Grammar);

        Assert.Equal(["Acme.Compiler.Parser.Rdpg.g.cs", "Acme.Compiler.Lexer.Rdpg.g.cs"], run.HintNames);
        Assert.Contains("partial class Parser : global::Rdpg.Runtime.Parser<TokenKind, NodeKind>", run.Source("Acme.Compiler.Parser.Rdpg.g.cs"), StringComparison.Ordinal);
        Assert.Contains("partial class Lexer : global::Rdpg.Runtime.Lexer", run.Source("Acme.Compiler.Lexer.Rdpg.g.cs"), StringComparison.Ordinal);
    }

#pragma verifies RDPG-SOURCEGEN-002(3), RDPG-CONTRACT-010(1)
    [Theory]
    [InlineData("public", "public")]
    [InlineData("internal", "internal")]
    [InlineData("", "internal")]
    public void TheEnumsTakeTheTargetsAccessibility(string declared, string generated)
    {
        var run = GeneratorHarness.Run($$"""
            [Rdpg.Runtime.RdpgParser] {{declared}} sealed partial class TinyParser { }
            [Rdpg.Runtime.RdpgLexer] {{declared}} sealed partial class TinyLexer { }
            """, Grammar);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompileErrors);
        Assert.Contains($"{generated} enum TokenKind : ushort", run.Source("TinyParser.Rdpg.g.cs"), StringComparison.Ordinal);
        Assert.Contains($"{generated} enum NodeKind : ushort", run.Source("TinyParser.Rdpg.g.cs"), StringComparison.Ordinal);
        Assert.Contains($"{generated} enum TinyLexerError : ushort", run.Source("TinyLexer.Rdpg.g.cs"), StringComparison.Ordinal);
    }

#pragma verifies RDPG-SOURCEGEN-004(1), RDPG-CONTRACT-010(5)
    [Fact]
    public void AParserNeedsNoLexerAndALexerNeedsNoParser()
    {
        var parserOnly = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser] partial class P { }", Grammar);
        Assert.Equal(["P.Rdpg.g.cs"], parserOnly.HintNames);
        Assert.Empty(parserOnly.CompileErrors);

        var lexerOnly = GeneratorHarness.Run("[Rdpg.Runtime.RdpgLexer] partial class L { }", Grammar);
        Assert.Equal(["L.Rdpg.g.cs"], lexerOnly.HintNames);
        Assert.Contains("enum TokenKind : ushort", lexerOnly.Source("L.Rdpg.g.cs"), StringComparison.Ordinal);
        Assert.Empty(lexerOnly.CompileErrors);
    }

#pragma verifies RDPG-SOURCEGEN-003(3), RDPG-CONTRACT-010(2)
    [Fact]
    public void TheHeaderNamesTheGrammarFileWithoutItsDirectory()
    {
        var run = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser] partial class P { }", Grammar);

        var lines = run.Source("P.Rdpg.g.cs").Split('\n');
        Assert.Equal("// <auto-generated />", lines[0]);
        Assert.Equal("// Generated by rdpg from TinyLanguage.ebnf. Do not edit by hand.", lines[1]);
        Assert.Equal("// Runtime contract: Rdpg.Runtime.ContractV1", lines[2]);
    }

#pragma verifies RDPG-SOURCEGEN-004(3)
    [Fact]
    public void TheOrderOfTreesAndFilesDoesNotChangeTheOutput()
    {
        (string, string) parser = ("/project/P.cs", "[Rdpg.Runtime.RdpgParser] partial class P { }");
        (string, string) lexer = ("/project/L.cs", "[Rdpg.Runtime.RdpgLexer] partial class L { }");
        (string, string) other = ("/project/notes.txt", "not a grammar");

        var first = GeneratorHarness.Run([parser, lexer], [Grammar, other]);
        var second = GeneratorHarness.Run([lexer, parser], [other, Grammar]);

        Assert.Equal(first.Source("P.Rdpg.g.cs"), second.Source("P.Rdpg.g.cs"));
        Assert.Equal(first.Source("L.Rdpg.g.cs"), second.Source("L.Rdpg.g.cs"));
    }

#pragma verifies RDPG-SOURCEGEN-001(1)
    [Theory]
    [InlineData(typeof(RdpgParserAttribute))]
    [InlineData(typeof(RdpgLexerAttribute))]
    public void TheAttributesTakeNothingAndMarkOneClassOnce(Type attribute)
    {
        Assert.Equal("Rdpg.Runtime", attribute.Namespace);
        var usage = attribute.GetCustomAttribute<AttributeUsageAttribute>()!;
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
        Assert.All(attribute.GetConstructors(), constructor => Assert.Empty(constructor.GetParameters()));
        Assert.Empty(attribute.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
    }

    // The example project gets its lexer and parser from an ordinary MSBuild
    // build, with the generator as an analyzer reference.
#pragma verifies RDPG-SOURCEGEN-004(1)
    [Fact]
    public void TheExampleBuiltByMSBuildParses()
    {
        var tree = TinyLanguage.SyntaxTree.Print("print -x * 2;");

        Assert.Equal(
            """
            Program
              Statement
                Print
                  Print 'print'
                  Expr
                    Expr
                      Minus '-'
                      Atom
                        Name 'x'
                    Star '*'
                    Atom
                      Number '2'
                  Semicolon ';'

            """.ReplaceLineEndings("\n"),
            tree.ReplaceLineEndings("\n"));
    }

    // The items of a list are beside each other. A trial parse goes round it as the parser does, however long it is, and does
    // not go one deeper for each item.
    // spec: RDPG-ANALYSIS-016(1), RDPG-CONTRACT-013(3)
    [Fact]
    public void ATrialParseOfALongListIsNoDeeperThanOfAShortOne()
    {
        var assembly = GeneratorHarness.CompileAndLoad(Bootstrap, (GeneratorHarness.TinyGrammarPath, """
            @tokens
            {
              Special { EndOfInput: EndOfInput; Error: Error; }
              Literal { Name: Name; }
              Marks { ",": Comma; ".": Dot; ";": Semicolon; "!": Bang; }
            }
            Program @start = ( Loud | Quiet ), $EndOfInput ;
            Loud @guard @limit(100000) { @try(Names, "!") } = Names, "!" ;
            Quiet = Names, ";" ;
            Names = Dotted, { ",", Dotted }@loop ;
            Dotted = $Name, { ".", $Name }@loop ;
            @lexer
            {
              @class Letter = 'a'..'z' ;
              @class Space = ' ' ;
              @mode Default
              {
                @trivia { Blank = Space, { Space } ; }
                $Name = Letter, { Letter } ;
                @spellings Marks ;
              }
            }
            """));
        foreach (var end in new[] { "!", ";" })
        {
            Assert.EndsWith(" 0 problems", Run(assembly, string.Join(", ", Enumerable.Repeat("a", 2000)) + end), StringComparison.Ordinal);
            Assert.EndsWith(" 0 problems", Run(assembly, string.Join('.', Enumerable.Repeat("a", 2000)) + end), StringComparison.Ordinal);
        }
    }

    private static string Run(Assembly assembly, string text) =>
        (string)assembly.GetType("Acme.Compiler.Runner")!.GetMethod("Run")!.Invoke(null, [text])!;
}
