using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Rdpg.Core.Tests;

// What each rdpg assembly may depend on, read from the assemblies themselves.
public sealed class ArchitectureTests
{
    public static TheoryData<string> RoslynFreeAssemblies() => ["Rdpg.Core", "Rdpg.Planning", "Rdpg.Emit.CSharp", "Rdpg.Runtime"];

#pragma verifies RDPG-SOURCEGEN-008(1)
    [Theory]
    [MemberData(nameof(RoslynFreeAssemblies))]
    public void ThePipelineAndTheRuntimeReferenceNoRoslynAssembly(string assemblyName)
    {
        var references = Assembly.Load(assemblyName).GetReferencedAssemblies().Select(reference => reference.Name!);

        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
    }

#pragma verifies RDPG-CONTRACT-001(3)
    [Fact]
    public void TheEmitterReadsOnlyTheEmitModel()
    {
        var emitter = Assembly.Load("Rdpg.Emit.CSharp");

        var rdpg = emitter.GetReferencedAssemblies().Select(reference => reference.Name!).Where(name => name.StartsWith("Rdpg.", StringComparison.Ordinal));
        Assert.Equal(["Rdpg.Core"], rdpg);

        using var file = File.OpenRead(emitter.Location);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();
        var types = metadata.TypeReferences.Select(handle => metadata.GetString(metadata.GetTypeReference(handle).Name));
        Assert.DoesNotContain("IInterner", types);
    }
}
