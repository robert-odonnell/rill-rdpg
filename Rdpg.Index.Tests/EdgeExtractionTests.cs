using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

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

        Assert.Empty(file.Edges);
        Assert.Contains(file.Warnings, w => w.Contains("Missing", StringComparison.OrdinalIgnoreCase));
    }
}
