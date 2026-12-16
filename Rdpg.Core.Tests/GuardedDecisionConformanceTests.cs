using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;
using Rdpg.Planning.Plan;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GuardedDecisionConformanceTests
{
    private const string Tokens =
        "@tokens { Special { EndOfInput: EndOfInput; } Main { Identifier: Identifier; A: A; B: B; C: C; D: D; } } ";

    // spec: RDPG-GRAMMAR-006(1), RDPG-GRAMMAR-010(1), RDPG-ANALYSIS-013(5)
    [Fact]
    public void AVirtualRuleClaimsNoTokenAndItsGuardDecidesAnyOther()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Eos, $B ;
              Eos = $A | Implicit ;
              Implicit @virtual @guard { @any($B) } = ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var plan = PlanFor(model, interner, "Eos");
        Assert.Equal(LLDecisionKind.Guarded, plan.Kind);
        Assert.Equal(0, Assert.Single(plan.Entries).ProdIndex);
        var virtualEntry = Assert.Single(plan.GuardEntries!);
        Assert.Equal(-1, virtualEntry.Lookahead.Value);
        Assert.Equal(1, virtualEntry.ProdIndex);
        Assert.True(virtualEntry.GuardPlanIndex >= 0);

        // The empty body is the empty string, so the rule has a production.
        Assert.Contains(model.BnfRules, rule => interner.Get(model.Rules[rule.Rule.Value].NameTextId) == "Implicit");
    }

    // spec: RDPG-GRAMMAR-010(1)
    [Fact]
    public void AVirtualRuleWithoutAGuardIsAnError()
    {
        var (_, diagnostics, _) = Analyze("@ll { Start @start = Implicit, $A ; Implicit @virtual = ; }");
        Assert.Contains(diagnostics.Items, d => d.Code == "VIRTUAL_RULE_UNGUARDED" && d.Severity == DiagSeverity.Error);
    }

    // spec: RDPG-GRAMMAR-008(3), RDPG-GRAMMAR-008(4), RDPG-RECOVERY-013(4)
    [Fact]
    public void NewlineIsAGuardAtomTheRuntimeAnswers()
    {
        const string grammar = Tokens + """
            @ll
            {
              Start @start = [ SameLine ], $B ;
              SameLine @guard { !@newline } = $A ;
            }
            """;

        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(grammar);
        Assert.Contains("return GuardNewlineBefore(basePos);", csharp, StringComparison.Ordinal);
    }

    // spec: RDPG-GRAMMAR-008(3), RDPG-GRAMMAR-008(4)
    [Fact]
    public void TryAcceptsAParenthesisedAlternativeAsOneArgument()
    {
        var (model, diagnostics, _) = Analyze("""
            @ll
            {
              Start @start = G | $A, $D ;
              G @guard { @try($A, ( $B | $C )) } = $A, ( $B | $C ) ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var tryAtom = FindAtoms(model.GuardPlans.Single().Root).Single();
        Assert.Equal(Rdpg.Core.Ast.AstGuardAtomKind.Try, tryAtom.Kind);
        var group = tryAtom.Args[1];
        Assert.Equal(GuardArgKind.Pattern, group.Kind);
        var backing = model.Patterns[group.Id].BackingRule.Value;
        Assert.Equal(2, model.BnfRules.Single(rule => rule.Rule.Value == backing).Productions.Count);

        var (_, anyDiagnostics, _) = Analyze("@ll { Start @start = G ; G @guard { @any(( $B | $C )) } = $A ; }");
        Assert.Contains(anyDiagnostics.Items, d => d.Code == "GUARD_REF_BAD");
    }

    // spec: RDPG-GRAMMAR-005(4)
    [Fact]
    public void AnLLRuleReachesARuleDeclaredInsideAnOperatorBlockByName()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Expr, Pair ;
              Expr @op @first($Identifier) = ;
            }
            @op Expr
            {
              @left 10: $A;
              Atom @atom = $Identifier ;
              Pair = $B, $C ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var start = model.BnfRules.Single(rule => interner.Get(model.Rules[rule.Rule.Value].NameTextId) == "Start");
        var pair = start.Productions[0].Symbols[1].Id;
        Assert.Equal("Pair", interner.Get(model.Rules[pair].NameTextId));
        Assert.Equal(RuleScope.OPLocal, model.Rules[pair].Scope);

        var (_, ambiguous, _) = Analyze("""
            @ll
            {
              Start @start = X, Y, Pair ;
              X @op @first($Identifier) = ;
              Y @op @first($Identifier) = ;
            }
            @op X { @left 10: $A; Atom @atom = $Identifier ; Pair = $B ; }
            @op Y { @left 10: $A; Atom @atom = $Identifier ; Pair = $C ; }
            """);
        Assert.Contains(ambiguous.Items, d => d.Code == "REF_AMBIG_RULE");
    }

    // spec: RDPG-GRAMMAR-005(1), RDPG-GRAMMAR-005(4)
    [Fact]
    public void AHashReferenceInsideAnOperatorBlockNamesTheSameRuleAsABareOne()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Expr ;
              Expr @op @first($Identifier) = ;
              Shared = $C ;
            }
            @op Expr
            {
              @left 10: $A;
              Atom @atom = $Identifier, #Pair, #Shared ;
              Pair = $B ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var atom = model.BnfRules.Single(rule => interner.Get(model.Rules[rule.Rule.Value].NameTextId) == "Atom");
        var names = atom.Productions[0].Symbols.Skip(1).Select(symbol => interner.Get(model.Rules[symbol.Id].NameTextId));
        Assert.Equal(["Pair", "Shared"], names);
    }

    // spec: RDPG-GRAMMAR-012(1), RDPG-GRAMMAR-014(1)
    [Theory]
    [InlineData("@sealed(5)", "SEALED_ARG_COUNT")]
    [InlineData("@leveled(5)", "LEVELED_ARG_COUNT")]
    public void AnArgumentToAnAttributeThatTakesNoneIsAnError(string attribute, string code)
    {
        var (_, diagnostics, _) = Analyze($$"""
            @ll { Start @start = Expr ; Expr @op {{attribute}} @first($Identifier) = ; }
            @op Expr { @left 10: $A; Atom @atom = $Identifier ; }
            """);

        Assert.Contains(diagnostics.Items, d => d.Code == code && d.Severity == DiagSeverity.Error);
    }

    // spec: RDPG-ANALYSIS-004(2)
    [Fact]
    public void AnOptionalOverSeveralAlternativesEntersWhicheverClaimsTheToken()
    {
        var (model, diagnostics, interner) = Analyze("@ll { Start @start = Tail, $A ; Tail = [ $A | $B ], $B | $C ; }");

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var optional = model.LLDecisionPlans.Single(plan =>
            interner.Get(model.Rules[plan.Rule.Value].NameTextId).Contains("_opt_", StringComparison.Ordinal));
        Assert.Equal(LLDecisionKind.GuardedOptional, optional.Kind);
        Assert.Equal([0, 1], optional.Entries.OrderBy(e => e.Lookahead.Value).Select(e => e.ProdIndex));
    }

    // spec: RDPG-ANALYSIS-015(1), RDPG-ANALYSIS-015(2)
    [Fact]
    public void ALeadingLookaheadRuleIsTriedBeforeTheUnconditionalChoice()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Plain | Pair ;
              Plain = $A, $B ;
              Pair @ll(2) = $A, $C ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var plan = PlanFor(model, interner, "Start");
        Assert.Equal(LLDecisionKind.Guarded, plan.Kind);
        var chain = plan.GuardEntries!.ToList();
        Assert.Equal(2, chain.Count);
        Assert.Equal(1, chain[0].ProdIndex);
        Assert.Equal("C", TokenName(model, interner, Assert.Single(Assert.Single(chain[0].Continuations!))));
        Assert.Equal((-1, 0), (chain[1].GuardPlanIndex, chain[1].ProdIndex));
        Assert.Null(chain[1].Continuations);
    }

    // spec: RDPG-ANALYSIS-015(1)
    [Fact]
    public void AGuardReachedThroughALeadingRuleDecidesTheTokenItClaims()
    {
        var (model, diagnostics, interner) = Analyze("""
            @ll
            {
              Start @start = Wrapper | $A, $C ;
              Wrapper = Guarded | $D ;
              Guarded @guard { @try($A, $B) } = $A, $B ;
            }
            """);

        Assert.DoesNotContain(diagnostics.Items, d => d.Severity == DiagSeverity.Error);
        var chain = PlanFor(model, interner, "Start").GuardEntries!.ToList();
        Assert.Equal(model.RuleGuardPlans.Values.Single(), chain[0].GuardPlanIndex);
        Assert.Equal(0, chain[0].ProdIndex);
        Assert.Equal((-1, 1), (chain[1].GuardPlanIndex, chain[1].ProdIndex));
    }

    // spec: RDPG-ANALYSIS-015(2), RDPG-ANALYSIS-004(4)
    [Fact]
    public void OnlyTheTokensConditionsCannotSettleAreReportedAsConflicts()
    {
        var (_, diagnostics, _) = Analyze("""
            @ll
            {
              Start @start = P | Q | R ;
              P = $A | $C ;
              Q @ll(2) = $A, $B ;
              R = $C ;
            }
            """);

        var error = Assert.Single(diagnostics.Items, d => d.Code == "LL_CONFLICT");
        Assert.Contains("lookahead(s): C.", error.Message, StringComparison.Ordinal);
    }

    // spec: RDPG-ANALYSIS-013(6)
    [Fact]
    public void AnOptionalThatAGuardDecidesKeepsAFunctionThatConsultsIt()
    {
        const string grammar = Tokens + """
            @ll
            {
              Start @start = [ SameLine ], $A ;
              SameLine @guard { @any($B) } = $A ;
            }
            """;
        var (model, plan, _, interner) = TestPipelineHelpers.BuildParserProgramFromGrammar(grammar);

        var optionalRule = model.OptionalRules.Single();
        var function = Assert.Single(plan.Functions, f => f.Rule.Value == optionalRule);
        var dispatch = Assert.Single(function.Ops.OfType<PlanDispatch>());
        Assert.Equal(PlanDispatchKind.Guarded, dispatch.Plan.Kind);
        Assert.Equal(PlanNoMatchActionKind.None, dispatch.NoMatch.Kind);

        var optionalName = interner.Get(model.Rules[optionalRule].NameTextId);
        Assert.Contains($"Parse_{optionalName}()", TestPipelineHelpers.GenerateParserProgramCSharp(grammar), StringComparison.Ordinal);
    }

    // spec: RDPG-ANALYSIS-013(7)
    [Fact]
    public void AnInlinedOptionalStartsWithTokensOnlyAGuardedCandidateClaims()
    {
        // `[ Init ]` is inlined as a start-set test; `Init` takes $B only through
        // its guarded leading rule, and that token must still enter it.
        var csharp = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll
            {
              Start @start = $C, [ Init ], $D, $EndOfInput ;
              Init = Decl | $A ;
              Decl @guard { @any($B) } = $B, $A ;
            }
            """);

        var test = csharp.IndexOf("Expect(TokenKind.C);", StringComparison.Ordinal);
        var startSet = csharp[test..].Split('\n')[1];
        Assert.Matches(@"if \(InSet\(PeekKind\(0\), kTokSet_\d+\)\)", startSet);
        var setName = System.Text.RegularExpressions.Regex.Match(startSet, @"kTokSet_\d+").Value;
        var set = csharp.Split('\n').Single(line => line.Contains($"TokenKind[] {setName} =", StringComparison.Ordinal));
        Assert.Contains("TokenKind.A", set, StringComparison.Ordinal);
        Assert.Contains("TokenKind.B", set, StringComparison.Ordinal);
    }

    // spec: RDPG-ANALYSIS-005(3)
    [Fact]
    public void ARepeatWhoseSeparatorIsAChoiceSplitsOnTwoTokens()
    {
        var (model, plan, _, interner) = TestPipelineHelpers.BuildParserProgramFromGrammar(Tokens + """
            @ll
            {
              Start @start = $A, List, $D ;
              List = $B, { ( $C | $A ), $B }@loop, [ $C | $A ] ;
            }
            """);

        var loop = Assert.Single(plan.Functions.SelectMany(function => function.Ops.OfType<PlanLoop>()));
        Assert.Empty(loop.BodyEntries);

        // A separator followed by an element continues; one followed by the end
        // of the list is the trailing separator, left for the optional after it.
        string Names(PlanDecisionLookaheadEntry entry) =>
            string.Join(" ", entry.Lookahead.Select(token => TokenName(model, interner, token)));
        Assert.Equal(["A B", "C B"], loop.BodyLookaheadEntries.Select(Names).Order());
        Assert.Equal(["A D", "C D", "D"], loop.ExitLookaheadEntries.Select(Names).Order());
    }

    private static IEnumerable<GuardAtomPlan> FindAtoms(GuardExpr expr) => expr switch
    {
        GuardAtomExpr atom => [atom.Atom],
        GuardAndExpr and => and.Children.SelectMany(FindAtoms),
        GuardOrExpr or => or.Children.SelectMany(FindAtoms),
        GuardNotExpr not => FindAtoms(not.Child),
        GuardSplitExpr split => FindAtoms(split.Child),
        _ => []
    };

    private static string TokenName(GrammarModel model, StringInterner interner, TokenId token) =>
        interner.Get(model.Tokens[token.Value].KindNameTextId);

    private static LLDecisionPlan PlanFor(GrammarModel model, StringInterner interner, string ruleName) =>
        model.LLDecisionPlans.Single(plan => interner.Get(model.Rules[plan.Rule.Value].NameTextId) == ruleName);

    private static (GrammarModel Model, DiagSink Diagnostics, StringInterner Interner) Analyze(string grammar)
    {
        var interner = new StringInterner();
        var diagnostics = new DiagSink();
        var source = (Tokens + grammar).AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(source, interner)), source, diagnostics, interner);
        var model = new GrammarPipeline(interner, diagnostics).Lower(parser.Parse());
        new AnalysisPipeline(interner, diagnostics).Analyze(model);

        // Analysis reports conflicts but discards the plans it built doing so.
        new ConflictPlanner(model, new DiagSink(), interner, emitDiagnostics: false).BuildDecisionPlans();
        return (model, diagnostics, interner);
    }
}
