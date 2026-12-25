using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Rdpg.SourceGenerator.Tests;

// The pipeline runs once per grammar text, and edits that leave the grammar
// and the targets alone stop before it (RDPG-SOURCEGEN-006).
public sealed class IncrementalTests
{
    private const string Targets = """
        using Rdpg.Runtime;

        namespace Acme;

        [RdpgParser]
        public sealed partial class Parser
        {
        }

        [RdpgLexer]
        public sealed partial class Lexer
        {
        }
        """;

#pragma verifies RDPG-SOURCEGEN-006(1)
    [Theory]
    [InlineData("an unrelated file")]
    [InlineData("a member added to a target")]
    [InlineData("a target moved down the file")]
    public void AnEditThatLeavesGrammarAndTargetsAloneRebuildsNothing(string edit)
    {
        var (driver, compilation) = FirstRun(Grammar(GeneratorHarness.TinyGrammar));

        var edited = edit switch
        {
            "an unrelated file" => compilation.AddSyntaxTrees(Parse("/project/Other.cs", "namespace Acme; public static class Other { public static int One => 1; }")),
            "a member added to a target" => Replace(compilation, Targets.ReplaceLineEndings("\n").Replace("public sealed partial class Parser\n{\n}", "public sealed partial class Parser\n{\n    public int Extra => 1;\n}", StringComparison.Ordinal)),
            _ => Replace(compilation, "\n\n\n" + Targets),
        };
        var result = driver.RunGenerators(edited).GetRunResult().Results.Single();

        AssertOnly(result, TrackingNames.Build, IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged);
        AssertOnly(result, TrackingNames.Render, IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged);
    }

#pragma verifies RDPG-SOURCEGEN-006(1)
    [Fact]
    public void AGrammarEditRebuildsOnce()
    {
        var grammar = Grammar(GeneratorHarness.TinyGrammar);
        var (driver, compilation) = FirstRun(grammar);
        var edited = GeneratorHarness.TinyGrammar.Replace("\"print\": Print;", "\"print\": Print;\n    \"show\": Show;", StringComparison.Ordinal)
            .Replace("Print = \"print\", Expr", "Print = ( \"print\" | \"show\" ), Expr", StringComparison.Ordinal);

        driver = driver.ReplaceAdditionalText(grammar, Grammar(edited));
        var result = driver.RunGenerators(compilation).GetRunResult().Results.Single();

        Assert.Equal([IncrementalStepRunReason.Modified], Reasons(result, TrackingNames.Build));
        Assert.Equal([IncrementalStepRunReason.Modified], Reasons(result, TrackingNames.Render));
        Assert.Contains("Show = ", result.GeneratedSources.Single(source => source.HintName == "Acme.Parser.Rdpg.g.cs").SourceText.ToString(), StringComparison.Ordinal);
    }

    // No cached value holds a symbol, a syntax node, a location, or a
    // compilation: the model types cannot, and the pipeline assemblies do
    // not reference Roslyn at all.
#pragma verifies RDPG-SOURCEGEN-006(2)
    [Fact]
    public void CachedValuesHoldNoRoslynObjects()
    {
        Type[] forbidden = [typeof(ISymbol), typeof(SyntaxNode), typeof(SyntaxToken), typeof(Location), typeof(Compilation), typeof(SemanticModel)];
        var generator = typeof(RdpgSourceGenerator).Assembly;
        var models = generator.GetTypes().Where(type => type.Namespace == "Rdpg.SourceGenerator.Model" || type.Name == "GrammarBuild");

        foreach (var model in models)
        {
            foreach (var member in model.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(property => property.PropertyType)
                .Concat(model.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(field => field.FieldType)))
            {
                var types = member.IsGenericType ? member.GetGenericArguments().Append(member) : [member];
                Assert.DoesNotContain(types, type => forbidden.Any(roslyn => roslyn.IsAssignableFrom(type)));
            }
        }

        foreach (var pipeline in new[] { typeof(Rdpg.Core.Diag.DiagSink), typeof(Rdpg.Planning.Plan.PlanBuilder), typeof(Rdpg.Emit.CSharp.CSharpCodeGenerator) })
        {
            Assert.DoesNotContain(pipeline.Assembly.GetReferencedAssemblies(), name => name.Name!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
        }
    }

    private static (GeneratorDriver Driver, Compilation Compilation) FirstRun(AdditionalText grammar)
    {
        var compilation = GeneratorHarness.CreateCompilation([("/project/Targets.cs", Targets)]);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RdpgSourceGenerator().AsSourceGenerator()],
            additionalTexts: [grammar],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGenerators(compilation);
        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);
        Assert.Equal(2, result.GeneratedSources.Length);
        return (driver, compilation);
    }

    private static AdditionalText Grammar(string text) => new Text("/project/Tiny.ebnf", text);

    private static SyntaxTree Parse(string path, string text) =>
        CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview), path);

    private static Compilation Replace(Compilation compilation, string text)
    {
        var old = compilation.SyntaxTrees.Single(tree => tree.FilePath == "/project/Targets.cs");
        return compilation.ReplaceSyntaxTree(old, Parse("/project/Targets.cs", text));
    }

    private static IncrementalStepRunReason[] Reasons(GeneratorRunResult result, string step) =>
        [.. result.TrackedSteps[step].SelectMany(run => run.Outputs).Select(output => output.Reason)];

    private static void AssertOnly(GeneratorRunResult result, string step, params IncrementalStepRunReason[] allowed) =>
        Assert.All(Reasons(result, step), reason => Assert.Contains(reason, allowed));

    private sealed class Text(string path, string text) : AdditionalText
    {
        private readonly Microsoft.CodeAnalysis.Text.SourceText source = Microsoft.CodeAnalysis.Text.SourceText.From(text);

        public override string Path { get; } = path;

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) => source;
    }
}
