using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Helpers;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class AnalysisHydrationTests
{
    private const string Grammar = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
          }
        }

        @ll
        {
          Start @start = $A, [$B];
        }
        """;

    // spec: RDPG-ANALYSIS-002(1), RDPG-ANALYSIS-002(2), RDPG-CONFORM-002(2)
    [SnapshotGuardFact]
    public void HydrateAnalyzedFactsInto_RehydratesCapturedFacts()
    {
        var (analyzedModel, analysis, interner) = ParseLowerAnalyze(Grammar);
        var freshModel = ParseAndLower(Grammar, interner);

        analysis.HydrateAnalyzedFactsInto(freshModel);

        AssertBitSetEqual(analysis.Nullable, freshModel.Nullable);
        AssertBitSetArrayEqual(analysis.First, freshModel.First);
        AssertBitSetArrayEqual(analysis.Follow, freshModel.Follow);
        Assert.Equal(analysis.Follow2.Length, freshModel.Follow2.Count);
        for (var i = 0; i < analysis.Follow2.Length; i++)
        {
            var expected = analysis.Follow2[i];
            var actual = freshModel.Follow2[i];
            Assert.Equal([.. expected.Keys.OrderBy(static x => x)], [.. actual.Keys.OrderBy(static x => x)]);
            foreach (var key in expected.Keys)
            {
                AssertBitSetEqual(expected[key], actual[key]);
            }
        }

        Assert.Equal(analysis.RuleTokenSets, freshModel.RuleTokenSets);
        Assert.Equal([.. analysis.ReachableRuleIds.OrderBy(static x => x)], [.. freshModel.ReachableRules.OrderBy(static x => x)]);
        Assert.Equal([.. analysis.RequiredGuardPlanIds.OrderBy(static x => x)], [.. freshModel.GuardRequiredPlans.OrderBy(static x => x)]);
        Assert.Equal([.. analysis.RequiredGuardPatternIds.OrderBy(static x => x)], [.. freshModel.GuardRequiredPatterns.OrderBy(static x => x)]);
        Assert.Equal([.. analysis.RequiredGuardRuleIds.OrderBy(static x => x)], [.. freshModel.GuardRequiredRules.OrderBy(static x => x)]);

        Assert.NotEmpty(analyzedModel.RuleTokenSets);
    }

    private static (GrammarModel Model, AnalysisResult Analysis, StringInterner Interner) ParseLowerAnalyze(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var grammar = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner).Parse();
        var model = new GrammarPipeline(interner, diags).Lower(grammar);
        var analysis = new AnalysisPipeline(interner, diags).Analyze(model);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        return (model, analysis, interner);
    }

    private static GrammarModel ParseAndLower(string source, StringInterner interner)
    {
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var grammar = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner).Parse();
        var model = new GrammarPipeline(interner, diags).Lower(grammar);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        return model;
    }

    private static void AssertBitSetArrayEqual(BitSet[] expected, IReadOnlyList<BitSet> actual)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            AssertBitSetEqual(expected[i], actual[i]);
        }
    }

    private static void AssertBitSetEqual(BitSet expected, BitSet actual)
    {
        Assert.Equal(expected.Words.Length, actual.Words.Length);
        for (var i = 0; i < expected.Words.Length; i++)
        {
            Assert.Equal(expected.Words[i], actual.Words[i]);
        }
    }
}
