using Rdpg.Core.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class PlanEmitProgramContractTests
{
    private const string PrattGrammar = """
        @tokens
        {
          Main
          {
            Number: Number;
            "(": LeftParen;
            ")": RightParen;
            "+": Plus;
            "*": Star;
            A: A;
            B: B;
          }
        }

        Start @start = Dispatch, Expr ;
        Dispatch = $A | $B ;
        Expr @op(Expr) = Atom ;

        @operators Expr
        {
          @level p10 { @left: "+"; }
          @level p20 { @left: "*"; }
          @level p30 { @suffix: CallSuffix @virtual @guard { @sequence("(", ")") }; }
        }

        Atom = $Number | "(", Expr, ")" ;
        CallSuffix = "(", ")" ;
        """;

    private const string OptionalGrammar = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
            ",": Comma;
          }
        }

        Start @start = [$A], List ;
        List = $B, { ",", $B } ;
        """;

#pragma verifies RDPG-CONTRACT-001(1)
    [SnapshotGuardFact]
    public void MirToEmitProgram_ProjectsCallsAndDispatchContracts()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(PrattGrammar);
        var functions = program.OfType<EmitParserFunction>().ToArray();
        var callOps = functions.SelectMany(f => f.Instructions).OfType<EmitCallRule>().ToArray();
        var prattOps = functions.SelectMany(f => f.Instructions).OfType<EmitPrattParse>().ToArray();
        var decisions = program.OfType<EmitDecisionsTable>().SelectMany(t => t.Decisions).ToArray();

        Assert.NotEmpty(callOps);
        Assert.NotEmpty(prattOps);
        Assert.NotEmpty(decisions);
        Assert.All(decisions, d => Assert.True(d.PlanId >= 0));
    }

#pragma verifies none: checks how the debug listing prints a decision written by hand, and no rule describes that listing line
    [SnapshotGuardFact]
    public void GuardedDispatch_EmitsCoverageGateChecks()
    {
        var dsl = ParserDslProgram.Build(DispatchPlanGoldenTests.BuildParserProgram(EmitDispatchKind.GuardedDispatch));
        var text = ParserDslPrettyPrinter.PrintSection(dsl, ParserDslSectionKind.Decisions);
        Assert.Contains("plan 0 GuardedDispatch", text, StringComparison.Ordinal);
        Assert.Contains("coverage=0", text, StringComparison.Ordinal);
    }

#pragma verifies RDPG-RECOVERY-007(1)
    [SnapshotGuardFact]
    public void OptionalTokens_AndLists_AreRepresentedInEmitProgram()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(OptionalGrammar);
        var ops = program.OfType<EmitParserFunction>().SelectMany(f => f.Instructions).ToArray();

        Assert.Contains(ops, op => op is EmitBeginOptionalTokens);
        Assert.Contains(ops, op => op is EmitBeginLoop);

        var regions = program.OfType<EmitParserFunction>().SelectMany(f => EmitStructuredStatementBuilder.Build(f.Instructions)).ToArray();
        Assert.Contains(regions, region => region is EmitStructuredOptionalTokens);
        Assert.Contains(regions, region => region is EmitStructuredLoop);
    }

#pragma verifies RDPG-ANALYSIS-006(2), RDPG-RECOVERY-003(1)
    [SnapshotGuardFact]
    public void PrattVirtualSuffixGuards_AndRecoverySync_AreProjected()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(PrattGrammar);
        var virtualSuffixes = program.OfType<EmitPrattTable>().SelectMany(t => t.PrattSpecs).SelectMany(s => s.VirtualSuffixes).ToArray();
        var noMatchSyncActions = program
            .OfType<EmitParserFunction>()
            .SelectMany(f => f.Instructions)
            .OfType<EmitBeginDispatch>()
            .SelectMany(d => d.NoMatch.Actions)
            .OfType<EmitNoMatchSync>()
            .ToArray();

        Assert.Contains(virtualSuffixes, suffix => suffix.GuardPlanId >= 0);
        Assert.NotEmpty(noMatchSyncActions);

        var recoveryRules = program.OfType<EmitRecoveryTable>().SelectMany(t => t.RecoveryFuncs).Select(f => f.RuleId).ToHashSet();
        Assert.All(noMatchSyncActions, sync => Assert.Contains(sync.RuleId, recoveryRules));
    }
}

