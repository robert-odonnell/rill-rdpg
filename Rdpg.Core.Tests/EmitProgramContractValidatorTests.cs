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

        Start @start = $A | $B;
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

        Start @start = Expr;
        Expr @op(Expr) = Atom ;

        @operators Expr
        {
          @level p10 { @left: "+"; }
          @level p30 { @suffix: CallSuffix @virtual @guard { @sequence("(", ")") }; }
        }

        Atom = $Number | "(", Expr, ")" ;
        CallSuffix = "(", ")" ;
        """;

#pragma verifies RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void MissingDecisionPlan_Throws()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(DispatchGrammar);
        var sections = program.ToList();
        var decisions = sections.OfType<EmitDecisionsTable>().Single();
        ReplaceFirst(sections, section => section is EmitDecisionsTable, new EmitDecisionsTable([], decisions.Functions));

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections));
        Assert.Contains("missing decision plan id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

#pragma verifies RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void MissingGuardPlanReferencedByVirtualSuffix_Throws()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(GuardGrammar);
        var sections = program.ToList();
        var guards = sections.OfType<EmitGuardsTable>().Single();
        ReplaceFirst(
            sections,
            section => section is EmitGuardsTable,
            new EmitGuardsTable([], guards.GuardNodes, guards.GuardAtoms, guards.GuardPatternDispatch, guards.GuardRules));

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections));
        Assert.Contains("missing guard plan id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

#pragma verifies RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void OutOfRangeTokenSetReference_Throws()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(DispatchGrammar);
        var sections = program.ToList();
        var function = sections.OfType<EmitParserFunction>().First();
        var badFunction = function with
        {
            Instructions = [.. function.Instructions, new EmitOptionalExpr(999, new EmitCallRef(function.RuleId))]
        };
        ReplaceFirst(sections, section => section is EmitParserFunction, badFunction);

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections));
        Assert.Contains("token set id 999", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

#pragma verifies RDPG-CONFORM-004(1), RDPG-CONFORM-004(3), RDPG-CONTRACT-003(1), RDPG-CONTRACT-002
    [SnapshotGuardFact]
    public void CallToAMissingRule_Throws()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(DispatchGrammar);
        var sections = program.ToList();
        var function = sections.OfType<EmitParserFunction>().First();
        var badFunction = function with
        {
            Instructions = [.. function.Instructions, new EmitCallRule(new EmitCallRef(999))]
        };
        ReplaceFirst(sections, section => section is EmitParserFunction, badFunction);

        var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections));
        Assert.Contains("missing rule id 999", ex.Message, StringComparison.OrdinalIgnoreCase);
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
