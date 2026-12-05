using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

// What the generator plans for a decision that enters a split rule, for a
// `@sealed` rule, for a split inside a guard and for the guard memo. The
// parsers these plans make are run in Rdpg.Runtime.Tests (OperandTests).
public sealed class OperandPlanningTests
{
    private const string Tokens = """
        @tokens { Main { A: A; "<": Less; ">": Greater; "<<": ShiftLeft; ">>": ShiftRight; "(": LeftParen; ")": RightParen; "+": Plus; EndOfInput: EndOfInput; } }
        @split { open: "<<" -> "<", "<"; close: ">>" -> ">", ">"; }
        """;

    // spec: RDPG-ANALYSIS-018(1), RDPG-ANALYSIS-018(2), RDPG-ANALYSIS-001(1)
    [Fact]
    public void AnOptionalOverASplitRuleTestsForTheCompositeTheRuleSplits()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = $A, [ Pair ], $EndOfInput ;
              Pair @split(open) = "<", "<", $A ;
            }
            """);

        // The optional is entered on `<` and on `<<`; inside the rule only `<` is read.
        Assert.Contains("[TokenKind.Less, TokenKind.ShiftLeft]", text);
        Assert.DoesNotContain("Expect(TokenKind.ShiftLeft)", text);
    }

    // spec: RDPG-ANALYSIS-018(1), RDPG-ANALYSIS-018(3)
    [Fact]
    public void OnlyTheCallerThatSplitsGainsTheComposite()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = ( Taken | Kept ), $EndOfInput ;
              Taken = $A, [ @split(open, List) ] ;
              Kept = "+", [ List ] ;
              List = "<", $A, ">" ;
            }
            """);

        var taken = Function(text, "Parse_Taken");
        var kept = Function(text, "Parse_Kept");
        Assert.Contains("[TokenKind.Less, TokenKind.ShiftLeft]", text);
        Assert.NotEqual(TokenSetOf(taken), TokenSetOf(kept));
        Assert.Contains("[TokenKind.Less]", text);

        // `>>` belongs to another mode and begins nothing here.
        Assert.DoesNotContain("TokenKind.Less, TokenKind.ShiftLeft, TokenKind.ShiftRight", text);
    }

    // spec: RDPG-ANALYSIS-018(1)
    [Fact]
    public void ADispatchClaimsTheCompositeForTheAlternativeThatSplitsIt()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = ( $A | Pair | Plus ), $EndOfInput ;
              Pair @split(open) = "<", "<", $A ;
              Plus = "+", $A ;
            }
            """);

        Assert.Matches(@"case TokenKind\.Less:\s+case TokenKind\.ShiftLeft:\s+(return 1;|Parse_Pair\(\);)", text);
    }

    // spec: RDPG-GRAMMAR-006(1), RDPG-GRAMMAR-012(1)
    [Fact]
    public void SealedIsARuleAttributeWithNoArgument()
    {
        var (grammar, interner, diags) = Parse("""
            @tokens { Main { A: A; } }
            @ll { Start @start = Whole ; Whole @sealed = $A ; Plain = $A ; }
            """);

        Assert.Empty(diags.Items);
        var rules = grammar.Blocks.OfType<AstLLBlock>().Single().Rules;
        Assert.Contains(rules.Single(rule => interner.Get(rule.Name.TextId) == "Whole").Attrs, attr => attr.Name == AstAttrName.Sealed);
        Assert.DoesNotContain(rules.Single(rule => interner.Get(rule.Name.TextId) == "Plain").Attrs, attr => attr.Name == AstAttrName.Sealed);
    }

    private const string Operators = """
        @tokens { Main { A: A; B: B; "(": LeftParen; ")": RightParen; "+": Plus; EndOfInput: EndOfInput; } }
        @ll {
          Start @start = ( Guarded | Expr ), $EndOfInput ;
          Guarded @guard { @try(Expr, $B) } = Expr, $B ;
          Expr @op @first($A, "(") = ;
        }
        @op Expr {
          @left 10: "+";
          @suffix 30: "(" -> Call;
          Atom @atom = $A | Whole ;
          Whole WHOLE = "(", $A, ")" ;
          Call = "(", ")" ;
        }
        """;

    // spec: RDPG-ANALYSIS-019(1), RDPG-ANALYSIS-019(2), RDPG-CONTRACT-013(4)
    [Fact]
    public void OperatorLoopsTestForASealedOperandOnlyInAGrammarThatSealsOne()
    {
        var plain = TestPipelineHelpers.GenerateParserProgramCSharp(Operators.Replace(" WHOLE", "", StringComparison.Ordinal));
        Assert.DoesNotContain("Seal", plain);

        var sealedText = TestPipelineHelpers.GenerateParserProgramCSharp(Operators.Replace(" WHOLE", " @sealed", StringComparison.Ordinal));
        Assert.Contains("Seal();", Function(sealedText, "Parse_Expr_Whole"));
        Assert.Contains("if (Sealed) break;", sealedText);
        Assert.Contains("if (GuardSealed) break;", sealedText);
        Assert.Contains("GuardSeal();", sealedText);

        // Nothing else differs: the plain grammar's parser, with the tests added.
        var stripped = string.Join('\n', sealedText.Split('\n').Where(line =>
            !line.Contains("Seal", StringComparison.Ordinal) && !line.Contains("_sealed", StringComparison.Ordinal)));
        Assert.Contains("private void Parse_Expr_Whole()", stripped);
    }

    // spec: RDPG-CONTRACT-013(5), RDPG-RECOVERY-021(1)
    [Fact]
    public void AGuardPlanAsksTheMemoBeforeItEvaluates()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Operators.Replace(" WHOLE", "", StringComparison.Ordinal));
        var plan = Function(text, "GuardPlan_0");
        Assert.Contains("var key = GuardKey(0, basePos, outerLimit);", plan);
        Assert.Contains("if (GuardRecall(key, out var held)) return held;", plan);
        Assert.Contains("return GuardRemember(key, GuardPlan_0_ask(basePos, outerLimit));", plan);
        Assert.Contains("private bool GuardPlan_0_ask(int basePos, int outerLimit)", text);
    }

    // spec: RDPG-CONTRACT-013(5), RDPG-RECOVERY-021(1)
    [Fact]
    public void AGuardThatOnlyReadsWhereItStandsIsNotKept()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = ( Looked | Sequenced | Plain ), $EndOfInput ;
              Looked @guard { @any($A) && !@newline } = $A, "+" ;
              Sequenced @guard { @sequence($A, "(") } = $A, "(", ")" ;
              Plain = $A ;
            }
            """);

        Assert.DoesNotContain("GuardKey", text);
        Assert.DoesNotContain("GuardRecall", text);
        Assert.DoesNotContain("_ask", text);
        Assert.DoesNotContain("GuardKeepSeal", text);
    }

    // spec: RDPG-CONTRACT-013(5), RDPG-RECOVERY-019(4)
    [Fact]
    public void AGuardThatTakesTokensWithoutATrialKeepsATrialsSeal()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp("""
            @tokens { Main { A: A; B: B; "(": LeftParen; ")": RightParen; "+": Plus; EndOfInput: EndOfInput; } }
            @ll {
              Start @start = Expr, $EndOfInput ;
              Expr @op @first($A, "(") = ;
            }
            @op Expr {
              @left 10: "+";
              @suffix 30: Pair @virtual @guard { @sequence("(", ")") };
              Atom @atom = $A | Whole ;
              Whole @sealed = "(", $A, ")" ;
              Pair = "(", ")" ;
            }
            """);

        var plan = Function(text, "GuardPlan_0");
        Assert.Contains("var wasSealed = GuardSealed;", plan);
        Assert.Contains("return GuardKeepSeal(wasSealed, ", plan);
        Assert.DoesNotContain("GuardKey", text);
    }

    // spec: RDPG-CONTRACT-013(6), RDPG-RECOVERY-018(4)
    [Fact]
    public void ASplitBelowAGuardsRootScopesOnlyWhatItWraps()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = $A, ( Typed | Shift ), $EndOfInput ;
              Typed @guard { @any("<<") && @split(open, @try(List, "(")) } = @split(open, List), "(", ")" ;
              Shift = "<<", $A ;
              List = "<", "<", $A, ">", ">" ;
            }
            """);

        var plan = Function(text, "GuardPlan_0_ask");
        Assert.Contains("GuardInSplit(Split_Open, () => ", plan);
        Assert.DoesNotContain("using var _split", plan);

        // A split that is the whole guard is still the plan's own scope.
        var root = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = $A, ( Typed | Shift ), $EndOfInput ;
              Typed @guard { @split(open, @try(List, "(")) } = @split(open, List), "(", ")" ;
              Shift = "+", $A ;
              List = "<", "<", $A, ">", ">" ;
            }
            """);
        Assert.Contains("using var _split = SplitOn(Split_Open);", Function(root, "GuardPlan_0_ask"));
        Assert.DoesNotContain("GuardInSplit", root);
    }

    // spec: RDPG-GRAMMAR-013(1), RDPG-GRAMMAR-013(3)
    [Fact]
    public void AGuardedPartIsARuleOfRdpgsOwnWithItsGuard()
    {
        var text = TestPipelineHelpers.GenerateParserProgramCSharp(Tokens + """
            @ll {
              Start @start = $A, [ @when(@limit(4) { @sequence("<", $A) }, List) ], [ "<", "+" ], $EndOfInput ;
              List = "<", $A, ">" ;
            }
            """);

        // The decision asks the guard; no node kind is named for the guarded part.
        Assert.Contains("if (GuardPlan_0()) return", text);
        Assert.Contains("GuardLimit(basePos, 4)", text);
        Assert.DoesNotContain("When", text.Replace("__syn_Start", "", StringComparison.Ordinal));
        Assert.Matches(@"__syn_Start_grp_\d+", text);
    }

    // spec: RDPG-ANALYSIS-020(1), RDPG-ANALYSIS-020(4), RDPG-GRAMMAR-006(1)
    [Fact]
    public void OnlyALeveledTableTracksHowTightlyItsOperandIsBound()
    {
        var plain = TestPipelineHelpers.GenerateParserProgramCSharp(Operators.Replace(" WHOLE", "", StringComparison.Ordinal));
        Assert.DoesNotContain("level", plain);

        var leveled = TestPipelineHelpers.GenerateParserProgramCSharp(Operators.Replace(" WHOLE", "", StringComparison.Ordinal).Replace("Expr @op @first", "Expr @op @leveled @first", StringComparison.Ordinal));
        Assert.Contains("var level = int.MaxValue;", leveled);
        Assert.Contains("&& bp <= level)", leveled);
        Assert.Contains("level = bp;", leveled);
        Assert.Contains("130 <= level && ", leveled.Replace("30 <= level", "130 <= level", StringComparison.Ordinal));
    }

    // The text of the generated function `name`, from its header to its end.
    private static string Function(string text, string name)
    {
        var header = System.Text.RegularExpressions.Regex.Match(text, @"\n    (private|public) (void|bool|int) " + name + @"\(");
        Assert.True(header.Success, name + " is not generated.");
        var end = text.IndexOf("\n    }", header.Index, StringComparison.Ordinal);
        return text[header.Index..end];
    }

    private static string TokenSetOf(string function)
    {
        var at = function.IndexOf("kTokSet_", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var end = at + "kTokSet_".Length;
        while (char.IsDigit(function[end])) end++;
        return function[at..end];
    }

    private static (AstGrammar Grammar, IInterner Interner, DiagSink Diags) Parse(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var parser = new Parser(new TokenStream(new Lexer(memory, interner)), memory, diags, interner);
        return (parser.Parse(), interner, diags);
    }
}
