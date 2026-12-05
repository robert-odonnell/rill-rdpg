using Rdpg.Core.Emit;
using Rdpg.Planning.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class EmitProgramContractValidatorTests
{
    private const string DispatchGrammar = """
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
          Start @start = $A | $B;
        }
        """;

    private const string GuardGrammar = """
        @tokens
        {
          Main
          {
            Number: Number;
            "(": LeftParen;
            ")": RightParen;
            "+": Plus;
          }
        }

        @ll
        {
          Start @start = Expr;
          Expr @op = ;
        }

        @op Expr
        {
          Atom @atom = $Number | "(", Expr, ")" ;
          CallSuffix = "(", ")" ;
          @left 10: "+";
          @suffix 30: CallSuffix @virtual @guard { @sequence("(", ")") };
        }
        """;

    // spec: RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void MissingDecisionPlan_Throws()
    {
        var (_, parserPlan, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(DispatchGrammar);
        var sections = program.ToList();
        var decisions = sections.OfType<EmitDecisionsTable>().Single();
        ReplaceFirst(sections, section => section is EmitDecisionsTable, new EmitDecisionsTable([], decisions.Functions));

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections, parserPlan));
        Assert.Contains("missing decision plan id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // spec: RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void MissingGuardPlanReferencedByVirtualSuffix_Throws()
    {
        var (_, parserPlan, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(GuardGrammar);
        var sections = program.ToList();
        var guards = sections.OfType<EmitGuardsTable>().Single();
        ReplaceFirst(
            sections,
            section => section is EmitGuardsTable,
            new EmitGuardsTable([], guards.GuardNodes, guards.GuardAtoms, guards.GuardPatternDispatch, guards.GuardRules));

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections, parserPlan));
        Assert.Contains("missing guard plan id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // spec: RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void OutOfRangeTokenSetReference_Throws()
    {
        var (_, parserPlan, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(DispatchGrammar);
        var sections = program.ToList();
        var function = sections.OfType<EmitParserFunction>().First();
        var badFunction = function with
        {
            Instructions = [.. function.Instructions, new EmitOptionalExpr(999, function.SelfCall)]
        };
        ReplaceFirst(sections, section => section is EmitParserFunction, badFunction);

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections, parserPlan));
        Assert.Contains("token set id 999", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // spec: RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void InvalidCallRefScopeOrRule_Throws()
    {
        var (_, parserPlan, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(DispatchGrammar);
        var sections = program.ToList();
        var function = sections.OfType<EmitParserFunction>().First();
        var badFunction = function with
        {
            SelfCall = new EmitCallRef(function.RuleId, EmitCallKind.OPLocalRule, 1234)
        };
        ReplaceFirst(sections, section => section is EmitParserFunction, badFunction);

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections, parserPlan));
        Assert.Contains("OP scope id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void ReplaceFirst(IList<EmitSection> sections, Func<EmitSection, bool> predicate, EmitSection replacement)
    {
        for (var i = 0; i < sections.Count; i++)
        {
            if (!predicate(sections[i]))
            {
                continue;
            }

            sections[i] = replacement;
            return;
        }

        throw new InvalidOperationException("Target section was not found.");
    }
}
