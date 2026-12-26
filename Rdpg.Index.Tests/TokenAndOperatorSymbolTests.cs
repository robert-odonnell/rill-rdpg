using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

#pragma verifies none: Rdpg.Index is a tool for kn, and its output is no part of the parser's contract
public sealed class TokenAndOperatorSymbolTests
{
    private static IReadOnlyList<SymbolDump> Symbols() =>
        GrammarIndexer.IndexFile("rill-compiler", Fixtures.Root, Fixtures.Path("sample.ebnf")).Symbols;

    [Fact]
    public void Token_groups_become_symbols_with_a_count_signature()
    {
        var keyword = Assert.Single(Symbols(), s => s.Kind == "token-group" && s.Name == "Keyword");

        Assert.Equal("sample.@tokens.Keyword", keyword.QualifiedName);
        Assert.Contains("2 tokens", keyword.Signature);
    }

    [Fact]
    public void Each_token_definition_becomes_its_own_symbol_named_by_kind()
    {
        var cls = Assert.Single(Symbols(), s => s.Kind == "token" && s.Name == "Class");

        Assert.Equal("sample.@tokens.Keyword.Class", cls.QualifiedName);
        Assert.Contains("\"class\"", cls.Signature);
    }

    [Fact]
    public void Ident_keyed_token_definitions_are_also_emitted()
    {
        var ident = Assert.Single(Symbols(), s => s.Kind == "token" && s.Name == "Identifier");
        Assert.Equal("sample.@tokens.Literal.Identifier", ident.QualifiedName);
    }

    [Fact]
    public void Split_declarations_become_symbols()
    {
        var split = Assert.Single(Symbols(), s => s.Kind == "split-decl");
        Assert.Equal("angle", split.Name);

        // The composite token discriminates the qualified name: one mode can be declared once per
        // composite it splits (the real Rill.ebnf declares `angle` three times).
        Assert.Equal("sample.@split.angle.>>", split.QualifiedName);
    }

    [Fact]
    public void Levels_become_symbols_named_by_table_and_level()
    {
        var additive = Assert.Single(Symbols(), s => s.Kind == "prec-level" && s.Name == "Expressions@additive");
        Assert.Equal("sample.@operators.Expressions.additive", additive.QualifiedName);
    }

    [Fact]
    public void A_level_with_several_declarations_is_one_symbol()
    {
        // Level names are unique in a grammar, so each level has one qualified name.
        var levels = Symbols()
            .Where(s => s.Kind == "prec-level")
            .Select(s => s.QualifiedName)
            .OrderBy(q => q, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "sample.@operators.Expressions.additive",
                "sample.@operators.Expressions.multiplicative",
                "sample.@operators.Expressions.postfix",
            ],
            levels);
    }

    [Fact]
    public void Operator_tables_become_symbols_that_count_their_levels()
    {
        var table = Assert.Single(Symbols(), s => s.Kind == "operator-table");

        Assert.Equal("Expressions", table.Name);
        Assert.Equal("sample.@operators.Expressions", table.QualifiedName);
        Assert.Equal("@operators Expressions { 3 levels }", table.Signature);
    }

    [Fact]
    public void A_declaration_ends_at_its_own_last_token_not_at_the_next_ones_comment()
    {
        // rdpg spans run to the next token's start, which takes in the comment that leads the
        // next declaration.
        var additive = Assert.Single(Symbols(), s => s.Name == "Expressions@additive");
        Assert.Equal(additive.StartLine, additive.EndLine);
        Assert.Equal("@level additive { @left: \"+\"; }", additive.Signature);

        var decl = Assert.Single(Symbols(), s => s.Name == "Decl");
        Assert.Equal(decl.StartLine, decl.EndLine);
        Assert.Equal("Decl = \"class\", $Identifier | \"fn\", $Identifier ;", decl.Signature);
    }

    [Fact]
    public void A_single_line_declaration_reports_one_line()
    {
        // Guards the span trimming: rdpg spans run to the next token's start, so an untrimmed
        // one-line token definition reports EndLine = StartLine + 1.
        var cls = Assert.Single(Symbols(), s => s.Kind == "token" && s.Name == "Class");
        Assert.Equal(cls.StartLine, cls.EndLine);
    }

    [Fact]
    public void Every_symbol_key_in_a_file_is_unique()
    {
        var keys = Symbols().Select(s => s.SymbolKey).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }
}
