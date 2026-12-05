using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.Graph;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GrammarGraphProjectionTests
{
    // spec: RDPG-CONFORM-003(1)
    [SnapshotGuardFact]
    public void BnfProjection_EmbedsProductionsAndNonTerminalRuleLinks()
    {
        const string source = """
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
              Start @start = Item;
              Item = $A | $B;
            }
            """;

        var (grammarModel, interner, graph) = ParseLowerAndProject(source);

        Assert.Equal(grammarModel.BnfRules.Count, graph.BnfRules.Count);
        var startRule = graph.BnfRules.Single(r => r.Rule is not null && r.Rule.Name == "Start");
        var startProd = Assert.Single(startRule.Productions);
        var startSym = Assert.Single(startProd.Symbols);

        var nonTerminal = Assert.IsType<GraphNonTerminalSymbol>(startSym);
        Assert.NotNull(nonTerminal.Rule);
        Assert.Equal("Item", nonTerminal.Rule!.Name);

        var itemRule = graph.BnfRules.Single(r => r.Rule is not null && r.Rule.Name == "Item");
        Assert.Equal(2, itemRule.Productions.Count);
    }

    // spec: RDPG-CONFORM-003(1)
    [SnapshotGuardFact]
    public void PrattAndGuardProjection_EmbedsSuffixAndGuardLinks()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                Bang: Bang;
                A: A;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @left 10: $Plus;
              @suffix 20: $Bang -> SuffixRule;
              @suffix 30: %Call @virtual @guard { @any($A) };

              Atom @atom = ;
              SuffixRule = ;
              Call @pattern = ;
            }
            """;

        var (_, _, graph) = ParseLowerAndProject(source);

        var plan = Assert.Single(graph.PrattPlans);
        Assert.Equal("Expr", plan.TargetRule?.Name);

        var tokenSuffix = Assert.Single(plan.SuffixOps.OfType<GraphTokenPrattSuffix>());
        Assert.Equal("Bang", tokenSuffix.Token?.KeyText);
        Assert.Equal("SuffixRule", tokenSuffix.SuffixRule?.Name);

        var virtualSuffix = Assert.Single(plan.SuffixOps.OfType<GraphVirtualPrattSuffix>());
        Assert.Equal("Call", virtualSuffix.Pattern?.Name);
        Assert.NotNull(virtualSuffix.GuardPlan);

        var atomExpr = Assert.IsType<GraphGuardAtomExpr>(virtualSuffix.GuardPlan!.Root);
        var tokenArg = Assert.IsType<GraphTokenGuardArg>(Assert.Single(atomExpr.Atom.Args));
        Assert.Equal("A", tokenArg.Token?.KeyText);
    }

    // spec: RDPG-CONFORM-003(1)
    [SnapshotGuardFact]
    public void ProjectionCounts_MatchPackedHirCollections()
    {
        const string source = """
            @tokens
            {
              Main
              {
                A: A;
                B: B;
                Plus: Plus;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start @first($A) @recover($B) = Expr;
            }

            @op Expr
            {
              @left 10: $Plus;
              Atom @atom = ;
            }
            """;

        var (grammarModel, _, graph) = ParseLowerAndProject(source);

        Assert.Equal(grammarModel.Tokens.Count, graph.Tokens.Count);
        Assert.Equal(grammarModel.Rules.Count, graph.Rules.Count);
        Assert.Equal(grammarModel.Patterns.Count, graph.Patterns.Count);
        Assert.Equal(grammarModel.OPSpecs.Count, graph.OPSpecs.Count);
        Assert.Equal(grammarModel.BnfRules.Count, graph.BnfRules.Count);
        Assert.Equal(grammarModel.RulePolicies.Count, graph.RulePolicies.Count);
        Assert.Equal(grammarModel.PrattPlans.Count, graph.PrattPlans.Count);
        Assert.Equal(grammarModel.GuardPlans.Count, graph.GuardPlans.Count);
        Assert.Equal(grammarModel.RecoveryTokenSets.Count, graph.RecoveryTokenSets.Count);
        Assert.Equal(grammarModel.RecoveryRuleSets.Count, graph.RecoveryRuleSets.Count);
    }

    // spec: RDPG-CONFORM-003(1)
    [SnapshotGuardFact]
    public void Builder_IsDeterministicForSameGrammarModel()
    {
        const string source = """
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
              Start @start = $A, Next | $B;
              Next = ;
            }
            """;

        var (grammarModel, interner) = ParseAndLower(source);

        var first = GrammarGraphBuilder.Build(grammarModel, interner);
        var second = GrammarGraphBuilder.Build(grammarModel, interner);

        Assert.Equal(first.Rules.Select(r => (r.GraphId.Value, r.RuleId.Value, r.Name)), second.Rules.Select(r => (r.GraphId.Value, r.RuleId.Value, r.Name)));
        Assert.Equal(first.BnfRules.Select(r => (r.GraphId.Value, r.RuleId.Value, r.Productions.Count)), second.BnfRules.Select(r => (r.GraphId.Value, r.RuleId.Value, r.Productions.Count)));
        Assert.Equal(first.PrattPlans.Select(p => p.GraphId.Value), second.PrattPlans.Select(p => p.GraphId.Value));
        Assert.Equal(first.GuardPlans.Select(g => g.GraphId.Value), second.GuardPlans.Select(g => g.GraphId.Value));
    }

    // spec: RDPG-CONFORM-003(2)
    [SnapshotGuardFact]
    public void GrammarGraphView_CachesPerGrammarModelInstance()
    {
        const string source = """
            @tokens
            {
              Main
              {
                A: A;
              }
            }

            @ll
            {
              Start @start = $A;
            }
            """;

        var (grammarModel, interner) = ParseAndLower(source);

        var first = GrammarGraphView.GetOrBuild(grammarModel, interner);
        var second = GrammarGraphView.GetOrBuild(grammarModel, interner);

        Assert.Same(first, second);
    }

    private static (GrammarModel GrammarModel, StringInterner Interner, GrammarGraph Graph) ParseLowerAndProject(string source)
    {
        var (grammarProgram, interner) = ParseAndLower(source);
        var graph = GrammarGraphView.GetOrBuild(grammarProgram, interner);
        return (grammarProgram, interner, graph);
    }

    private static (GrammarModel GrammarModel, StringInterner Interner) ParseAndLower(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var grammar = parser.Parse();
        var grammarProgram = new GrammarPipeline(interner, diags).Lower(grammar);
        _ = new AnalysisPipeline(interner, diags).Analyze(grammarProgram);
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        return (grammarProgram, interner);
    }
}


