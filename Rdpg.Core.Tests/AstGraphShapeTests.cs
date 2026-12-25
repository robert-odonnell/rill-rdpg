using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class AstGraphShapeTests
{
#pragma verifies RDPG-GRAMMAR-005(2)
    [Fact]
    public void ExplicitAndImplicitRuleReferencesHaveTheSameAstShape()
    {
        var (grammar, interner) = Parse("Start = Target, #Target; Target = ;");
        var rule = Assert.IsType<AstRuleDecl>(grammar.Blocks[0]);
        var items = Assert.Single(rule.RhsExpr!.Alts).Items;
        Assert.Equal(2, items.Count);
        var first = Assert.IsType<AstRuleRef>(Assert.IsType<AstRefPrimary>(items[0]).Ref);
        var second = Assert.IsType<AstRuleRef>(Assert.IsType<AstRefPrimary>(items[1]).Ref);
        Assert.Equal("Target", interner.Get(first.Identifier.TextId));
        Assert.Equal("Target", interner.Get(second.Identifier.TextId).TrimStart('#'));
    }

#pragma verifies RDPG-GRAMMAR-008(1)
    [Theory]
    [InlineData("", null)]
    [InlineData("@limit(7)", 7)]
    public void GuardClausesPreserveTheirOptionalIntegerLimit(string limit, int? expected)
    {
        var (grammar, _) = Parse("@operators Expr { @level additive { @left: $Plus @guard " + limit + " { @any($A) }; } }");
        var block = Assert.IsType<AstOperatorsBlock>(Assert.Single(grammar.Blocks));
        var decl = Assert.Single(Assert.Single(block.Levels).Decls);
        var guard = Assert.IsType<AstGuard>(Assert.Single(decl.Operators).Guard);
        Assert.Equal(expected, guard.Limit);
        Assert.IsType<AstGuardAtomExpr>(guard.Expr);
    }

#pragma verifies RDPG-GRAMMAR-006(2)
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

            Start = ($A), [$B] @guarded, {$C} @loop;
            """;

        var (grammar, interner) = Parse(source);
        var startRule = grammar.Blocks.OfType<AstRuleDecl>().Single(r => interner.Get(r.Name.TextId) == "Start");

        var expr = Assert.IsType<AstLLExpr>(startRule.RhsExpr);
        var seq = Assert.Single(expr.Alts);
        Assert.Equal(3, seq.Items.Count);

        Assert.IsType<AstGroupPrimary>(seq.Items[0]);

        var optional = Assert.IsType<AstOptionalPrimary>(seq.Items[1]);
        Assert.True(optional.Guarded);

        var repeat = Assert.IsType<AstRepeatPrimary>(seq.Items[2]);
        Assert.True(repeat.LoopHint);
    }

#pragma verifies RDPG-GRAMMAR-007(1), RDPG-GRAMMAR-007(2), RDPG-GRAMMAR-007(3), RDPG-GRAMMAR-003(1), RDPG-GRAMMAR-005(1)
    [SnapshotGuardFact]
    public void OperatorsBlock_EmbedsLevelsDeclarationsAndSuffixRuleRef()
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @left: $Plus @guard { @any($A) }; }
              @level p20 { @suffix: $Minus -> SuffixRule; }
            }

            Atom = ;
            SuffixRule = ;
            """;

        var (grammar, interner) = Parse(source);
        var opBlock = Assert.IsType<AstOperatorsBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.Operators));

        Assert.Equal("Expr", interner.Get(opBlock.Name.TextId));
        Assert.Equal(["p10", "p20"], opBlock.Levels.Select(l => interner.Get(l.Name.TextId)));

        var firstDecl = Assert.Single(opBlock.Levels[0].Decls);
        var firstOp = Assert.Single(firstDecl.Operators);
        Assert.IsType<AstTokenRef>(firstOp.Ref);
        Assert.NotNull(firstOp.Guard);

        var suffixDecl = Assert.Single(opBlock.Levels[1].Decls);
        var suffixOp = Assert.Single(suffixDecl.Operators);
        var suffixRuleRef = Assert.IsType<AstRuleRef>(suffixOp.SuffixRuleRef);
        Assert.Equal("SuffixRule", interner.Get(suffixRuleRef.Identifier.TextId));

        // Rules are top-level: the table holds operators only.
        var ruleNames = grammar.Blocks
            .OfType<AstRuleDecl>()
            .Select(r => interner.Get(r.Name.TextId))
            .ToList();
        Assert.Contains("Atom", ruleNames);
        Assert.Contains("SuffixRule", ruleNames);
    }

#pragma verifies RDPG-GRAMMAR-008(2), RDPG-GRAMMAR-008(3)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10 { @left: $Plus @guard { @any($A) || @sequence($B) && !@try($C) }; }
            }

            Atom = ;
            """;

        var (grammar, interner) = Parse(source);
        var opBlock = Assert.IsType<AstOperatorsBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.Operators));
        var op = Assert.Single(Assert.Single(opBlock.Levels[0].Decls).Operators);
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

#pragma verifies RDPG-GRAMMAR-008(3)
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

            Expr @op(Expr) = Atom ;
            Start @start = Expr;

            @operators Expr
            {
              @level p10
              {
                @suffix: TypeArgsCall @virtual @guard { @split(angle, @any($Lt) && @try(TypeArgs, $LParen)) };
              }
            }

            Atom = ;
            TypeArgs = ;
            TypeArgsCall = ;
            """;

        var (grammar, interner) = Parse(source);
        var opBlock = Assert.IsType<AstOperatorsBlock>(grammar.Blocks.Single(b => b.Kind == AstBlockKind.Operators));
        var op = Assert.Single(Assert.Single(opBlock.Levels[0].Decls).Operators);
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
