using System.IO;
using Rdpg.Emit.CSharp;
using Xunit;

namespace Rdpg.Core.Tests;

// Generated code completes the consumer's partial classes, one file each
// (RDPG-CONTRACT-010(5), (6)).
public sealed class PartialEmissionTests
{
    private static readonly string Grammar = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "lexer-runtime.ebnf"));

#pragma verifies RDPG-CONTRACT-010(5), RDPG-CONTRACT-006(2)
    [Fact]
    public void EachEnumGoesWithItsClassAndTakesItsAccessibility()
    {
        var files = Render(new CSharpPartialType("Acme.Parsing", "Parser", IsPublic: true), new CSharpPartialType("Acme.Lexing", "Lexer", IsPublic: false));

        var parser = files.Parser!;
        Assert.Contains("namespace Acme.Parsing;", parser, StringComparison.Ordinal);
        Assert.Contains("public enum TokenKind : ushort", parser, StringComparison.Ordinal);
        Assert.Contains("public enum NodeKind : ushort", parser, StringComparison.Ordinal);
        Assert.DoesNotContain("LexerError", parser, StringComparison.Ordinal);

        var lexer = files.Lexer!;
        Assert.Contains("namespace Acme.Lexing;", lexer, StringComparison.Ordinal);
        Assert.Contains("internal enum LexerError : ushort", lexer, StringComparison.Ordinal);
        Assert.DoesNotContain("enum TokenKind", lexer, StringComparison.Ordinal);
        Assert.Contains("(int)global::Acme.Parsing.TokenKind.", lexer, StringComparison.Ordinal);
    }

#pragma verifies RDPG-CONTRACT-010(5)
    [Fact]
    public void ALexerWithoutAParserDeclaresTheTokenEnum()
    {
        var files = Render(null, new CSharpPartialType(null, "WordLexer", IsPublic: true));

        Assert.Null(files.Parser);
        Assert.Contains("public enum TokenKind : ushort", files.Lexer!, StringComparison.Ordinal);
        Assert.DoesNotContain("enum NodeKind", files.Lexer!, StringComparison.Ordinal);
        Assert.DoesNotContain("global::TokenKind", files.Lexer!, StringComparison.Ordinal);
    }

#pragma verifies RDPG-CONTRACT-010(6)
    [Fact]
    public void APartDeclaresNoModifiersAndQualifiesItsBase()
    {
        var files = Render(new CSharpPartialType(null, "Parser", IsPublic: false), new CSharpPartialType(null, "Lexer", IsPublic: false));

        Assert.Contains("\npartial class Parser : global::Rdpg.Runtime.Parser<TokenKind, NodeKind>\n", files.Parser!, StringComparison.Ordinal);
        Assert.Contains("\npartial class Lexer : global::Rdpg.Runtime.Lexer\n", files.Lexer!, StringComparison.Ordinal);
        Assert.DoesNotContain("sealed", files.Parser!, StringComparison.Ordinal);
        Assert.DoesNotContain("sealed", files.Lexer!, StringComparison.Ordinal);
    }

#pragma verifies RDPG-LEX-016(1)
    [Fact]
    public void ALexerNeedsALexerBlock()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar("@tokens { Main { A: A; } } Start @start = $A;");
        var options = new CSharpEmitOptions { Lexer = new CSharpPartialType(null, "Lexer", IsPublic: true) };

        Assert.Throws<InvalidOperationException>(() => CSharpCodeGenerator.Render(program, options));
    }

    private static CSharpGeneratedFiles Render(CSharpPartialType? parser, CSharpPartialType? lexer)
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(Grammar);
        return CSharpCodeGenerator.Render(program, new CSharpEmitOptions { Parser = parser, Lexer = lexer });
    }
}
