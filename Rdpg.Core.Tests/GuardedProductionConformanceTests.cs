using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Xunit;

namespace Rdpg.Core.Tests;

// A rule-level `@guard` decides its alternative at the decision point that could
// select it, ahead of the ordinary LL(1) choice for the same lookahead token.
public sealed class GuardedProductionConformanceTests
{
    private const string Tokens =
        "@tokens { Main { A: A; B: B; C: C; EndOfInput: EndOfInput; } } ";

    // `Start` picks between a guarded `G` and a plain `P`, both of which claim A.
    private const string GuardedChoice = Tokens + """
        @ll {
          Start @start = G | P ;
          G @guard { @any($B) } = $A, $B ;
          P = $A, $C ;
        }
        """;

    private static AstRuleDecl FindRule(AstGrammar grammar, string name, IInterner interner)
    {
        foreach (var block in grammar.Blocks)
        {
            if (block is not AstLLBlock llBlock)
            {
                continue;
            }

            foreach (var rule in llBlock.Rules)
            {
                if (interner.Get(rule.Name.TextId) == name)
                {
                    return rule;
                }
            }
        }

        throw new InvalidOperationException($"Rule '{name}' not found.");
    }

    private static (AstGrammar Grammar, IInterner Interner, DiagSink Diags) Parse(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner);
        return (parser.Parse(), interner, diags);
    }

    // spec: RDPG-GRAMMAR-006(3), RDPG-GRAMMAR-008(1)
    [Fact]
    public void ARuleDeclarationCarriesAtMostOneGuardClauseAmongItsAttributes()
    {
        var (grammar, interner, diags) = Parse(Tokens + """
            @ll {
              Start @start = G ;
              G @recover($C) @guard @limit(4) { !@any($B) } @ll(2) = $A ;
            }
            """);

        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);

        var rule = FindRule(grammar, "G", interner);
        Assert.NotNull(rule.Guard);
        Assert.Equal(4, rule.Guard!.Limit);
        Assert.Equal(AstGuardExprKind.Not, rule.Guard.Expr.Kind);

        // The guard sits among the attributes without displacing them.
        Assert.Contains(rule.Attrs, a => a.Name == AstAttrName.Recover);
        Assert.Contains(rule.Attrs, a => a.Name == AstAttrName.LL);

        var (_, _, secondGuardDiags) = Parse(Tokens + """
            @ll {
              Start @start = G ;
              G @guard { @any($A) } @guard { @any($B) } = $A ;
            }
            """);
        Assert.Contains(secondGuardDiags.Items, d => d.Severity == DiagSeverity.Error && d.Code == "PARSE");
    }

    // spec: RDPG-ANALYSIS-013(1), RDPG-ANALYSIS-013(2)
    [Fact]
    public void AGuardedProductionIsConsultedBeforeTheUnguardedOneClaimingTheSameToken()
    {
        var (model, _, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(GuardedChoice);
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: true).BuildDecisionPlans();

        var start = model.BnfRules.Single(r => interner.Get(model.Rules[r.Rule.Value].NameTextId) == "Start");
        var decision = model.LLDecisionPlans.Single(p => p.Rule.Value == start.Rule.Value);

        Assert.Equal(LLDecisionKind.Guarded, decision.Kind);
        Assert.NotNull(decision.GuardEntries);

        // A: guard first, then the unguarded fallback, in that order.
        var chain = decision.GuardEntries!.ToList();
        Assert.Equal(2, chain.Count);
        Assert.True(chain[0].GuardPlanIndex >= 0);
        Assert.Equal(0, chain[0].ProdIndex);
        Assert.Equal(-1, chain[1].GuardPlanIndex);
        Assert.Equal(1, chain[1].ProdIndex);
    }

    // spec: RDPG-ANALYSIS-013(3)
    [Fact]
    public void AFailedGuardOverAnOptionalFallsBackToItsEpsilonProduction()
    {
        var (model, _, interner) = TestPipelineHelpers.ParseLowerAndAnalyze(Tokens + """
            @ll {
              Start @start = [ G ], $C ;
              G @guard { @any($A) } = $A ;
            }
            """);
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: true).BuildDecisionPlans();

        var optional = model.LLDecisionPlans.Single(p =>
            p.Kind == LLDecisionKind.Guarded &&
            interner.Get(model.Rules[p.Rule.Value].NameTextId).Contains("opt", StringComparison.Ordinal));

        var epsilonProd = optional.Extra;
        Assert.True(epsilonProd >= 0);

        // The chain ends unconditionally on the epsilon production, which is how
        // a skipped optional is expressed.
        var terminal = optional.GuardEntries!.Last();
        Assert.Equal(-1, terminal.GuardPlanIndex);
        Assert.Equal(epsilonProd, terminal.ProdIndex);
    }

    // spec: RDPG-ANALYSIS-013(4)
    [Fact]
    public void OnlyUnguardedProductionsStillConflict()
    {
        // One guarded and one unguarded production claiming A is not a conflict.
        var (resolved, _, resolvedInterner) = TestPipelineHelpers.ParseLowerAndAnalyze(GuardedChoice);
        var resolvedDiags = new DiagSink();
        new ConflictPlanner(resolved, resolvedDiags, resolvedInterner, emitDiagnostics: true).BuildDecisionPlans();
        Assert.DoesNotContain(resolvedDiags.Items, d => d.Code == "LL_CONFLICT");

        // Two unguarded productions claiming A still are.
        var conflicting = Tokens + """
            @ll {
              Start @start = G | P | Q ;
              G @guard { @any($B) } = $A, $B ;
              P = $A, $C ;
              Q = $A, $A ;
            }
            """;
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = conflicting.AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner);
        var model = new GrammarPipeline(interner, diags).Lower(parser.Parse());
        new AnalysisPipeline(interner, diags).Analyze(model);

        Assert.Contains(diags.Items, d => d.Code == "LL_CONFLICT");
    }

    // spec: RDPG-ANALYSIS-013(1)
    [Fact]
    public void ANullableGuardedRuleCannotGateAnAlternative()
    {
        var source = Tokens + """
            @ll {
              Start @start = G | P ;
              G @guard { @any($B) } = [ $A ] ;
              P = $C ;
            }
            """;
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner);
        var model = new GrammarPipeline(interner, diags).Lower(parser.Parse());
        new AnalysisPipeline(interner, diags).Analyze(model);

        Assert.Contains(diags.Items, d => d.Code == "GUARD_NULLABLE_RULE");
    }

    // spec: RDPG-ANALYSIS-008(1), RDPG-ANALYSIS-008(2)
    [Fact]
    public void ALiveRuleGuardRetainsItsPlanForEmission()
    {
        var (model, _, _) = TestPipelineHelpers.ParseLowerAndAnalyze(GuardedChoice);

        var guardedRule = model.RuleGuardPlans.Single();
        Assert.Contains(guardedRule.Value, model.GuardRequiredPlans);
    }

    // A guard may trial-parse a rule that no production reaches and that carries
    // a guard of its own: here `Follow`, which only `G`'s guard names. The trial
    // copy of `End`'s decision consults that guard, so it needs a plan.
    // spec: RDPG-ANALYSIS-008(4)
    [Fact]
    public void AGuardOnARuleOnlyATrialParseReachesIsRetained()
    {
        const string grammar = Tokens + """
            @ll {
              Start @start = G | P ;
              G @guard { @try($A, #End) } = $A, $B ;
              P = $A, $C ;
              End = Follow | $C ;
              Follow @virtual @guard { @any($B) } = ;
            }
            """;
        var (model, _, _) = TestPipelineHelpers.ParseLowerAndAnalyze(grammar);

        Assert.Equal(2, model.RuleGuardPlans.Count);
        Assert.All(model.RuleGuardPlans.Values, plan => Assert.Contains(plan, model.GuardRequiredPlans));

        // Every guard plan the parser calls is one it defines.
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(grammar);
        var called = System.Text.RegularExpressions.Regex.Matches(csharp, @"GuardPlan_(-?\d+)\(")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToArray();
        Assert.NotEmpty(called);
        Assert.All(called, id => Assert.Contains($"private bool GuardPlan_{id}(", csharp, StringComparison.Ordinal));
    }

    // A guard may trial-parse into an operator-precedence rule, which has no
    // productions of its own to build a guard-parse function from.
    // spec: RDPG-ANALYSIS-008(3)
    [Fact]
    public void AGuardReachingAnOperatorRuleGetsAGuardModeWalkOfItsOperatorTable()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = G | P ;
              G @guard { @try(#Wrapped) } = Wrapped ;
              P = $A ;
              Wrapped = $A, Expr, $C ;
              Expr @op @first($A, $B) = ;
            }
            @op Expr {
              @left 10: $B;
              Atom @atom = $A ;
            }
            """);

        // The operator rule itself, its precedence-climbing walk, and the atom it
        // bottoms out in are all emitted in guard mode.
        Assert.Contains("private bool GuardParse_Expr(ref int pos, int limitPos)", csharp, StringComparison.Ordinal);
        Assert.Contains("private bool GuardParse_Expr_bp(ref int pos, int limitPos, int minBp)", csharp, StringComparison.Ordinal);
        Assert.Contains("GuardParse_Atom(ref pos, limitPos)", csharp, StringComparison.Ordinal);

        // No guard-parse call is emitted without a matching definition.
        foreach (var name in System.Text.RegularExpressions.Regex
            .Matches(csharp, @"GuardParse_(\w+)\(ref pos")
            .Select(m => m.Groups[1].Value)
            .Distinct())
        {
            Assert.Contains($"private bool GuardParse_{name}(ref int pos", csharp, StringComparison.Ordinal);
        }
    }

    // The emitted decision function consults the guard before the plain choice.
    // spec: RDPG-ANALYSIS-013(2)
    [Fact]
    public void TheEmittedDecisionFunctionTestsTheGuardBeforeTheFallback()
    {
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(GuardedChoice);

        var guardLine = csharp.IndexOf("if (GuardPlan_0()) return 0;", StringComparison.Ordinal);
        Assert.True(guardLine >= 0, "expected the guard to gate the guarded production");

        var fallbackLine = csharp.IndexOf("return 1;", guardLine, StringComparison.Ordinal);
        Assert.True(fallbackLine > guardLine, "expected the unguarded production to follow the guard");
    }
}
