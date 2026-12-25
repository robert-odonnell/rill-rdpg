using System.IO;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class GenerationOutputParityTests
{
#pragma verifies RDPG-CONTRACT-008(3)
    [Fact]
    public void GoldenTextNormalizationIgnoresLineEndingsAndOuterWhitespaceOnly()
    {
        Assert.Equal("first\n  second", TestPipelineHelpers.Normalize(" \r\nfirst\r\n  second\r\n\t"));
        Assert.NotEqual(TestPipelineHelpers.Normalize("first\nsecond"), TestPipelineHelpers.Normalize("first\n  second"));
    }

#pragma verifies RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void CSharpOutputMatchesSimpleGolden()
        => AssertGeneratedOutputMatchesGolden(
            fixtureFileName: "simple-generation.ebnf",
            snapshotFileName: "simple.parser.cs.golden");

#pragma verifies RDPG-CONFORM-007(1)
    [SnapshotGuardFact]
    public void CSharpOutputMatchesPeek2Golden()
        => AssertGeneratedOutputMatchesGolden(
            fixtureFileName: "peek2.ebnf",
            snapshotFileName: "peek2.parser.cs.golden");

#pragma verifies RDPG-CONFORM-007(1), RDPG-CONTRACT-008(2)
    [SnapshotGuardFact]
    public void CSharpOutputMatchesComplexLanguageGolden()
        => AssertGeneratedOutputMatchesGolden(
            fixtureFileName: "complex-language.ebnf",
            snapshotFileName: "complex-language.parser.cs.golden");

    private static void AssertGeneratedOutputMatchesGolden(string fixtureFileName, string snapshotFileName)
    {
        var fixturePath = GetFixturePath(fixtureFileName);
        var snapshotPath = GetSnapshotPath(snapshotFileName);
        var grammar = File.ReadAllText(fixturePath);

        var actual = TestPipelineHelpers.GenerateParserProgramCSharp(grammar);
        var expected = File.ReadAllText(snapshotPath);

        Assert.Equal(
            TestPipelineHelpers.Normalize(expected),
            TestPipelineHelpers.Normalize(actual));
    }

    private static string GetFixturePath(string fixtureFileName)
    {
        var fixtureInOutput = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureFileName);
        if (File.Exists(fixtureInOutput))
        {
            return fixtureInOutput;
        }

        throw new FileNotFoundException($"Could not locate fixture file '{fixtureFileName}'.");
    }

    private static string GetSnapshotPath(string snapshotFileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Snapshots", "Generation", snapshotFileName);
        if (File.Exists(path))
        {
            return path;
        }

        throw new FileNotFoundException($"Could not locate generation snapshot '{snapshotFileName}'.");
    }
}
