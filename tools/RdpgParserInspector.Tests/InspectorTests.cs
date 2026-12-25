using Xunit;
using Rdpg.Runtime;

namespace RdpgParserInspector.Tests;

public sealed class InspectorTests
{
#pragma verifies RDPG-CONTRACT-015(2), RDPG-CONTRACT-015(3)
    [Fact]
    public void ObserversReceiveOneEvaluationAndExcludeTrialCoverage()
    {
        using var grammar = new GrammarCompiler
        {
            Metadata = new { }, Rules = new() { [0] = "Start" },
            Tokens = new() { [0] = "EndOfInput" }, ProductionCounts = new() { [0] = 2 }
        };
        var sink = new InspectionSink(grammar, 10);
        var parser = new ObservationProbe(sink) { Observer = sink };
        Assert.True(parser.Guard());
        Assert.Equal(1, parser.Evaluations);
        parser.Choice(speculative: true);
        Assert.Empty(sink.AlternativeHits);
        parser.Choice(speculative: false);
        Assert.Equal(1, sink.AlternativeHits["0:1"]);
        Assert.Equal(3, sink.ObservationCount);
    }

#pragma proposes: a lexer whose class does not override Validate reports each token that needs it as unchecked
    [Fact]
    public void OnlyAnExplicitLexerAdapterValidatesTokens()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "Example.ebnf");
            var partialPath = Path.Combine(directory.FullName, "Scanner.cs");
            File.WriteAllText(path, """
                @tokens {
                  Special { EndOfInput: EndOfInput; Error: Error; }
                  Words { Word: Word; }
                }
                Program @start = $Word, $EndOfInput ;
                @lexer { @mode Default { $Word = 'x', { 'x' } @validate(Inspect) ; } }
                """);
            File.WriteAllText(partialPath, """
                namespace Language.Generated;
                partial class Scanner
                {
                    protected override void Validate(ushort code, ReadOnlySpan<char> token, int start)
                    {
                        if (code == (ushort)ScannerError.Inspect && token.Length > 1)
                            ReportError(1234, start + 1, 1);
                    }
                }
                """);

            using var bare = GrammarCompiler.Build(path);
            var uncheckedToken = bare.CreateLexer("x");
            uncheckedToken.Tokenize();
            Assert.True(Assert.Single(uncheckedToken.Errors).RequiresValidator);

            using var adapted = GrammarCompiler.Build(path, lexerPartial: partialPath);
            var valid = adapted.CreateLexer("x");
            valid.Tokenize();
            Assert.Empty(valid.Errors);
            var invalid = adapted.CreateLexer("xx");
            invalid.Tokenize();
            Assert.Equal(new LexError(1234, 1, 1), Assert.Single(invalid.Errors));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private enum Token : ushort { EndOfInput }
    private enum Node : ushort { Start }

    private sealed class ObservationProbe(IParseSink sink) : Parser<Token, Node>(
        new TokenBuffer([new LexToken(0, 0, 0)], 0), sink, ContractV1.Tables(0, 1, [], []))
    {
        public int Evaluations { get; private set; }
        private bool Predicate() { Evaluations++; return true; }
        public bool Guard() => ObserveGuard(0, Predicate());
        public void Choice(bool speculative) => ObserveChoice(0, 1, speculative);
    }
}
