// After Horizon.Generator.Tests and Disruptor.Surface's GeneratorHarness (MIT).
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Rdpg.SourceGenerator.Tests;

// Compiles C# sources against Rdpg.Runtime, runs RdpgSourceGenerator over
// them with the given additional files, and hands back what it generated and
// reported.
internal static class GeneratorHarness
{
    public static readonly string TinyGrammar = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TinyLanguage.ebnf"));

    public const string TinyGrammarPath = "/project/TinyLanguage.ebnf";

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    public static GeneratorRun Run(string source, params (string Path, string Text)[] additionalFiles) =>
        Run([("/project/Source.cs", source)], additionalFiles);

    // As a project that compiles the given C# version.
    public static GeneratorRun Run(LanguageVersion languageVersion, string source, params (string Path, string Text)[] additionalFiles) =>
        Run([("/project/Source.cs", source)], additionalFiles, new CSharpParseOptions(languageVersion));

    public static GeneratorRun Run(IEnumerable<(string Path, string Text)> sources, IEnumerable<(string Path, string Text)> additionalFiles, CSharpParseOptions? parseOptions = null)
    {
        var compilation = CreateCompilation(sources, parseOptions);
        var driver = CreateDriver(additionalFiles, parseOptions).RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var result = driver.GetRunResult();
        Assert.All(result.Results, run => Assert.Null(run.Exception));
        return new GeneratorRun(result, output);
    }

    public static GeneratorDriver CreateDriver(IEnumerable<(string Path, string Text)> additionalFiles, CSharpParseOptions? parseOptions = null) =>
        CSharpGeneratorDriver.Create(
            generators: [new RdpgSourceGenerator().AsSourceGenerator()],
            additionalTexts: additionalFiles.Select(file => (AdditionalText)new InMemoryAdditionalText(file.Path, file.Text)),
            parseOptions: parseOptions ?? ParseOptions,
            driverOptions: default);

    public static CSharpCompilation CreateCompilation(IEnumerable<(string Path, string Text)> sources, CSharpParseOptions? parseOptions = null) =>
        CSharpCompilation.Create(
            // Unique per call: CompileAndLoad loads into the default context,
            // which refuses a second assembly of one name.
            assemblyName: $"RdpgGeneratorTest_{Guid.NewGuid():N}",
            syntaxTrees: sources.Select(source => CSharpSyntaxTree.ParseText(source.Text, parseOptions ?? ParseOptions, path: source.Path)),
            references: References.Value,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    // Compiles the sources with what the generator added and loads the
    // result, failing on any compile error.
    public static Assembly CompileAndLoad(string source, params (string Path, string Text)[] additionalFiles)
    {
        var run = Run(source, additionalFiles);
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompileErrors);

        using var stream = new MemoryStream();
        var emit = run.Output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        stream.Position = 0;
        return AssemblyLoadContext.Default.LoadFromStream(stream);
    }

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(() =>
    {
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))?.Split(Path.PathSeparator) ?? [];
        var references = trusted
            .Where(file => Path.GetFileNameWithoutExtension(file) is "System.Runtime" or "System.Private.CoreLib" or "netstandard"
                or "System.Collections" or "System.Linq" or "System.Memory" or "System.Runtime.Extensions")
            .Select(file => (MetadataReference)MetadataReference.CreateFromFile(file))
            .ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(Rdpg.Runtime.RdpgParserAttribute).Assembly.Location));
        return references;
    });

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText source = SourceText.From(text, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => source;
    }
}

internal sealed record GeneratorRun(GeneratorDriverRunResult Result, Compilation Output)
{
    // What the generator reported.
    public ImmutableArray<Diagnostic> Diagnostics => Result.Diagnostics;

    public ImmutableArray<Diagnostic> CompileErrors =>
        [.. Output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

    public IEnumerable<string> HintNames => Result.Results.Single().GeneratedSources.Select(source => source.HintName);

    public string Source(string hintName) =>
        Result.Results.Single().GeneratedSources.Single(source => source.HintName == hintName).SourceText.ToString();

    public Diagnostic Single(string id) => Assert.Single(Diagnostics, diagnostic => diagnostic.Id == id);
}
