using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class AstGraphShapeTests
{
    // spec: RDPG-GRAMMAR-005(2)
    [Fact]
    public void ExplicitAndImplicitRuleReferencesHaveTheSameAstShape()
    {
        var (grammar, interner) = Parse("@ll { Start = Target, #Target; Target = ; }");
        var rule = Assert.IsType<AstLLBlock>(Assert.Single(grammar.Blocks)).Rules[0];
        var items = Assert.Single(rule.RhsExpr!.Alts).Items;
        Assert.Equal(2, items.Count);
        var first = Assert.IsType<AstRuleRef>(Assert.IsType<AstRefPrimary>(items[0]).Ref);
        var second = Assert.IsType<AstRuleRef>(Assert.IsType<AstRefPrimary>(items[1]).Ref);
        Assert.Equal("Target", interner.Get(first.Identifier.TextId));
        Assert.Equal("Target", interner.Get(second.Identifier.TextId).TrimStart('#'));
    }

    // spec: RDPG-GRAMMAR-008(1)
    [Theory]
    [InlineData("", null)]
    [InlineData("@limit(7)", 7)]
    public void GuardClausesPreserveTheirOptionalIntegerLimit(string limit, int? expected)
    {
        var (grammar, _) = Parse("@op Expr { @left 10: $Plus @guard " + limit + " { @any($A) }; Atom @atom = ; }");
        var block = Assert.IsType<AstOPBlock>(Assert.Single(grammar.Blocks));
        var item = Assert.IsType<AstOPPrecDeclItem>(block.Items[0]);
        var guard = Assert.IsType<AstGuard>(Assert.Single(item.PrecDecl.Operators).Guard);
        Assert.Equal(expected, guard.Limit);
        Assert.IsType<AstGuardAtomExpr>(guard.Expr);
    }

    // spec: RDPG-GRAMMAR-006(2)
    [SnapshotGuardFact]
    public void LlRule_EmbedsGroupOptionalRepeatChildren()
    {
        const string source = """
            @tokens
            {
              Main
              {
                A: A;
                B: B;
                C: C;
              }
            }

            @ll
            {
              Start = ($A), [$B] @guarded, {$C} @loop;
            }
            """;

        var (grammar, interner) = Parse(source);
        var llBlock = Assert.IsType<AstLLBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.LL));
        var startRule = llBlock.Rules.Single(r => interner.Get(r.Name.TextId) == "Start");

        var expr = Assert.IsType<AstLLExpr>(startRule.RhsExpr);
        var seq = Assert.Single(expr.Alts);
        Assert.Equal(3, seq.Items.Count);

        Assert.IsType<AstGroupPrimary>(seq.Items[0]);

        var optional = Assert.IsType<AstOptionalPrimary>(seq.Items[1]);
        Assert.True(optional.Guarded);

        var repeat = Assert.IsType<AstRepeatPrimary>(seq.Items[2]);
        Assert.True(repeat.LoopHint);
    }

    // spec: RDPG-GRAMMAR-007(1), RDPG-GRAMMAR-007(2), RDPG-GRAMMAR-007(3), RDPG-GRAMMAR-003(1), RDPG-GRAMMAR-005(1)
    [SnapshotGuardFact]
    public void OpBlock_EmbedsPrecDeclItemsAndSuffixRuleRef()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                Minus: Minus;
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
              @left 10: $Plus @guard { @any($A) };
              @suffix 20: $Minus -> SuffixRule;
              Atom @atom = ;
              SuffixRule = ;
            }
            """;

        var (grammar, interner) = Parse(source);
        var opBlock = Assert.IsType<AstOPBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.OP));

        Assert.Equal("Expr", interner.Get(opBlock.TargetRuleName.TextId));

        var firstPrecItem = Assert.IsType<AstOPPrecDeclItem>(opBlock.Items[0]);
        var firstOp = Assert.Single(firstPrecItem.PrecDecl.Operators);
        Assert.IsType<AstTokenRef>(firstOp.Ref);
        Assert.NotNull(firstOp.Guard);

        var suffixItem = Assert.IsType<AstOPPrecDeclItem>(opBlock.Items[1]);
        var suffixOp = Assert.Single(suffixItem.PrecDecl.Operators);
        var suffixRuleRef = Assert.IsType<AstRuleRef>(suffixOp.SuffixRuleRef);
        Assert.Equal("SuffixRule", interner.Get(suffixRuleRef.Identifier.TextId));

        var localRuleNames = opBlock.Items
            .OfType<AstOPRuleDeclItem>()
            .Select(i => interner.Get(i.RuleDecl.Name.TextId))
            .ToList();
        Assert.Contains("Atom", localRuleNames);
        Assert.Contains("SuffixRule", localRuleNames);
    }

    // spec: RDPG-GRAMMAR-008(2), RDPG-GRAMMAR-008(3)
    [SnapshotGuardFact]
    public void GuardExpression_EmbedsBooleanTreeByReferences()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                A: A;
                B: B;
                C: C;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @left 10: $Plus @guard { @any($A) || @sequence($B) && !@try($C) };
              Atom @atom = ;
            }
            """;

        var (grammar, interner) = Parse(source);
        var opBlock = Assert.IsType<AstOPBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.OP));
        var item = Assert.IsType<AstOPPrecDeclItem>(opBlock.Items[0]);
        var op = Assert.Single(item.PrecDecl.Operators);
        var guard = Assert.IsType<AstGuard>(op.Guard);

        var orExpr = Assert.IsType<AstGuardOrExpr>(guard.Expr);
        Assert.Equal(2, orExpr.Children.Count);

        var leftAtom = Assert.IsType<AstGuardAtomExpr>(orExpr.Children[0]);
        Assert.Equal(AstGuardAtomKind.Any, leftAtom.Atom.Kind);

        var andExpr = Assert.IsType<AstGuardAndExpr>(orExpr.Children[1]);
        Assert.Equal(2, andExpr.Children.Count);

        var sequenceAtom = Assert.IsType<AstGuardAtomExpr>(andExpr.Children[0]);
        Assert.Equal(AstGuardAtomKind.Sequence, sequenceAtom.Atom.Kind);

        var notExpr = Assert.IsType<AstGuardNotExpr>(andExpr.Children[1]);
        var tryAtom = Assert.IsType<AstGuardAtomExpr>(notExpr.Child);
        Assert.Equal(AstGuardAtomKind.Try, tryAtom.Atom.Kind);
    }

    // spec: RDPG-GRAMMAR-008(3)
    [SnapshotGuardFact]
    public void GuardExpression_ParsesSplitWrapperNode()
    {
        const string source = """
            @tokens
            {
              Main
              {
                Plus: Plus;
                Lt: Lt;
                LParen: LParen;
              }
            }

            @ll
            {
              Expr @op = ;
              Start @start = Expr;
            }

            @op Expr
            {
              @suffix 10: TypeArgsCall @virtual @guard { @split(angle, @any($Lt) && @try(TypeArgs, $LParen)) };
              Atom @atom = ;
              TypeArgs = ;
              TypeArgsCall = ;
            }
            """;

        var (grammar, interner) = Parse(source);
        var opBlock = Assert.IsType<AstOPBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.OP));
        var item = Assert.IsType<AstOPPrecDeclItem>(opBlock.Items[0]);
        var op = Assert.Single(item.PrecDecl.Operators);
        var guard = Assert.IsType<AstGuard>(op.Guard);

        var splitExpr = Assert.IsType<AstGuardSplitExpr>(guard.Expr);
        Assert.Equal("angle", interner.Get(splitExpr.Mode.TextId));
        Assert.IsType<AstGuardAndExpr>(splitExpr.Child);
    }

    private static (AstGrammar Grammar, StringInterner Interner) Parse(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var grammar = parser.Parse();
        Assert.DoesNotContain(diags.Items, d => d.Severity == DiagSeverity.Error);
        return (grammar, interner);
    }
}
