using System.Reflection;
using Rdpg.Runtime.Tests.Generated.RuntimeEventsParser;
using Xunit;

namespace Rdpg.Runtime.Tests;

public sealed class ContractTests
{
    // Every file under Generated/ is the generator's output, unchanged, and
    // this project compiles with warnings as errors.
#pragma verifies RDPG-CONTRACT-009(2), RDPG-CONTRACT-009(3), RDPG-CONTRACT-009(6), RDPG-CONTRACT-010(4)
    [Fact]
    public void AGeneratedParserIsARuntimeParserOverItsOwnEnums()
    {
        Assert.Equal(typeof(Parser<TokenKind, NodeKind>), typeof(RuntimeEventsParser).BaseType);
        Assert.Equal(typeof(ushort), Enum.GetUnderlyingType(typeof(TokenKind)));
        Assert.Equal(typeof(ushort), Enum.GetUnderlyingType(typeof(NodeKind)));

        var constructor = Assert.Single(typeof(RuntimeEventsParser).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.Equal([typeof(TokenBuffer), typeof(IParseSink)], constructor.GetParameters().Select(parameter => parameter.ParameterType));
    }
}
