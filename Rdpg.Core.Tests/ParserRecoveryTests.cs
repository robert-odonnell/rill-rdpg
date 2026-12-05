using Xunit;
using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;

namespace Rdpg.Core.Tests;

public sealed class ParserRecoveryTests
{
    // spec: RDPG-GRAMMAR-009(1), RDPG-CONFORM-006(3)
    [SnapshotGuardFact]
    public void ParseTokensBlock_RecoversToNextTokenGroup()
    {
        const string source = """
            @tokens
            {
              Bad
              {
                123: Kind;
              }

              Good
              {
                Identifier: TokenKind;
              }
            }

            @ll
            {
              Start = ;
            }
            """;

        var result = Parse(source);

        var tokensBlock = Assert.IsType<AstTokensBlock>(result.Grammar.Blocks.Single(b => b.Kind == AstBlockKind.Tokens));
        var groups = tokensBlock.Groups.ToList();

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => GetIdentifierText(result, g.Name) == "Bad");
        Assert.Contains(groups, g => GetIdentifierText(result, g.Name) == "Good");

        var badGroup = groups.Single(g => GetIdentifierText(result, g.Name) == "Bad");
        Assert.Empty(badGroup.Defs);

        var goodGroup = groups.Single(g => GetIdentifierText(result, g.Name) == "Good");
        Assert.Single(goodGroup.Defs);
        Assert.InRange(result.Diags.Items.Count, 1, 4);
    }

    // spec: RDPG-GRAMMAR-009(1), RDPG-CONFORM-006(3)
    [SnapshotGuardFact]
    public void ParseLLBlock_RecoversToNextRuleDeclaration()
    {
        const string source = """
            @ll
            {
              Broken = (, ;
              Good = ;
              Next = ;
            }
            """;

        var result = Parse(source);
        var llBlock = Assert.IsType<AstLLBlock>(result.Grammar.Blocks.Single(b => b.Kind == AstBlockKind.LL));
        var ruleNames = llBlock.Rules.Select(rule => GetIdentifierText(result, rule.Name)).ToList();

        Assert.DoesNotContain("Broken", ruleNames);
        Assert.Contains("Good", ruleNames);
        Assert.Contains("Next", ruleNames);
        Assert.InRange(result.Diags.Items.Count, 1, 4);
    }

    // spec: RDPG-GRAMMAR-009(1), RDPG-GRAMMAR-009(2), RDPG-CONFORM-006(3)
    [SnapshotGuardFact]
    public void ParseOPBlock_RecoversMalformedGuardAndParsesFollowingRules()
    {
        const string source = """
            @op Expr
            {
              @left 10: $Plus @guard { @any() };
              Good = ;
              Better = ;
            }
            """;

        var result = Parse(source);
        var opBlock = Assert.IsType<AstOPBlock>(result.Grammar.Blocks.Single(b => b.Kind == AstBlockKind.OP));
        var ruleNames = opBlock.Items
            .OfType<AstOPRuleDeclItem>()
            .Select(item => GetIdentifierText(result, item.RuleDecl.Name))
            .ToList();

        Assert.Contains("Good", ruleNames);
        Assert.Contains("Better", ruleNames);
        Assert.InRange(result.Diags.Items.Count, 1, 4);
    }

    private static ParseResult Parse(string source)
    {
        var interner = new StringInterner();
        var diags = new DiagSink();
        var memory = source.AsMemory();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        var parser = new Parser(tokenStream, memory, diags, interner);
        var grammar = parser.Parse();
        return new(grammar, interner, diags);
    }

    private static string GetIdentifierText(ParseResult result, AstIdentifier id)
    {
        return result.Interner.Get(id.TextId);
    }

    private readonly record struct ParseResult(AstGrammar Grammar, StringInterner Interner, DiagSink Diags);
}
