using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

#pragma verifies none: Rdpg.Index is a tool for kn, and its output is no part of the parser's contract
public sealed class EdgeExtractionTests
{
    private static FileDump File_() =>
        GrammarIndexer.IndexFile("rill-compiler", Fixtures.Root, Fixtures.Path("sample.ebnf"));

    private static string Key(string kind, string qualified) =>
        SymbolKey.Build("rill-compiler", kind, qualified);

    [Fact]
    public void Rule_to_rule_references_become_calls_edges()
    {
        var edges = File_().Edges;

        Assert.Contains(edges, e =>
            e.Kind == "calls"
            && e.SourceKey == Key("grammar-rule", "sample.Module")
            && e.TargetKey == Key("grammar-rule", "sample.Decl"));
    }

    [Fact]
    public void Rule_to_token_references_become_references_token_edges()
    {
        var edges = File_().Edges;

        Assert.Contains(edges, e =>
            e.Kind == "references-token"
            && e.SourceKey == Key("grammar-rule", "sample.Decl")
            && e.TargetKey == Key("token", "sample.@tokens.Literal.Identifier"));
    }

    [Fact]
    public void String_literal_references_resolve_to_the_token_they_spell()
    {
        var edges = File_().Edges;

        Assert.Contains(edges, e =>
            e.Kind == "references-token"
            && e.SourceKey == Key("grammar-rule", "sample.Decl")
            && e.TargetKey == Key("token", "sample.@tokens.Keyword.Class"));
    }

    [Fact]
    public void Suffix_operator_references_become_calls_edges_from_the_level()
    {
        var edges = File_().Edges;

        Assert.Contains(edges, e =>
            e.Kind == "calls"
            && e.SourceKey == Key("prec-level", "sample.@operators.Expressions.postfix")
            && e.TargetKey == Key("grammar-rule", "sample.CallSuffix"));
    }

    private static bool Has(string kind, string sourceKind, string source, string targetKind, string target) =>
        File_().Edges.Any(e =>
            e.Kind == kind
            && e.SourceKey == Key(sourceKind, source)
            && e.TargetKey == Key(targetKind, target));

    [Fact]
    public void A_token_reference_names_the_token_whose_key_it_spells()
    {
        // `Number: Num;` is referred to as `$Number`; the symbol is named by its kind.
        Assert.True(Has("references-token", "grammar-rule", "sample.Operand", "token", "sample.@tokens.Literal.Num"));
    }

    [Fact]
    public void An_operator_entry_calls_its_table()
    {
        Assert.True(Has("calls", "grammar-rule", "sample.Expr", "operator-table", "sample.@operators.Expressions"));
        Assert.True(Has("calls", "grammar-rule", "sample.Short", "operator-table", "sample.@operators.Expressions"));
    }

    [Fact]
    public void A_table_declares_each_of_its_levels()
    {
        foreach (var level in new[] { "additive", "multiplicative", "postfix" })
        {
            Assert.True(Has(
                "declares", "operator-table", "sample.@operators.Expressions",
                "prec-level", $"sample.@operators.Expressions.{level}"));
        }
    }

    [Fact]
    public void An_entrys_attach_and_below_reference_the_levels_they_name()
    {
        Assert.True(Has("references-level", "grammar-rule", "sample.Tail", "prec-level", "sample.@operators.Expressions.multiplicative"));
        Assert.True(Has("references-level", "grammar-rule", "sample.Short", "prec-level", "sample.@operators.Expressions.postfix"));
    }

    [Fact]
    public void A_rules_attach_references_its_level()
    {
        Assert.True(Has("references-level", "grammar-rule", "sample.Lambda", "prec-level", "sample.@operators.Expressions.additive"));
    }

    [Fact]
    public void An_over_references_the_level_it_holds_the_left_operand_to()
    {
        Assert.True(Has(
            "references-level", "prec-level", "sample.@operators.Expressions.multiplicative",
            "prec-level", "sample.@operators.Expressions.additive"));
    }

    [Fact]
    public void An_entrys_except_names_the_tokens_and_suffix_rules_it_drops()
    {
        Assert.True(Has("excepts", "grammar-rule", "sample.Short", "token", "sample.@tokens.Punctuation.Star"));
        Assert.True(Has("excepts", "grammar-rule", "sample.Tail", "grammar-rule", "sample.IndexSuffix"));
        Assert.False(Has("calls", "grammar-rule", "sample.Tail", "grammar-rule", "sample.IndexSuffix"));
    }

    [Fact]
    public void Edges_are_deduplicated_within_a_file()
    {
        var edges = File_().Edges
            .Select(e => (e.SourceKey, e.TargetKey, e.Kind))
            .ToList();

        Assert.Equal(edges.Count, edges.Distinct().Count());
    }

    [Fact]
    public void Every_edge_target_resolves_to_a_symbol_declared_in_the_same_file()
    {
        var file = File_();
        var keys = file.Symbols.Select(s => s.SymbolKey).ToHashSet(StringComparer.Ordinal);

        Assert.All(file.Edges, e => Assert.Contains(e.TargetKey, keys));
        Assert.All(file.Edges, e => Assert.Contains(e.SourceKey, keys));
    }

    [Fact]
    public void Unresolvable_references_warn_instead_of_emitting_a_dangling_edge()
    {
        var file = GrammarIndexer.IndexFile(
            "rill-compiler", Fixtures.Root, Fixtures.Path("dangling-ref.ebnf"));

        Assert.DoesNotContain(file.Edges, e => e.Kind == "calls");
        Assert.Contains(file.Warnings, w => w.Contains("Missing", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void An_unresolved_name_warns_once_however_often_it_is_used()
    {
        var file = GrammarIndexer.IndexFile(
            "rill-compiler", Fixtures.Root, Fixtures.Path("dangling-ref.ebnf"));

        Assert.Single(file.Warnings, w => w.Contains("'Missing'", StringComparison.Ordinal));
    }
}
