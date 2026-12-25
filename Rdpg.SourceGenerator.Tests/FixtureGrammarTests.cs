using Microsoft.CodeAnalysis;

namespace Rdpg.SourceGenerator.Tests;

// Every fixture grammar rdpg's own tests use, generated through the source
// generator into a compilation with no usings of its own: the generated code
// names everything it needs, and compiles without a warning
// (RDPG-CONTRACT-009(2), RDPG-CONTRACT-010(4)).
public sealed class FixtureGrammarTests
{
    public static TheoryData<string> Grammars() => [.. GrammarFiles()];

    private static IEnumerable<string> GrammarFiles() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "*.ebnf")
            .Order(StringComparer.Ordinal)
            .Select(path => Path.GetFileName(path));

#pragma verifies RDPG-CONTRACT-009(2), RDPG-CONTRACT-010(4), RDPG-SOURCEGEN-004(1)
    [Theory]
    [MemberData(nameof(Grammars))]
    public void TheGeneratedCodeNeedsNoConsumerUsingsAndCompilesCleanly(string grammar)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", grammar));
        var source = "[Rdpg.Runtime.RdpgParser] public sealed partial class FixtureParser { }";
        if (text.Contains("@lexer", StringComparison.Ordinal))
        {
            source += "\n[Rdpg.Runtime.RdpgLexer] public sealed partial class FixtureLexer { }";
        }

        var run = GeneratorHarness.Run(source, ("/project/" + grammar, text));

        Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.NotEmpty(run.HintNames);
        Assert.Empty(run.CompileErrors);
        var generated = run.Output.SyntaxTrees.Where(tree => tree.FilePath.EndsWith(".Rdpg.g.cs", StringComparison.Ordinal)).ToHashSet();
        Assert.Empty(run.Output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning && generated.Contains(diagnostic.Location.SourceTree!)));
    }

    // No fixture's parser makes a rule rdpg synthesised public, and between
    // them they synthesise rules that need functions of their own.
#pragma verifies RDPG-CONTRACT-010(7)
    [Fact]
    public void ARuleRdpgSynthesisesIsPrivate()
    {
        var synthetic = new List<IMethodSymbol>();
        foreach (var grammar in GrammarFiles())
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", grammar));
            var run = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser] public sealed partial class FixtureParser { }", ("/project/" + grammar, text));
            var parse = run.Output.GetTypeByMetadataName("FixtureParser")!.GetMembers()
                .OfType<IMethodSymbol>()
                .Where(method => method.Name.StartsWith("Parse_", StringComparison.Ordinal))
                .ToList();

            Assert.All(parse.Where(method => method.DeclaredAccessibility == Accessibility.Public),
                method => Assert.DoesNotContain("__syn", method.Name, StringComparison.Ordinal));
            synthetic.AddRange(parse.Where(method => method.Name.Contains("__syn", StringComparison.Ordinal)));
        }

        Assert.NotEmpty(synthetic);
        Assert.All(synthetic, method => Assert.Equal(Accessibility.Private, method.DeclaredAccessibility));
    }
}
