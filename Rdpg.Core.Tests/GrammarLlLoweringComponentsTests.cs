using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GrammarLlLoweringComponentsTests
{
    // spec: RDPG-GRAMMAR-006(1)
    [SnapshotGuardFact]
    public void RulePolicyExtractor_ExtractsStartLlkFirstAndRecover()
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
              Start @start @ll(2) @first($A, $B) @recover($B) = $A, Start;
            }
            """;

        var fixture = CreateFixture(source);
        var ruleDecl = FindLlRuleDecl(fixture, "Start");
        var startTextId = ruleDecl.Name.TextId;
        var ruleId = fixture.Symbols.GlobalRuleByName[startTextId];

        var attrResolver = new AttributeTokenResolver(fixture.Resolver, fixture.Diags);
        var extractor = new RulePolicyExtractor(fixture.GrammarModel, fixture.Diags, attrResolver);
        extractor.Extract(ruleDecl, ruleId);

        var policy = Assert.Single(fixture.GrammarModel.RulePolicies);
        Assert.True(policy.IsStart);
        Assert.Equal(2, policy.LLk);
        Assert.True(policy.FirstTokens.Count >= 1);
        Assert.Single(policy.RecoverTokens);

        var firstTokens = policy.FirstTokens;
        var recoverTokens = policy.RecoverTokens;
        Assert.True(firstTokens.Select(t => t.Token.Value).Distinct().Any());
        Assert.Single(recoverTokens);
        Assert.DoesNotContain(fixture.Diags.Items, d => d.Severity == DiagSeverity.Error);
    }

    // spec: RDPG-RECOVERY-009(1)
    [SnapshotGuardFact]
    public void GrammarPipeline_ReportsLeftRecursionDiagnostic()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Identifier: Identifier;
                Number: Number;
                "+": Plus;
              }
            }

            @ll
            {
              Expr = Expr, "+", Term | Term;
              Term = $Identifier | $Number;
            }
            """;

        var fixture = CreateFixture(source);
        var grammarProgram = new GrammarPipeline(fixture.Interner, fixture.Diags).Lower(fixture.Ast);
        _ = new AnalysisPipeline(fixture.Interner, fixture.Diags).Analyze(grammarProgram);

        var leftRecursion = Assert.Single(fixture.Diags.Items, d => d.Code == "LL_LEFT_RECURSION");
        Assert.Contains("Expr", leftRecursion.Message, StringComparison.Ordinal);
    }

    // spec: RDPG-GRAMMAR-005(1), RDPG-GRAMMAR-006(2)
    [SnapshotGuardFact]
    public void EbnfToBnfLowerer_LowersSingleSequenceWithTokenAndRuleRef()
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
              Start = $A, Start;
            }
            """;

        var fixture = CreateFixture(source);
        var ruleDecl = FindLlRuleDecl(fixture, "Start");
        var startTextId = ruleDecl.Name.TextId;
        var ruleId = fixture.Symbols.GlobalRuleByName[startTextId];

        var synth = new SyntheticRuleLowerer(fixture.GrammarModel, fixture.Interner);
        var lowerer = new EbnfToBnfLowerer(fixture.GrammarModel, fixture.Resolver, fixture.Diags, synth);
        lowerer.LowerRuleEbnf(ruleDecl, ruleId);

        var bnfRule = Assert.Single(fixture.GrammarModel.BnfRules);
        Assert.Equal(ruleId, bnfRule.Rule);

        var production = Assert.Single(bnfRule.Productions);
        var symbols = production.Symbols;
        Assert.Equal(2, symbols.Count);
        Assert.Equal(SymbolKind.Terminal, symbols[0].Kind);
        Assert.Equal(SymbolKind.NonTerminal, symbols[1].Kind);
        Assert.Equal(ruleId.Value, symbols[1].Id);
        Assert.DoesNotContain(fixture.Diags.Items, d => d.Severity == DiagSeverity.Error);
    }

    private static AstRuleDecl FindLlRuleDecl(Fixture fixture, string name)
    {
        var llRules = fixture.Ast.Blocks
            .OfType<AstLLBlock>()
            .SelectMany(block => block.Rules);

        return llRules.First(r => fixture.Interner.Get(r.Name.TextId) == name);
    }

    private static Fixture CreateFixture(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var ast = parser.Parse();

        var grammarModel = new GrammarModel();
        var symbols = new SymbolCollector(ast, interner, diags, grammarModel).Collect();
        var resolver = new SymbolResolver(symbols, interner, diags);

        return new(ast, interner, diags, grammarModel, symbols, resolver);
    }

    private readonly record struct Fixture(
        AstGrammar Ast,
        StringInterner Interner,
        DiagSink Diags,
        GrammarModel GrammarModel,
        SymbolContext Symbols,
        SymbolResolver Resolver);
}

