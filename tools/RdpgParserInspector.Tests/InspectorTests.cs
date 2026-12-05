using Xunit;
using Rdpg.Runtime;

namespace RdpgParserInspector.Tests;

public sealed class InspectorTests
{
    // spec: RDPG-CONTRACT-015(2), RDPG-CONTRACT-015(3)
    [Fact]
    public void ObserversReceiveOneEvaluationAndExcludeTrialCoverage()
    {
        using var grammar = new GrammarCompiler
        {
            Hash = "test", Metadata = new { }, Rules = new() { [0] = "Start" },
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
