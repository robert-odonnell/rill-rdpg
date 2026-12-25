using System.Threading.Tasks;
using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GrammarClauseConformanceTests
{
#pragma verifies RDPG-GRAMMAR-001(1)
    [Fact]
    public void LexerProducesTheFiveTokenShapes()
    {
        var lexer = Lex("42 'text' name ;");
        Assert.Equal(42, Assert.IsType<NumberToken>(lexer.Next()).Value);
        Assert.IsType<StringToken>(lexer.Next());
        Assert.IsType<IdentifierToken>(lexer.Next());
        Assert.IsType<SymbolToken>(lexer.Next());
        Assert.IsType<EndOfFileToken>(lexer.Next());
    }

#pragma verifies RDPG-GRAMMAR-001(2), RDPG-GRAMMAR-005(3)
    [Theory]
    [InlineData("$")]
    [InlineData("#")]
    [InlineData("%")]
    [InlineData("@")]
    public void SigilsRequireANameAndKeepTheIdentifierTokenKind(string sigil)
    {
        var interner = new StringInterner();
        var token = Assert.IsType<IdentifierToken>(new Lexer((sigil + "name").AsMemory(), interner).Next());
        Assert.Equal(sigil + "name", interner.Get(token.TextId));
        Assert.Equal("LEX", Assert.Throws<DiagRecoveryException>(() => Lex(sigil).Next()).Code);
    }

#pragma verifies RDPG-GRAMMAR-001(3)
    [Theory]
    [InlineData("->")]
    [InlineData("-")]
    [InlineData("&&")]
    [InlineData("|")]
    [InlineData("||")]
    [InlineData("..")]
    [InlineData("~")]
    public void OperatorSpellingsRemainWholeTokens(string spelling)
    {
        var interner = new StringInterner();
        var lexer = new Lexer(spelling.AsMemory(), interner);
        var token = Assert.IsType<SymbolToken>(lexer.Next());
        Assert.Equal(spelling, interner.Get(token.TextId));
        Assert.IsType<EndOfFileToken>(lexer.Next());
    }

#pragma verifies RDPG-GRAMMAR-001(3)
    [Theory]
    [InlineData(".")]
    [InlineData("&")]
    public void PartialTwoCharacterOperatorsReportLexicalErrors(string text)
    {
        Assert.Equal("LEX", Assert.Throws<DiagRecoveryException>(() => Lex(text).Next()).Code);
    }

#pragma verifies RDPG-GRAMMAR-002(1), RDPG-GRAMMAR-002(2)
    [Theory]
    [InlineData("\u2003\u00a0\t\r\n")]
    [InlineData("// comment\n")]
    [InlineData("/* comment */")]
    [InlineData("/* unterminated")]
    public void TriviaIncludingAnUnterminatedBlockCommentReachesEofWithoutError(string text)
    {
        Assert.IsType<EndOfFileToken>(Lex(text).Next());
    }

#pragma verifies RDPG-GRAMMAR-002(2)
    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("\"escape\\")]
    [InlineData("\"\\q\"")]
    [InlineData("\"\\u{110000}\"")]
    [InlineData("\"\\u{}\"")]
    [InlineData("\"\\u0041\"")]
    public void UnterminatedStringsUseTheLexicalDiagnosticChannel(string text)
    {
        Assert.Equal("LEX", Assert.Throws<DiagRecoveryException>(() => Lex(text).Next()).Code);
    }

#pragma verifies RDPG-GRAMMAR-002(4)
    [Theory]
    [InlineData("'\\\\'", "\\")]
    [InlineData("\"\\'\\\"\"", "'\"")]
    [InlineData("'\\n\\r\\t\\f\\v\\0'", "\n\r\t\f\v\0")]
    [InlineData("'\\u{41}\\u{2028}'", "A\u2028")]
    [InlineData("'\\u{1F600}'", "\U0001F600")]
    public void AStringDenotesItsDecodedText(string source, string decoded)
    {
        var interner = new StringInterner();
        var token = Assert.IsType<StringToken>(new Lexer(source.AsMemory(), interner).Next());
        Assert.Equal("\"" + decoded + "\"", interner.Get(token.TextId));
    }

#pragma verifies RDPG-GRAMMAR-002(4)
    [Fact]
    public void SingleAndDoubleQuotedStringsWithOneTextAreOneString()
    {
        var interner = new StringInterner();
        var single = Assert.IsType<StringToken>(new Lexer("'+'".AsMemory(), interner).Next());
        var both = Assert.IsType<StringToken>(new Lexer("\"+\"".AsMemory(), interner).Next());
        Assert.Equal(single.TextId, both.TextId);
    }

