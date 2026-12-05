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

        @ll
        {
          Start @start = Dispatch, Expr ;
          Dispatch = $A | $B ;
          Expr @op = ;
        }

        @op Expr
        {
          Atom @atom = $Number | "(", Expr, ")" ;
          CallSuffix = "(", ")" ;
          @left 10: "+";
          @left 20: "*";
          @suffix 30: CallSuffix @virtual @guard { @sequence("(", ")") };
        }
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

        @ll
        {
          Start @start = [$A], List ;
          List = $B, { ",", $B } ;
        }
        """;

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

    [SnapshotGuardFact]
    public void GuardedDispatch_EmitsCoverageGateChecks()
    {
        var dsl = ParserDslProgram.Build(DispatchPlanGoldenTests.BuildParserProgram(EmitDispatchKind.GuardedDispatch));
        var text = ParserDslPrettyPrinter.PrintSection(dsl, ParserDslSectionKind.Decisions);
        Assert.Contains("plan 0 GuardedDispatch", text, StringComparison.Ordinal);
        Assert.Contains("coverage=0", text, StringComparison.Ordinal);
    }

    [SnapshotGuardFact]
    public void OptionalTokens_AndLists_AreRepresentedInEmitProgram()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(OptionalGrammar);
        var ops = program.OfType<EmitParserFunction>().SelectMany(f => f.Instructions).ToArray();

        Assert.Contains(ops, op => op is EmitBeginOptionalTokens);
        Assert.Contains(ops, op => op is EmitBeginLoop);
    }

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
    }
}

