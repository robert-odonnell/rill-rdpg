using System.Reflection;
using Rdpg.Runtime;

namespace Rdpg.SourceGenerator.Tests;

// Exercise the annotations through the generated scanner, parser, and sink.
public sealed class GrammarDiagnosticTests
{
    private const string Grammar = """
        @tokens {
          Special { EndOfInput: EndOfInput; Error: Error; }
          Words { Word: Word; }
          Marks { "!": Bang; "?": Query; "+": Plus; "-": Minus; }
        }
        Program @start = Action, $EndOfInput ;
        Action = Probe | Bad | "?", Required | "+", Separator, $Word | "-", Choice ;
        Probe @guard { @try(Trial) } = $Word ;
        Trial @reject(101, "Only in a probe") = $Word ;
        Bad @reject(102, "Unexpected {0}.") = "!", $Word ;
        Required @expected(103, "Word expected.") = $Word ;
        Separator = "-" | Missing ;
        Missing @virtual @reject(104, "'-' expected.") @guard { @any($Word) } = ;
        Choice @expected(105, "Sign expected.") = "+" | "-" ;
        @lexer {
          @mode Default {
            @trivia { Blank = ' ', { ' ' } ; }
            $Word = 'x', { 'x' } @validate(Inspect) | 'x', 'y' | 'a', { 'a' } ;
            @spellings Marks ;
          }
        }
        """;

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using Rdpg.Runtime;

        [RdpgLexer]
        public partial class Scanner
        {
            protected override void Validate(ushort code, ReadOnlySpan<char> token, int start)
            {
                if (code != (ushort)ScannerError.Inspect || token[0] != 'x')
                    throw new InvalidOperationException();
                for (var i = 1; i < token.Length; i++)
                    ReportError(1234, start + i, 1);
            }
        }

        [RdpgParser]
        public partial class Parser { }

        public sealed class BareScanner(ReadOnlyMemory<char> text) : Lexer(text, Scanner.Tables) { }

        public sealed class Sink : IParseSink
        {
            private readonly List<ParseProblem> problems = new();
            public void StartNode(ushort kind, int start) { }
            public void StartNodeAt(int firstChild, ushort kind, int start) { }
            public void FinishNode(int endOffset) { }
            public void Token(in TokenEvent token) { }
            public void Skipped(in TokenEvent token, int run, SkipKind kind) { }
            public void Missing(MissingKind kind, ushort[] expected, int position) { }
            public void Problem(in ParseProblem problem) => problems.Add(problem);

            public static ParseProblem[] Parse(string text)
            {
                var lexer = new Scanner(text.AsMemory());
                var sink = new Sink();
                new Parser(lexer.Tokenize(), sink).Parse();
                return sink.problems.ToArray();
            }

            public static IReadOnlyList<LexError> ScanWithoutAdapter(string text)
            {
                var lexer = new BareScanner(text.AsMemory());
                lexer.Tokenize();
                return lexer.Errors;
            }

            public static IReadOnlyList<LexError> Scan(string text)
            {
                var lexer = new Scanner(text.AsMemory());
                lexer.Tokenize();
                return lexer.Errors;
            }
        }
        """;

    private static readonly Lazy<Assembly> Program = new(() =>
        GeneratorHarness.CompileAndLoad(Source, ("/project/Example.ebnf", Grammar)));

    private static T Run<T>(string method, string text) =>
        (T)Program.Value.GetType("Sink")!.GetMethod(method)!.Invoke(null, [text])!;

#pragma proposes: @expected(code, "message") reports that code and message where the rule does not begin, and @reject where the rule is read whole
    [Theory]
    [InlineData("  !   aaa  ", ProblemKind.Rejected, 102, "Unexpected {0}.", 2, 7, 1)]
    [InlineData("?  ", ProblemKind.ExpectedToken, 103, "Word expected.", 3, 0, 0)]
    [InlineData("+  aaa", ProblemKind.Rejected, 104, "'-' expected.", 3, 3, 3)]
    [InlineData("-", ProblemKind.NoAlternative, 105, "Sign expected.", 1, 0, 0)]
    public void GrammarDiagnosticsPreserveTheFirstTokenAndReportTheSpan(
        string source, ProblemKind kind, int code, string message, int start, int length, int firstLength)
    {
        var problem = Assert.Single(Run<ParseProblem[]>("Parse", source));
        Assert.Equal(kind, problem.Kind);
        Assert.Equal(code, problem.Code);
        Assert.Equal(message, problem.Message);
        Assert.Equal(start, problem.Start);
        Assert.Equal(length, problem.Length);
        Assert.Equal(firstLength, problem.Found.Length);
    }

#pragma proposes: a form that was only read by recovery is not reported by @reject
    [Fact]
    public void ARecoveredRuleDidNotMatchTheRejectedForm()
    {
        var problem = Assert.Single(Run<ParseProblem[]>("Parse", "!"));
        Assert.Equal(ProblemKind.ExpectedToken, problem.Kind);
        Assert.Equal(0, problem.Code);
        Assert.Null(problem.Message);
    }

#pragma proposes: a trial parse reports nothing for @expected and @reject
    [Theory]
    [InlineData("aaa")]
    [InlineData("+ - a")]
    [InlineData("? a")]
    [InlineData("- +")]
    public void GuardProbesAndSatisfiedRequirementsReportNothing(string source) =>
        Assert.Empty(Run<ParseProblem[]>("Parse", source));

#pragma proposes: a lexer whose class does not override Validate reports each token that needs it as unchecked
    [Fact]
    public void RunningWithoutAValidatorReportsTheUncheckedToken()
    {
        var error = Assert.Single(Run<IReadOnlyList<LexError>>("ScanWithoutAdapter", "xy xx"));
        Assert.True(error.RequiresValidator);
        Assert.Equal(3, error.Start);
        Assert.Equal(2, error.Length);
    }

#pragma proposes: @validate(Name) calls the validator only for the alternative that won, with its token
    [Fact]
    public void OnlyTheWinningAlternativeCanValidateItsToken()
    {
        var errors = Run<IReadOnlyList<LexError>>("Scan", "xy xxx aaa");
        Assert.Equal([new LexError(1234, 4, 1), new LexError(1234, 5, 1)], errors);
    }
}
