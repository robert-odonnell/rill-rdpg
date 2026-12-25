using System.IO;
using Rdpg.Emit.CSharp;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class InspectionEmissionTests
{
#pragma verifies RDPG-CONTRACT-015(1)
    [Theory]
    [InlineData("simple-generation.ebnf", "simple.parser.cs.golden")]
    [InlineData("peek2.ebnf", "peek2.parser.cs.golden")]
    [InlineData("complex-language.ebnf", "complex-language.parser.cs.golden")]
    public void InspectionOffPreservesExistingGeneratedBytes(string fixture, string snapshot)
    {
        var grammar = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(grammar);
        var options = TestPipelineHelpers.ParserOnly;
        var ordinary = CSharpCodeGenerator.Render(program, options).Parser!;
        var disabled = CSharpCodeGenerator.Render(program, options with { EmitInspection = false }).Parser!;
        Assert.Equal(ordinary, disabled);
        var before = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "Generation", snapshot));
        Assert.Equal(before, disabled);
        Assert.DoesNotContain("Observe", disabled, StringComparison.Ordinal);
        var observed = CSharpCodeGenerator.Render(program, options with { EmitInspection = true }).Parser!;
        Assert.NotEqual(disabled, observed);
    }
}
