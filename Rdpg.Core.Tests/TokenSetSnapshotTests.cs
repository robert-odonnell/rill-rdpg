using System.IO;
using Rdpg.Core.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class TokenSetSnapshotTests
{
    private const string Grammar = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
          }
        }

        @ll
        {
          Start @start = Item, [Item] ;
          Item = $A | $B ;
        }
        """;

    // spec: RDPG-CONFORM-007(1), RDPG-RECOVERY-002
    [SnapshotGuardFact]
    public void TokenSetTable_MatchesSnapshot()
    {
        var dsl = TestPipelineHelpers.BuildParserDslProgram(Grammar);
        var actual = TestPipelineHelpers.Normalize(ParserDslPrettyPrinter.PrintSection(dsl, ParserDslSectionKind.TokenSets));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "token-sets.golden.dslfrag")));
        Assert.Equal(expected, actual);
    }

    // spec: RDPG-CONFORM-007(1), RDPG-RECOVERY-002(1), RDPG-RECOVERY-003(1)
    [SnapshotGuardFact]
    public void RecoveryBranch_MatchesSnapshot()
    {
        var dsl = TestPipelineHelpers.BuildParserDslProgram(Grammar);
        var actual = TestPipelineHelpers.Normalize(ParserDslPrettyPrinter.PrintSection(dsl, ParserDslSectionKind.Recovery));
        var expected = TestPipelineHelpers.Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", "recovery.branch.golden.dslfrag")));
        Assert.Equal(expected, actual);
    }
}
