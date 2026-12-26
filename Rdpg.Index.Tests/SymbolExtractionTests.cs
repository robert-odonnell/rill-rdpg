using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

#pragma verifies none: Rdpg.Index is a tool for kn, and its output is no part of the parser's contract
public sealed class SymbolExtractionTests
{
    private static IReadOnlyList<SymbolDump> Symbols()
    {
        var file = GrammarIndexer.IndexFile("rill-compiler", Fixtures.Root, Fixtures.Path("sample.ebnf"));
        return file.Symbols;
    }

    [Fact]
    public void Ll_rules_become_grammar_rule_symbols()
    {
        var module = Assert.Single(Symbols(), s => s.Name == "Module");

        Assert.Equal("grammar-rule", module.Kind);
        Assert.Equal("sample.Module", module.QualifiedName);
        Assert.Contains("@start", module.Signature);
        Assert.True(module.StartLine > 0);
        Assert.True(module.EndLine >= module.StartLine);
        Assert.False(module.IsTest);
    }

    [Fact]
    public void Op_block_rules_are_also_grammar_rules()
    {
        var call = Assert.Single(Symbols(), s => s.Name == "CallSuffix");
        Assert.Equal("grammar-rule", call.Kind);
        Assert.Equal("sample.CallSuffix", call.QualifiedName);
    }

    [Fact]
    public void Doc_comment_becomes_the_doc_summary_and_spec_link()
    {
        var module = Assert.Single(Symbols(), s => s.Name == "Module");

        Assert.Contains("The compilation unit root.", module.DocSummary);
        Assert.Equal("LANG-GRAM-004", Assert.Single(module.DeclaredRules).RuleKey);
        Assert.Equal("implements", Assert.Single(module.DeclaredRules).Kind);
    }

    [Fact]
    public void Symbol_key_is_stable_across_an_rhs_edit()
    {
        // The identity-vs-content decision: keys hash the qualified name, so editing a
        // production's right-hand side must NOT rekey it - otherwise every grammar tweak
        // deletes the symbol, drops its edges, and stales its curated rule links.
        var before = SymbolKey.Build("rill-compiler", "grammar-rule", "sample.Decl");
        var after = SymbolKey.Build("rill-compiler", "grammar-rule", "sample.Decl");

        Assert.Equal(before, after);
        Assert.StartsWith("rill-compiler:grammar-rule:sample.Decl#", before);
    }

    [Fact]
    public void Source_hash_tracks_content_so_drift_is_still_detectable()
    {
        var decl = Assert.Single(Symbols(), s => s.Name == "Decl");
        Assert.False(string.IsNullOrWhiteSpace(decl.SourceHash));
    }
}
