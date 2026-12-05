using Rdpg.Core.Emit;
using Rdpg.Planning.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class RecoveryClauseConformanceTests
{
    // spec: RDPG-RECOVERY-001(1), RDPG-RECOVERY-001(2), RDPG-RECOVERY-002(2), RDPG-RECOVERY-003(2)
    [Fact]
    public void StaticFactsDeriveNullableExpectedAndExplicitOrFallbackSyncSets()
    {
        var (model, plan, program, interner) = TestPipelineHelpers.BuildParserProgramFromGrammar("""
            @tokens { Main { A: A; B: B; C: C; } }
            @ll { Start @start = Maybe, $B; Maybe @recover($C) = $A | ; Dead = $C; }
            """);
        var ids = program.OfType<EmitNameTable>().Single().Rules.ToDictionary(r => r.Name, r => r.Id);
        var tokens = model.Tokens.Select((t, i) => (Name: interner.Get(t.KindNameTextId), Id: i)).ToDictionary(t => t.Name, t => t.Id);
        var maybe = Assert.Single(model.RuleTokenSets, s => s.Rule.Value == ids["Maybe"]);
        Assert.Equal([tokens["B"]], maybe.Follow);
        Assert.Equal([tokens["C"]], maybe.Sync);
        Assert.Equal(new[] { tokens["A"], tokens["B"] }.Order(), maybe.Expected.Order());
        var start = Assert.Single(model.RuleTokenSets, s => s.Rule.Value == ids["Start"]);
        Assert.Equal(start.Follow, start.Sync);
        Assert.Equal(new[] { tokens["A"], tokens["B"] }.Order(), start.Expected.Order());
        Assert.Equal(3, model.RuleTokenSets.Count);
        Assert.Equal(2, plan.RecoveryRuleSets.Length);
        Assert.DoesNotContain(program.OfType<EmitRecoveryTable>().Single().RecoveryFuncs, f => f.RuleId == ids["Start"]);
    }

    // spec: RDPG-RECOVERY-004(1), RDPG-RECOVERY-004(2)
    [Theory]
    [InlineData("rule")]
    [InlineData("follow")]
    [InlineData("sync")]
    [InlineData("expected")]
    public void RecoveryReferencesAreValidatedBeforeRendering(string field)
    {
        var (_, plan, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(
            "@tokens { Main { A: A; B: B; } } @ll { Start @start @recover($B) = $A | $B; }");
        var sections = program.ToList();
        var recovery = Assert.Single(sections.OfType<EmitRecoveryTable>().Single().RecoveryFuncs);
        var invalid = field switch
        {
            "rule" => recovery with { RuleId = 999 },
            "follow" => recovery with { FollowSetId = 999 },
            "sync" => recovery with { SyncSetId = 999 },
            _ => recovery with { ExpectedSetId = 999 }
        };
        sections[sections.FindIndex(s => s is EmitRecoveryTable)] = new EmitRecoveryTable([invalid]);
        var error = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections, plan));
        Assert.Contains("999", error.Message, StringComparison.Ordinal);
        Assert.Contains(field, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    // spec: RDPG-RECOVERY-005(2), RDPG-RECOVERY-006(2), RDPG-RECOVERY-008(1)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAnOptedInRepeatedElementGetsMatchedRecoveryCalls(bool recover)
    {
        var grammar = "@tokens { Main { A: A; B: B; EndOfInput: EndOfInput; } } @ll { Start @start = { Item }@loop, $EndOfInput; Item "
            + (recover ? "@recover($B)" : "") + " = $A; }";
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(grammar);
        var loop = Assert.Single(program.OfType<EmitParserFunction>().SelectMany(f => f.Instructions).OfType<EmitBeginLoop>());
        Assert.Equal(recover, loop.RecoveryCall is not null);
        AssertRecoveryShape(TestPipelineHelpers.GenerateParserProgramCSharp(grammar), recover,
            "var recoveryCheckpoint = CaptureRecoveryPosition();", "Parse_Item();", "EnsureRecoveryProgress(recoveryCheckpoint);");
    }

    private static void AssertRecoveryShape(string text, bool recover, string capture, string splice, string progress)
    {
        if (!recover)
        {
            Assert.DoesNotContain(capture, text, StringComparison.Ordinal);
            Assert.DoesNotContain(progress, text, StringComparison.Ordinal);
            Assert.Contains("break;", text, StringComparison.Ordinal);
            return;
        }
        var captureAt = text.IndexOf(capture, StringComparison.Ordinal);
        Assert.True(captureAt >= 0, text);
        var spliceAt = text.IndexOf(splice, captureAt, StringComparison.Ordinal);
        Assert.True(spliceAt > captureAt, text);
        var progressAt = text.IndexOf(progress, spliceAt, StringComparison.Ordinal);
        Assert.True(captureAt >= 0 && spliceAt > captureAt && progressAt > spliceAt, text);
        Assert.True(text.IndexOf("continue;", progressAt, StringComparison.Ordinal) > progressAt, text);
    }
}
