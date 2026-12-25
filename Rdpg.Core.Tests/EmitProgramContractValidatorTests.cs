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

    // One defect in each part the validator looks at, in the order it has to look (RDPG-CONFORM-004(2)).
    private static readonly (string Message, Func<IReadOnlyList<EmitSection>, EmitSection> Section)[] Defects =
    [
        ("Token set 900 references missing token id 999", static sections => With<EmitTokenSetsTable>(sections, static table => table with { TokenSets = [.. table.TokenSets, new(900, [999])] })),
        ("missing split mode id 900", static _ => new EmitSplitPoliciesTable([], [new(900, 0, [0, 0], [1, 1])])),
        ("missing decision plan id 900", static sections => With<EmitDecisionsTable>(sections, static table => table with { Functions = [.. table.Functions, new(0, 900)] })),
        ("invalid guard root node index 999", static sections => With<EmitGuardsTable>(sections, static table => table with { GuardPlans = [.. table.GuardPlans, new(900, 1, 999)] })),
        ("Recovery function references missing rule id 999", static sections => With<EmitRecoveryTable>(sections, static table => table with { RecoveryFuncs = [.. table.RecoveryFuncs, new(999, -1, -1, -1)] })),
        ("Pratt spec references missing rule id 999", static sections => With<EmitPrattTable>(sections, static table => table with { PrattSpecs = [.. table.PrattSpecs, table.PrattSpecs[0] with { RuleId = 999 }] })),
        ("Pratt unit references invalid spec index 999", static _ => new EmitPrattUnit(999)),
    ];

    private static T With<T>(IReadOnlyList<EmitSection> sections, Func<T, T> change) where T : EmitSection => change(sections.OfType<T>().Single());

#pragma verifies RDPG-CONFORM-004(2)
    [SnapshotGuardFact]
    public void OfSeveralDefectsTheOneInTheEarlierPartIsReported()
    {
        for (var healthy = 0; healthy < Defects.Length; healthy++)
        {
            // The parts before are whole; this one and all after it have a defect. A later table of a kind replaces the first.
            var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(GuardGrammar);
            var sections = program.ToList();
            EmitProgramContractValidator.Validate(sections);
            sections.AddRange(Defects[healthy..].Select(defect => defect.Section(sections)).ToList());

            var ex = Assert.Throws<InvalidOperationException>(() => EmitProgramContractValidator.Validate(sections));
            Assert.Contains(Defects[healthy].Message, ex.Message, StringComparison.Ordinal);
        }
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
