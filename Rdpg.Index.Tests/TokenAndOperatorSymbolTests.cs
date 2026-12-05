using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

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
    public void Precedence_levels_become_symbols_named_by_target_fixity_and_level()
    {
        var left = Assert.Single(Symbols(), s => s.Kind == "prec-level" && s.Name == "Expr@left:10");
        Assert.Equal("sample.@op.Expr.left.10", left.QualifiedName);
    }

    [Fact]
    public void Repeated_fixity_and_precedence_pairs_get_a_source_order_ordinal()
    {
        // The real Rill.ebnf declares `@suffix 120:` twice; without an ordinal both would
        // collapse onto one qualified name and one symbol key.
        var suffixes = Symbols()
            .Where(s => s.Kind == "prec-level" && s.QualifiedName.Contains(".suffix.20"))
            .Select(s => s.QualifiedName)
            .OrderBy(q => q, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["sample.@op.Expr.suffix.20", "sample.@op.Expr.suffix.20.2"], suffixes);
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