#pragma verifies RDPG-GRAMMAR-002(3)
    [Fact]
    public void DecimalNumbersHaveNoSignAndOverflowIsALexicalError()
    {
        Assert.Equal(int.MaxValue, Assert.IsType<NumberToken>(Lex("2147483647").Next()).Value);
        Assert.Equal("LEX", Assert.Throws<DiagRecoveryException>(() => Lex("2147483648").Next()).Code);
        var signed = Lex("-1");
        Assert.IsType<SymbolToken>(signed.Next());
        Assert.Equal(1, Assert.IsType<NumberToken>(signed.Next()).Value);
    }

#pragma verifies RDPG-GRAMMAR-002(5)
    [Fact]
    public void ALexicalErrorIsReportedAtItsTextAndTheParseGoesOn()
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        const string source = "@tokens { Main { X: X; } } . S @start = $X ; @";
        var grammar = new Parser(new TokenStream(new Lexer(source.AsMemory(), interner), diagnostics), source.AsMemory(), diagnostics, interner).Parse();

        var errors = diagnostics.Items.Where(d => d.Code == "LEX").Select(d => source.Substring(d.Span.Start, d.Span.Length));
        Assert.Equal([".", "@"], errors);
        Assert.Equal(2, grammar.Blocks.Count);
        Assert.Throws<DiagRecoveryException>(() => new TokenStream(Lex(".")).Next());
    }

#pragma verifies RDPG-GRAMMAR-003(2)
    [Fact]
    public void UnknownTopLevelInputRecoversAtTheFollowingBlock()
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        const string source = "} Good = ;";
        var parser = new Parser(new TokenStream(new Lexer(source.AsMemory(), interner)), source.AsMemory(), diagnostics, interner);
        var grammar = parser.Parse();
        Assert.Contains(diagnostics.Items, d => d.Code == "PARSE");
        var rule = Assert.IsType<AstRuleDecl>(Assert.Single(grammar.Blocks));
        Assert.Equal("Good", interner.Get(rule.Name.TextId));
    }

#pragma verifies RDPG-GRAMMAR-009(3), RDPG-GRAMMAR-009(4)
    [Fact]
    public void DefaultErrorAndWarningCapsAreIndependentAndAbortWhenExceeded()
    {
        var diagnostics = new DiagSink();
        for (var i = 0; i < 255; i++)
        {
            Assert.True(diagnostics.Error(SourceSpan.Empty, "PARSE", "error"));
            Assert.True(diagnostics.Warn(SourceSpan.Empty, "WARN", "warning"));
        }
        Assert.Equal(510, diagnostics.Items.Count);
        Assert.Throws<DiagException>(() => diagnostics.Error(SourceSpan.Empty, "PARSE", "overflow"));
        Assert.Throws<DiagException>(() => diagnostics.Warn(SourceSpan.Empty, "WARN", "overflow"));
        Assert.Equal(510, diagnostics.Items.Count);
    }

#pragma verifies RDPG-GRAMMAR-009(5)
    [Fact]
    public void NonThrowingDiagnosticCapsSignalRecoveryToStop()
    {
        var diagnostics = new DiagSink(errorLimit: 1, warningLimit: 1, throwOnLimit: false);
        Assert.True(diagnostics.Error(SourceSpan.Empty, "PARSE", "first"));
        Assert.False(diagnostics.Error(SourceSpan.Empty, "PARSE", "second"));
        Assert.True(diagnostics.Warn(SourceSpan.Empty, "WARN", "first"));
        Assert.False(diagnostics.Warn(SourceSpan.Empty, "WARN", "second"));
        Assert.Equal(2, diagnostics.Items.Count);
    }

    // Each block loop meets an error after the cap; the parse must still end.
#pragma verifies RDPG-GRAMMAR-009(5)
    [Theory]
    [InlineData("1 2 3 ")]
    [InlineData("@tokens { 1 2 }")]
    [InlineData("@tokens { Main { 1: A; 2: B; } }")]
    [InlineData("@split { 1; 2; }")]
    [InlineData("A = ( ; B = ( ;")]
    [InlineData("@operators E { @level a { @left x; @left y; } }")]
    public async Task ParsingEndsAfterTheNonThrowingCap(string source)
    {
        var diagnostics = new DiagSink(errorLimit: 0, throwOnLimit: false);
        var interner = new StringInterner();
        var text = source.AsMemory();
        var parse = Task.Run(() => new Parser(new TokenStream(new Lexer(text, interner), diagnostics), text, diagnostics, interner).Parse());

        await parse.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(diagnostics.Items);
    }

    private static Lexer Lex(string source) => new(source.AsMemory(), new StringInterner());
}
