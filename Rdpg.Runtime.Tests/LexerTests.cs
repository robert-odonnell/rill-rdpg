using Rdpg.Runtime.Tests.Generated.TemplateParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

// lexer-runtime.ebnf: the generated TemplateLexer, run over text.
public sealed class LexerTests
{
#pragma proposes: StartInMode(mode, start) begins a fresh lexer in that mode at that offset
    [Fact]
    public void StartInModeScansFromAnAbsoluteOffsetWithTheSelectedRules()
    {
        var lexer = new TemplateLexer("before text ${x}".AsMemory());
        Assert.Throws<ArgumentOutOfRangeException>(() => lexer.StartInMode(ushort.MaxValue, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => lexer.StartInMode(0, -1));
        lexer.StartInMode(1, 7);
        var text = lexer.Next();
        Assert.Equal((TokenKind.TemplateText, 7, 5), ((TokenKind)text.Kind, text.Start, text.Length));
        Assert.Throws<InvalidOperationException>(() => lexer.StartInMode(1, 7));
        Assert.Equal(TokenKind.HoleStart, (TokenKind)lexer.Next().Kind);
    }

#pragma proposes: ResumeAfter(end, kind) goes on at end in the same mode, as if a token of that kind had been read
    [Fact]
    public void RescanPreservesTheEnclosingModeAndSetsThePreviousToken()
    {
        var lexer = new TemplateLexer("`x${ {a} /b/ }z`".AsMemory());
        Assert.Equal(TokenKind.TemplateStart, (TokenKind)lexer.Next().Kind);
        Assert.Equal(TokenKind.TemplateText, (TokenKind)lexer.Next().Kind);
        Assert.Equal(TokenKind.HoleStart, (TokenKind)lexer.Next().Kind);
        Assert.Equal(TokenKind.LeftBrace, (TokenKind)lexer.Next().Kind);
        lexer.ResumeAfter(7, (ushort)TokenKind.Word);
        Assert.Equal(TokenKind.RightBrace, (TokenKind)lexer.Next().Kind);
        lexer.ResumeAfter(lexer.Position, (ushort)TokenKind.Word);
        Assert.Equal(TokenKind.Slash, (TokenKind)lexer.Next().Kind);
        lexer.ResumeAfter(12, (ushort)TokenKind.Word);
        Assert.Equal(TokenKind.HoleEnd, (TokenKind)lexer.Next().Kind);
        Assert.Equal(TokenKind.TemplateText, (TokenKind)lexer.Next().Kind);
        Assert.Equal(TokenKind.TemplateEnd, (TokenKind)lexer.Next().Kind);
    }

#pragma proposes: ResumeAfter refuses an end before the position of the lexer or outside the text, and a kind the grammar does not have
    [Fact]
    public void RescanCannotRewindSkipPastTheSourceOrInventAKind()
    {
        var lexer = new TemplateLexer("x".AsMemory());
        lexer.Next();
        Assert.Throws<ArgumentOutOfRangeException>(() => lexer.ResumeAfter(0, (ushort)TokenKind.Word));
        Assert.Throws<ArgumentOutOfRangeException>(() => lexer.ResumeAfter(2, (ushort)TokenKind.Word));
        Assert.Throws<ArgumentOutOfRangeException>(() => lexer.ResumeAfter(1, ushort.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => lexer.ResumeAfter(1, (ushort)TokenKind.EndOfInput));
        lexer.Next();
        Assert.Throws<InvalidOperationException>(() => lexer.ResumeAfter(1, (ushort)TokenKind.Word));
    }

#pragma verifies RDPG-LEX-008(1), RDPG-LEX-016(5), RDPG-LEX-010(2)
    [Fact]
    public void AKeywordLookupGivesEveryWordSpellingItsOwnKind()
    {
        Assert.Equal(
            [TokenKind.Let, TokenKind.Mut, TokenKind.Word, TokenKind.If, TokenKind.True, TokenKind.Word, TokenKind.EndOfInput],
            Kinds("let mut count if true letter"));
    }

#pragma verifies RDPG-LEX-008(1)
    [Fact]
    public void AnAlternativeWithoutKeywordsNeverBecomesAKeyword()
    {
        Assert.Equal([TokenKind.Sigil, TokenKind.EndOfInput], Kinds("@let"));
    }

#pragma verifies RDPG-LEX-012(1)
    [Theory]
    [InlineData("1.x", "Number Dot Word")]
    [InlineData("1.5", "Number")]
    [InlineData("1..2", "Number DotDot Number")]
    [InlineData("a/=b", "Word SlashEqual Word")]
    public void TheLongestMatchWinsAndBacksOffToTheLastAcceptedLength(string text, string kinds)
    {
        Assert.Equal([.. Parse(kinds), TokenKind.EndOfInput], Kinds(text));
    }

#pragma verifies RDPG-LEX-012(2), RDPG-LEX-014(1), RDPG-LEX-014(2), RDPG-LEX-014(4)
    [Fact]
    public void ALooseRecoveryFormWinsOnlyOnMalformedText()
    {
        var wellFormed = Lex("12 3.5");
        Assert.All(wellFormed.Tokens[..2], token => Assert.Equal(0, token.Error));
        Assert.Empty(wellFormed.Errors);

        var malformed = Lex("12ab");
        var token = Assert.Single(malformed.Tokens[..^1]);
        Assert.Equal((TokenKind.Number, 0, 4), ((TokenKind)token.Kind, token.Start, token.Length));
        Assert.Equal(TemplateLexerError.MalformedNumber, (TemplateLexerError)token.Error);
        Assert.Equal(new LexError((ushort)TemplateLexerError.MalformedNumber, 0, 4), Assert.Single(malformed.Errors));
    }

#pragma verifies RDPG-LEX-010(1), RDPG-LEX-010(3)
    [Fact]
    public void TriviaIsSkippedBeforeAnyTokenRuleIsTried()
    {
        // After `=` a regular expression could match `/*x*/`; the comment is
        // skipped first.
        var (tokens, _) = Lex("= /*x*/abc");
        Assert.Equal([TokenKind.Equal, TokenKind.Word, TokenKind.EndOfInput], tokens.Select(token => (TokenKind)token.Kind));
        Assert.Equal((7, 3), (tokens[1].Start, tokens[1].Length));
        Assert.Equal([TokenKind.Equal, TokenKind.Regex, TokenKind.EndOfInput], Kinds("= /x*/ "));
    }

#pragma verifies RDPG-LEX-014(1), RDPG-LEX-014(4)
    [Fact]
    public void ATriviaErrorCoversTheTriviasText()
    {
        var (tokens, errors) = Lex("a /* open");
        Assert.Equal([TokenKind.Word, TokenKind.EndOfInput], tokens.Select(token => (TokenKind)token.Kind));
        Assert.Equal(new LexError((ushort)TemplateLexerError.UnterminatedComment, 2, 7), Assert.Single(errors));
    }

#pragma verifies RDPG-LEX-015(1)
    [Theory]
    [InlineData("a b", false)]
    [InlineData("a\nb", true)]
    [InlineData("a\r\nb", true)]
    [InlineData("a /* \u2028 */ b", true)]
    [InlineData("a // note\n b", true)]
    [InlineData("a\u3000b", false)]
    public void ALineBreakInTheTriviaBeforeATokenSetsItsFlag(string text, bool newline)
    {
        var (tokens, _) = Lex(text);
        Assert.False(tokens[0].NewlineBefore);
        Assert.Equal(TokenKind.Word, (TokenKind)tokens[1].Kind);
        Assert.Equal(newline, tokens[1].NewlineBefore);
    }

#pragma verifies RDPG-LEX-011(1), RDPG-LEX-011(2)
    [Theory]
    [InlineData("/ab/", "Regex")]
    [InlineData("x = /ab/", "Word Equal Regex")]
    [InlineData("x /ab/", "Word Slash Word Slash")]
    [InlineData("mut /ab/", "Mut Slash Word Slash")]
    [InlineData("x /* c */ /ab/", "Word Slash Word Slash")]
    [InlineData("(1) /ab/", "LeftParen Number RightParen Slash Word Slash")]
    public void AfterLooksAtTheLastTokenReturned(string text, string kinds)
    {
        Assert.Equal([.. Parse(kinds), TokenKind.EndOfInput], Kinds(text));
    }

#pragma verifies RDPG-LEX-011(1), RDPG-LEX-007(3)
    [Theory]
    [InlineData("a?.b", "Word QuestionDot Word")]
    [InlineData("a?.5", "Word Question Dot Number")]
    [InlineData("a?.", "Word QuestionDot")]
    public void AheadLooksAtTheCodeUnitAfterTheMatch(string text, string kinds)
    {
        Assert.Equal([.. Parse(kinds), TokenKind.EndOfInput], Kinds(text));
    }

#pragma verifies RDPG-LEX-011(1)
    [Fact]
    public void BofHoldsOnlyAtOffsetZero()
    {
        var (tokens, _) = Lex("#!/usr/bin/run\nlet");
        Assert.Equal([TokenKind.Let, TokenKind.EndOfInput], tokens.Select(token => (TokenKind)token.Kind));
        Assert.True(tokens[0].NewlineBefore);

        Assert.Equal([TokenKind.Error, TokenKind.Error, TokenKind.Word, TokenKind.EndOfInput], Kinds(" #!x"));
    }

#pragma verifies RDPG-LEX-009(1), RDPG-LEX-009(2), RDPG-LEX-005(2), RDPG-LEX-012(2)
    [Fact]
    public void AHoleEndsAtTheBraceThatClosesItAtDepthZero()
    {
        Assert.Equal(
            [
                TokenKind.TemplateStart, TokenKind.TemplateText, TokenKind.HoleStart,
                TokenKind.LeftBrace, TokenKind.Word, TokenKind.RightBrace, TokenKind.HoleEnd,
                TokenKind.TemplateText, TokenKind.TemplateEnd, TokenKind.EndOfInput,
            ],
            Kinds("`a${ {b} }c`"));
    }

#pragma verifies RDPG-LEX-009(1), RDPG-LEX-009(2)
    [Fact]
    public void TemplatesNestInsideHoles()
    {
        Assert.Equal(
            [
                TokenKind.TemplateStart, TokenKind.HoleStart,
                TokenKind.TemplateStart, TokenKind.TemplateText, TokenKind.TemplateEnd,
                TokenKind.HoleEnd, TokenKind.TemplateEnd, TokenKind.Word, TokenKind.EndOfInput,
            ],
            Kinds("`${`x`}` y"));
    }

#pragma verifies RDPG-LEX-002(1)
    [Theory]
    [InlineData("`a$b`", "a$b")]
    [InlineData("`$${x}`", "$")]
    [InlineData("`a{b}`", "a{b}")]
    public void TemplateTextIsADifferenceThatStopsBeforeAHole(string text, string first)
    {
        var (tokens, _) = Lex(text);
        Assert.Equal(TokenKind.TemplateText, (TokenKind)tokens[1].Kind);
        Assert.Equal(first, text.Substring(tokens[1].Start, tokens[1].Length));
    }

#pragma verifies RDPG-LEX-010(4), RDPG-LEX-005(3)
    [Fact]
    public void EndOfInputReportsEveryOpenFramesEofErrorOnce()
    {
        var lexer = new TemplateLexer("`a${`b".AsMemory());
        var buffer = lexer.Tokenize();
        Assert.Equal(TokenKind.EndOfInput, (TokenKind)buffer[buffer.Count - 1].Kind);
        Assert.Equal(
            [
                new LexError((ushort)TemplateLexerError.UnterminatedTemplate, 6, 0),
                new LexError((ushort)TemplateLexerError.UnterminatedTemplate, 6, 0),
            ],
            lexer.Errors);

        var again = lexer.Next();
        Assert.Equal((TokenKind.EndOfInput, 6, 0), ((TokenKind)again.Kind, again.Start, again.Length));
        Assert.Equal(2, lexer.Errors.Count);
    }

#pragma verifies RDPG-LEX-012(3), RDPG-LEX-017(2)
    [Theory]
    [InlineData("a # b", 2, 1)]
    [InlineData("a \U0001F600 b", 2, 2)]
    public void AnUnmatchedCodePointIsOneErrorToken(string text, int start, int length)
    {
        var (tokens, errors) = Lex(text);
        Assert.Equal([TokenKind.Word, TokenKind.Error, TokenKind.Word, TokenKind.EndOfInput], tokens.Select(token => (TokenKind)token.Kind));
        Assert.Equal((start, length, (ushort)TemplateLexerError.InvalidCharacter), (tokens[1].Start, tokens[1].Length, tokens[1].Error));
        Assert.Equal(new LexError(LexerTables.InvalidCharacter, start, length), Assert.Single(errors));
    }

#pragma verifies RDPG-LEX-012(3)
    [Fact]
    public void ALoneSurrogateIsOneErrorToken()
    {
        var (tokens, _) = Lex("a \uD800 b");
        Assert.Equal([TokenKind.Word, TokenKind.Error, TokenKind.Word, TokenKind.EndOfInput], tokens.Select(token => (TokenKind)token.Kind));
        Assert.Equal((2, 1), (tokens[1].Start, tokens[1].Length));
    }

#pragma verifies RDPG-LEX-003(2)
    [Fact]
    public void UnicodeCategoriesClassifyEachCodeUnit()
    {
        Assert.Equal([TokenKind.Word, TokenKind.Word, TokenKind.EndOfInput], Kinds("h\u00E9llo\u3000w\u00F6rld"));
        Assert.Equal([TokenKind.Error, TokenKind.EndOfInput], Kinds("\U00010400"));
    }

#pragma verifies RDPG-LEX-014(1), RDPG-LEX-002(1)
    [Fact]
    public void AnUnterminatedTextEndsBeforeTheLineBreak()
    {
        var (tokens, errors) = Lex("\"a\\\"b\" \"open\nx");
        Assert.Equal([TokenKind.Text, TokenKind.Text, TokenKind.Word, TokenKind.EndOfInput], tokens.Select(token => (TokenKind)token.Kind));
        Assert.Equal((0, 6, (ushort)0), (tokens[0].Start, tokens[0].Length, tokens[0].Error));
        Assert.Equal((7, 5), (tokens[1].Start, tokens[1].Length));
        Assert.Equal(new LexError((ushort)TemplateLexerError.UnterminatedText, 7, 5), Assert.Single(errors));
        Assert.True(tokens[2].NewlineBefore);
    }

#pragma verifies RDPG-LEX-017(1), RDPG-LEX-016(2)
    [Fact]
    public void TheGeneratedParserReadsWhatTheGeneratedLexerTokenizes()
    {
        var tokens = new TemplateLexer("let x = `${ {a} }` # 1".AsMemory()).Tokenize();
        var sink = new RecordingSink<TokenKind, NodeKind>();
        new TemplateParser(tokens, sink).Parse();

        Assert.Empty(sink.Problems);
        Assert.Equal(tokens.Count, sink.Consumed.Count);
    }

#pragma verifies RDPG-LEX-017(3)
    [Fact]
    public void NextAllocatesNothingForWellFormedText()
    {
        var text = string.Concat(Enumerable.Repeat("let x = `a${ {b} }c` /* note */ = 12.5 // end\n", 200));
        var warm = new TemplateLexer(text.AsMemory());
        while (warm.Next().Kind != (ushort)TokenKind.EndOfInput)
        {
        }

        var lexer = new TemplateLexer(text.AsMemory());
        var before = GC.GetAllocatedBytesForCurrentThread();
        var count = 0;
        while (lexer.Next().Kind != (ushort)TokenKind.EndOfInput)
            count++;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Empty(lexer.Errors);
        Assert.True(count > 2000);
        // Growing the frame stack is the only allocation, and it holds eight
        // frames before it grows.
        Assert.Equal(0, allocated);
    }

    private static TokenKind[] Parse(string kinds) =>
        [.. kinds.Split(' ').Select(Enum.Parse<TokenKind>)];

    private static TokenKind[] Kinds(string text) =>
        [.. Lex(text).Tokens.Select(token => (TokenKind)token.Kind)];

    private static (LexToken[] Tokens, IReadOnlyList<LexError> Errors) Lex(string text)
    {
        var lexer = new TemplateLexer(text.AsMemory());
        var buffer = lexer.Tokenize();
        var tokens = new LexToken[buffer.Count];
        for (var index = 0; index < tokens.Length; index++)
            tokens[index] = buffer[index];
        return (tokens, lexer.Errors);
    }
}
