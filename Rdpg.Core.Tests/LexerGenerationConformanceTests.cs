using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Emit;
using Rdpg.Emit.CSharp;
using Xunit;

namespace Rdpg.Core.Tests;

// The @lexer block and what the generator makes of it (RDPG-LEX), short of
// running the generated class, which Rdpg.Runtime.Tests does.
public sealed class LexerGenerationConformanceTests
{
    private const string Tokens = """
        @tokens
        {
          Special { EndOfInput: EndOfInput; Error: Error; }
          Literal { Word: Word; Number: Number; }
          Keyword { "let": Let; }
          Punctuation { "+": Plus; "++": PlusPlus; "{": LeftBrace; "}": RightBrace; }
        }
        Program @start = { $Word | $Number | "let" | "+" | "++" | "{" | "}" | $Error }, $EndOfInput ;

        """;

    private const string Classes = """
          @class Letter = 'a'..'z' | 'A'..'Z' ;
          @class Digit = '0'..'9' ;
        """;

    private const string DefaultMode = """
          @mode Default
          {
            @trivia { Blank = ' ', { ' ' } ; }
            $Word @keywords = Letter, { Letter } ;
            $Number = Digit, { Digit } ;
            @spellings Punctuation ;
          }
        """;

    private static readonly string Valid = Tokens + "@lexer\n{\n" + Classes + DefaultMode + "}\n";

#pragma verifies RDPG-LEX-001(1), RDPG-GRAMMAR-003(1)
    [Fact]
    public void AGrammarHasAtMostOneLexerBlock()
    {
        Assert.Contains("LEX_BLOCK_DUPLICATE", Codes(Valid + "@lexer { @mode Other { $Word = 'x' ; } }"));
        Assert.Empty(Codes(Valid));
    }

#pragma verifies RDPG-LEX-001(2), RDPG-LEX-001(3)
    [Fact]
    public void ALexerBlockDeclaresAtLeastOneMode()
    {
        Assert.Contains("LEX_NO_MODE", Codes(Tokens + "@lexer { @class A = 'a' ; }"));
    }

#pragma verifies RDPG-LEX-001(4)
    [Theory]
    [InlineData("@class Letter = 'x' ;")]
    [InlineData("@fragment Any = 'x' ;")]
    [InlineData("@fragment Default = 'x' ;")]
    [InlineData("@newline ' ' ; @newline ' ' ;")]
    public void NamesAreDeclaredOnce(string extra)
    {
        Assert.Contains("LEX_DUPLICATE_NAME", Codes(Lexer(extra)));
    }

#pragma verifies RDPG-LEX-001(4)
    [Theory]
    [InlineData("$Word = Nope ;")]
    [InlineData("$Word = 'x' @push(Nope) ;")]
    [InlineData("$Word = 'x' @after(Nope) ;")]
    [InlineData("$Word = Default ;")]
    public void AReferenceNamesADeclaration(string rule)
    {
        Assert.Contains("LEX_UNKNOWN_NAME", Codes(Lexer("", rule)));
    }

#pragma verifies RDPG-LEX-001(5), RDPG-LEX-006(1), RDPG-LEX-004(1)
    [Theory]
    [InlineData("$Nope = 'x' ;")]
    [InlineData("\"-\" = 'x' ;")]
    public void ARuleProducesOnlyADeclaredKind(string rule)
    {
        Assert.Contains("LEX_UNKNOWN_TOKEN", Codes(Lexer("", rule)));
        Assert.Contains("LEX_UNKNOWN_TOKEN", Codes(Lexer("@tokenset Ends = $Word, $Nope ;", "$Word = 'x' @after(Ends) ;")));
    }

#pragma verifies RDPG-LEX-002(2)
    [Fact]
    public void SequenceBindsTighterThanDifferenceAndDifferenceTighterThanAlternation()
    {
        var parser = Parse("@lexer { @fragment F = ~'a', 'b' - 'c' - 'd' | 'e' ; @mode M { $Word = F ; } }");
        var block = Assert.IsType<AstLexerBlock>(Assert.Single(parser.Blocks));
        var fragment = Assert.IsType<AstLexClassDecl>(block.Decls[0]);
        var alternation = Assert.IsType<AstLexAltExpr>(fragment.Expr);
        var outer = Assert.IsType<AstLexDiffExpr>(alternation.Alternatives[0]);
        var inner = Assert.IsType<AstLexDiffExpr>(outer.Left);
        var sequence = Assert.IsType<AstLexSeqExpr>(inner.Left);
        Assert.IsType<AstLexNotExpr>(sequence.Items[0]);
        Assert.IsType<AstLexStringExpr>(alternation.Alternatives[1]);
    }

#pragma verifies RDPG-LEX-002(3), RDPG-LEX-002(5)
    [Theory]
    [InlineData("@class C = \"ab\" ;", "$Word = C ;")]
    [InlineData("@class C = { 'a' } ;", "$Word = C ;")]
    [InlineData("@fragment F = ~\"ab\" ;", "$Word = F ;")]
    [InlineData("@fragment F = 'a'..\"bc\" ;", "$Word = F ;")]
    [InlineData("@fragment F = 'z'..'a' ;", "$Word = F ;")]
    [InlineData("@newline \"ab\" ;", "")]
    [InlineData("", "$Word = 'x' @ahead(\"ab\") ;")]
    public void ClassesMatchOnlySingleCodeUnits(string declarations, string rule)
    {
        Assert.Contains("LEX_NOT_A_CLASS", Codes(Lexer(declarations, rule)));
    }

#pragma verifies RDPG-LEX-002(4)
    [Fact]
    public void UptoTakesANonEmptyString()
    {
        Assert.Contains("LEX_UPTO_EMPTY", Codes(Lexer("", "$Word = 'x', @upto(\"\") ;")));
    }

#pragma verifies RDPG-LEX-002(6)
    [Fact]
    public void FragmentsCannotReferToThemselves()
    {
        Assert.Contains("LEX_RECURSIVE", Codes(Lexer("@fragment A = 'a', [ B ] ; @fragment B = A ;", "$Word = A ;")));
    }

#pragma verifies RDPG-LEX-002(7), RDPG-LEX-004(1)
    [Theory]
    [InlineData("@class C = \"ab\" ;")]
    [InlineData("@fragment A = 'a', [ B ] ; @fragment B = A ;")]
    [InlineData("@fragment F = Missing ;")]
    [InlineData("@tokenset S = $Missing ;")]
    public void ADeclarationNothingReachesIsNotChecked(string declaration)
    {
        var codes = Codes(Lexer(declaration, ""));
        Assert.DoesNotContain("LEX_NOT_A_CLASS", codes);
        Assert.DoesNotContain("LEX_RECURSIVE", codes);
        Assert.DoesNotContain("LEX_UNKNOWN_NAME", codes);
        Assert.DoesNotContain("LEX_UNKNOWN_TOKEN", codes);
    }

#pragma verifies RDPG-LEX-003(1)
    [Theory]
    [InlineData("Xx", true)]
    [InlineData("Q", true)]
    [InlineData("Lu", false)]
    [InlineData("L", false)]
    public void UnicodeTakesGeneralCategoryNames(string category, bool bad)
    {
        var codes = Codes(Lexer("", $"$Word = @unicode({category}) ;"));
        Assert.Equal(bad, codes.Contains("LEX_UNICODE_CATEGORY"));
    }

#pragma verifies RDPG-LEX-003(3), RDPG-LEX-016(6)
    [Fact]
    public void AFileWhoseLexerUsesUnicodeNamesItsCharacterData()
    {
        var withUnicode = Render(Lexer("", "$Word = @unicode(L) ;", replaceDefault: true));
        Assert.Contains($"// Unicode character data: .NET {Rdpg.Planning.Lexing.UnicodeCategories.DataVersion}", withUnicode);
        Assert.DoesNotContain("// Unicode character data", Render(Valid));
        Assert.Equal(withUnicode, Render(Lexer("", "$Word = @unicode(L) ;", replaceDefault: true)));
    }

#pragma verifies RDPG-LEX-003(4)
    [Theory]
    [InlineData("ID_Start", false)]
    [InlineData("ID_Continue", false)]
    [InlineData("L", true)]
    [InlineData("XID_Start", true)]
    public void PropertyTakesTheIdentifierPropertyNames(string property, bool bad)
    {
        var codes = Codes(Lexer("", $"$Word = @property({property}) ;"));
        Assert.Equal(bad, codes.Contains("LEX_UNICODE_PROPERTY"));
    }

#pragma verifies RDPG-LEX-003(4), RDPG-LEX-002(5)
    [Fact]
    public void APropertyMatchesOneCodePointAndSoIsNoClass()
    {
        Assert.Contains("LEX_NOT_A_CLASS", Codes(Lexer("@class C = @property(ID_Start) ;", "$Word = C ;")));
        Assert.Contains("LEX_NOT_A_CLASS", Codes(Lexer("@fragment F = ~@property(ID_Start) ;", "$Word = F ;")));
        Assert.DoesNotContain("LEX_NOT_A_CLASS", Codes(Lexer("@fragment F = @property(ID_Start) ;", "$Word = F ;")));
    }

#pragma verifies RDPG-LEX-003(4)
    [Fact]
    public void APropertyTakesASupplementaryCodePointAsItsSurrogatePair()
    {
        var grammar = Lexer("", "@trivia { Blank = ' ' ; } $Word = @property(ID_Start), { @property(ID_Continue) } ;", replaceDefault: true);

        // 𝑚 (U+1D45A) and 𐊧 (U+102A7) begin words; 𝟎 (U+1D7CE) continues one; ⸯ (U+2E2F) and
        // an emoji are no identifier characters; a lone surrogate is never one.
        Assert.Equal(["Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "\U0001D45Ax\U0001D7CE"));
        Assert.Equal(["Word", "Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "\U000102A7 a\u00B7"));
        Assert.Equal(["Error", "Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "\U0001F600a"));
        Assert.Equal(["Word", "Error", "EndOfInput"], LexerTableHarness.Kinds(grammar, "a\u2E2F"));
        Assert.Equal(["Error", "Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "\uD835 a"));
        Assert.Equal(["Word", "Error", "EndOfInput"], LexerTableHarness.Kinds(grammar, "a\uDC5A"));
    }

#pragma verifies RDPG-LEX-003(3), RDPG-LEX-003(4)
    [Fact]
    public void AFileWhoseLexerUsesAPropertyNamesItsCharacterData()
    {
        var rendered = Render(Lexer("", "$Word = @property(ID_Start) ;", replaceDefault: true));
        Assert.Contains($"// Unicode character data: .NET {Rdpg.Planning.Lexing.UnicodeProperties.DataVersion}", rendered);
    }

#pragma verifies RDPG-LEX-004(2), RDPG-LEX-004(3)
    [Fact]
    public void ANewlineGuardNeedsNewlineDeclared()
    {
        var guarded = Valid.Replace(
            "Program @start",
            "Stop @virtual @guard { @newline } = ; Program @start",
            StringComparison.Ordinal);
        Assert.Contains("LEX_NEWLINE_UNDECLARED", Codes(guarded));
        Assert.DoesNotContain("LEX_NEWLINE_UNDECLARED", Codes(guarded.Replace("@lexer\n{\n", "@lexer\n{\n@newline ' ' ;\n", StringComparison.Ordinal)));
    }

#pragma verifies RDPG-LEX-005(1)
    [Fact]
    public void AModesTriviaIsEveryTriviaBlocksRules()
    {
        var grammar = Lexer("", "@trivia { Dash = '-' ; } $Word = Letter, { Letter } ; @trivia { Dot = '.' ; }", replaceDefault: true);
        Assert.Equal(["Word", "Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "-a.-b."));
    }

#pragma verifies RDPG-LEX-005(2)
    [Fact]
    public void ModesCannotInheritFromThemselves()
    {
        Assert.Contains("LEX_MODE_CYCLE", Codes(Tokens + "@lexer {" + Classes + DefaultMode + "@mode A : B { } @mode B : A { } }"));
    }

#pragma verifies RDPG-LEX-006(3), RDPG-LEX-006(6)
    [Theory]
    [InlineData("@trivia { T = 'x' @push(Default) ; }")]
    [InlineData("@trivia { T = 'x' @keywords ; }")]
    [InlineData("$Word = 'x' @error(A) @error(B) ;")]
    [InlineData("$Word = 'x' @depth(1) ;")]
    public void AnnotationsAreChecked(string item)
    {
        Assert.Contains("LEX_ANNOTATION_BAD", Codes(Lexer("", item)));
    }

#pragma verifies RDPG-LEX-006(4), RDPG-LEX-010(5)
    [Theory]
    [InlineData("$Word = { 'x' } ;")]
    [InlineData("$Word = 'x' | [ 'y' ] ;")]
    [InlineData("@trivia { T = { ' ' } ; }")]
    public void AnAlternativeMustConsumeInput(string item)
    {
        Assert.Contains("LEX_EMPTY_MATCH", Codes(Lexer("", item)));
    }

#pragma verifies RDPG-LEX-006(5)
    [Fact]
    public void AnAnnotationInsideAnExpressionIsASyntaxError()
    {
        Assert.Contains("PARSE", Codes(Lexer("", "$Word = 'x' @pop, 'y' ;")));
    }

#pragma verifies RDPG-LEX-006(2), RDPG-LEX-011(1)
    [Fact]
    public void AHeaderAnnotationAppliesToEveryAlternative()
    {
        var grammar = Lexer("", "$Word @ahead(!'!') = 'a' | 'b' ;", replaceDefault: true);
        Assert.Equal(["Word", "Error", "Error", "EndOfInput"], LexerTableHarness.Kinds(grammar, "ab!"));
        Assert.Equal(["Error", "Error", "EndOfInput"], LexerTableHarness.Kinds(grammar, "b!"));
    }

#pragma verifies RDPG-LEX-007(1), RDPG-LEX-007(2)
    [Fact]
    public void SpellingsLexNonWordSpellingsExceptThoseAnExplicitRuleProduces()
    {
        Assert.Equal(["Plus", "PlusPlus", "Let", "EndOfInput"], LexerTableHarness.Kinds(Valid, "+ ++ let"));

        var grammar = Lexer("", "\"+\" = '+', '+', '+' ;");
        Assert.Equal(["Plus", "EndOfInput"], LexerTableHarness.Kinds(grammar, "+++"));
        Assert.Equal(["Error", "EndOfInput"], LexerTableHarness.Kinds(grammar, "+"));
    }

#pragma verifies RDPG-LEX-007(3)
    [Fact]
    public void ASpellingAnnotationNamesALexedSpelling()
    {
        Assert.Contains("LEX_SPELLING_UNKNOWN", Codes(Lexer("", "\"-\" @open ;")));
        Assert.Contains("LEX_SPELLING_UNKNOWN", Codes(Lexer("", "\"let\" @open ;")));
    }

#pragma verifies RDPG-LEX-007(3), RDPG-LEX-005(2)
    [Fact]
    public void AModesOwnSpellingAnnotationReplacesTheInheritedOne()
    {
        var grammar = Tokens + "@lexer {" + Classes + """
              @mode Default
              {
                $Word @keywords = Letter, { Letter } ;
                $Number = Digit, { Digit } ;
                @spellings Punctuation ;
                "{" @push(Inner) ;
                "+" @ahead(!'x') ;
              }
              @mode Inner : Default
              {
                "+" ;
              }
            }
            """;
        Assert.Equal(["Error", "Word", "LeftBrace", "Plus", "Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "+x{+x"));
    }

#pragma verifies RDPG-LEX-007(4)
    [Fact]
    public void ASpellingThatCanNeverWinIsAnError()
    {
        Assert.Contains("LEX_SPELLING_SHADOWED", Codes(Lexer("", "$Word = 'a' | '+' ;")));
        Assert.DoesNotContain("LEX_SPELLING_SHADOWED", Codes(Lexer("", "$Word = 'a' | '+' @depth(0) ;")));
    }

#pragma verifies RDPG-LEX-008(1), RDPG-LEX-008(3)
    [Fact]
    public void KeywordsCompareTheMatchedTextExactly()
    {
        Assert.Equal(["Let", "Word", "Word", "EndOfInput"], LexerTableHarness.Kinds(Valid, "let Let lets"));
    }

#pragma verifies RDPG-LEX-008(2)
    [Fact]
    public void AKeywordItsAlternativeCannotLexIsAnError()
    {
        Assert.Contains("LEX_KEYWORD_UNLEXABLE", Codes(Lexer("", "$Word @keywords = 'x', { 'x' } ;")));
        Assert.Contains("LEX_UNKNOWN_GROUP", Codes(Lexer("", "$Word @keywords(Nope) = 'x' ;")));
    }

#pragma verifies RDPG-LEX-009(3)
    [Fact]
    public void PopNeedsAPushAndNeverPopsTheLastFrame()
    {
        Assert.Contains("LEX_POP_UNPUSHED", Codes(Lexer("", "$Word = 'x' @pop ;")));

        var grammar = Lexer("", "$Word = 'x' @pop ; $Number = '1' @push(Default) ;", replaceDefault: true);
        Assert.Empty(Codes(grammar));
        Assert.Equal(["Word", "Word", "Number", "Word", "Word", "EndOfInput"], LexerTableHarness.Kinds(grammar, "xx1xx"));
    }

#pragma verifies RDPG-LEX-012(2)
    [Fact]
    public void OnATieAnOwnRuleBeatsAnInheritedOneAndAnExplicitRuleBeatsASpelling()
    {
        var grammar = Tokens + "@lexer {" + Classes + """
              @mode Default
              {
                $Word = Letter, { Letter } ;
                $Number = 'let' | Digit ;
                "let" = 'l', 'e', 't' ;
                @spellings Punctuation ;
                "{" @push(Inner) ;
              }
              @mode Inner : Default
              {
                $Number = '+' @depth(0) ;
              }
            }
            """;
        Assert.Equal(["Word", "Plus", "LeftBrace", "Number", "EndOfInput"], LexerTableHarness.Kinds(grammar, "let+{+"));
    }

#pragma verifies RDPG-LEX-012(4)
    [Fact]
    public void ALexerNeedsAnErrorKind()
    {
        var grammar = Valid.Replace("Error: Error;", "", StringComparison.Ordinal).Replace(" | $Error", "", StringComparison.Ordinal);
        Assert.Contains("LEX_NO_ERROR_KIND", Codes(grammar));
    }

#pragma verifies RDPG-LEX-013(1)
    [Fact]
    public void EveryKindIsProduced()
    {
        var codes = Codes(Valid.Replace("$Number = Digit, { Digit } ;", "", StringComparison.Ordinal));
        Assert.Contains("LEX_KIND_UNPRODUCED", codes);
    }

#pragma verifies RDPG-LEX-014(3)
    [Fact]
    public void ErrorCodesAreNumberedInTheOrderTheBlockNamesThem()
    {
        var grammar = Tokens + "@lexer {" + Classes + """
              @mode Default @eof(Third)
              {
                @trivia { Blank = ' ', { ' ' } @error(First) ; }
                $Word @keywords = Letter, { Letter } @error(Second) ;
                $Number = Digit, { Digit } @error(First) ;
                @spellings Punctuation ;
              }
            }
            """;
        var lexer = Lex(grammar);
        Assert.Equal(["InvalidCharacter", "Third", "First", "Second"], lexer.ErrorCodes);
        Assert.Equal(2, lexer.Modes[0].EofError);
        Assert.Contains(lexer.Alternatives, alternative => alternative.TokenId < 0 && alternative.Error == 3);
    }

#pragma verifies RDPG-LEX-016(1), RDPG-LEX-016(2), RDPG-LEX-016(5)
    [Fact]
    public void TheLexerClassDerivesFromTheRuntimeLexer()
    {
        var text = Render(Valid, lexerName: "WordLexer");
        Assert.Contains("public enum WordLexerError : ushort", text);
        Assert.Contains("partial class WordLexer : global::Rdpg.Runtime.Lexer", text);
        Assert.Contains("public static readonly LexerTables Tables = ContractV1.Lexer(", text);
        Assert.Contains("public WordLexer(global::System.ReadOnlyMemory<char> text)", text);
        Assert.Contains("\"let\" => (int)TokenKind.Let,", text);
        Assert.Throws<InvalidOperationException>(() => Render(Tokens));
    }

#pragma verifies RDPG-LEX-016(3), RDPG-LEX-016(4)
    [Fact]
    public void EachModesAutomatonIsMinimal()
    {
        // `a{a} | aa{a}` is one language: a start state and one accepting loop.
        var lexer = Lex(Lexer("", "$Word = 'a', { 'a' } | 'a', 'a', { 'a' } ;", replaceDefault: true));
        Assert.Equal(1 + 2, lexer.AcceptOffsets.Count - 1);
        Assert.Equal(lexer.ClassCount * 3, lexer.Transitions.Count);
        Assert.All(lexer.AsciiClasses, classId => Assert.InRange(classId, 0, lexer.ClassCount - 1));
    }

#pragma verifies RDPG-LEX-001(6)
    [Fact]
    public void TheLexerBlockDoesNotChangeTheParser()
    {
        Assert.Equal(TestPipelineHelpers.GenerateParserDsl(Tokens), TestPipelineHelpers.GenerateParserDsl(Valid));
    }

#pragma proposes: an alternative may carry at most one @validate, and none in @trivia; violations are LEX_ANNOTATION_BAD errors
    [Theory]
    [InlineData("$Word = 'x' @validate(A) @validate(B) ;")]
    [InlineData("@trivia { Space = ' ' @validate(Trivia) ; } $Word = 'x' ;")]
    public void OnlyTokensTakeOneValidator(string rule) =>
        Assert.Contains("LEX_ANNOTATION_BAD", Codes(Lexer("", rule, replaceDefault: true)));

    private static string Lexer(string declarations, string items = "", bool replaceDefault = false)
    {
        if (!replaceDefault)
        {
            var mode = DefaultMode.Replace("@spellings Punctuation ;", "@spellings Punctuation ; " + items, StringComparison.Ordinal);
            return Tokens + "@lexer {" + Classes + declarations + " " + mode + "}";
        }

        // A lexer of only the given items, over a token block of only the
        // kinds they produce.
        var number = items.Contains("$Number", StringComparison.Ordinal);
        var tokens = $$"""
            @tokens
            {
              Special { EndOfInput: EndOfInput; Error: Error; }
              Literal { Word: Word; {{(number ? "Number: Number;" : "")}} }
            }
            Program @start = { $Word | {{(number ? "$Number |" : "")}} $Error }, $EndOfInput ;

            """;
        return tokens + "@lexer {" + Classes + declarations + " @mode Default { " + items + " } }";
    }

    private static HashSet<string> Codes(string grammar)
    {
        var (_, _, _, _, diags) = TestPipelineHelpers.RunFrontEnd(grammar);
        return [.. diags.Items.Where(item => item.Severity == DiagSeverity.Error).Select(item => item.Code)];
    }

    private static EmitLexer Lex(string grammar)
    {
        var (_, _, lexer, _) = TestPipelineHelpers.ParseLowerAnalyzeAndLex(grammar);
        return Assert.IsType<EmitLexer>(lexer);
    }

    private static AstGrammar Parse(string grammar)
    {
        var interner = new Rdpg.Core.Text.StringInterner();
        var diags = new DiagSink();
        var parser = new Rdpg.Core.Parsing.Parser(new Rdpg.Core.Parsing.TokenStream(new Rdpg.Core.Parsing.Lexer(grammar.AsMemory(), interner)), grammar.AsMemory(), diags, interner);
        var result = parser.Parse();
        Assert.Empty(diags.Items);
        return result;
    }

    // The lexer's file: a lexer without a parser also carries the token enum.
    private static string Render(string grammar, string lexerName = "GeneratedLexer")
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(grammar);
        return CSharpCodeGenerator.Render(program, new CSharpEmitOptions { Lexer = new CSharpPartialType(null, lexerName, IsPublic: true) }).Lexer!;
    }
}
