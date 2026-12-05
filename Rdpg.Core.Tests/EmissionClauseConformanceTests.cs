using System.IO;
using Rdpg.Core.Emit;
using Rdpg.Emit.CSharp;
using Rdpg.Planning.Emit;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class EmissionClauseConformanceTests
{
    // spec: RDPG-CONTRACT-004(2)
    [Theory]
    [InlineData("rule")]
    [InlineData("optional")]
    [InlineData("optional-list")]
    [InlineData("pratt")]
    [InlineData("atom")]
    [InlineData("token-suffix")]
    [InlineData("virtual-suffix")]
    public void EveryCallFormContributesADependencyEdge(string kind)
    {
        var call = new EmitCallRef(0, EmitCallKind.GlobalRule, -1);
        EmitInstruction instruction = kind switch
        {
            "optional" => new EmitOptionalExpr(0, call),
            "optional-list" => new EmitOptionalExprList(0, call, 0),
            "pratt" => new EmitPrattParse(2),
            _ => new EmitCallRule(call)
        };
        EmitParserFunction[] functions = [Function(0), Function(1) with { Instructions = [instruction] }];
        var pratt = new EmitPrattSpec(2, kind == "atom" ? 0 : 3,
            new EmitCallRef(kind == "atom" ? 0 : 3, EmitCallKind.GlobalRule, -1), [], [], [],
            kind == "token-suffix" ? [new EmitTokenSuffix(0, 10, call)] : [],
            kind == "virtual-suffix" ? [new EmitVirtualSuffix(0, 10, 0, call)] : []);
        if (kind is "atom" or "token-suffix" or "virtual-suffix") functions = [Function(0), Function(3)];
        var order = new EmitUnitOrderBuilder().BuildUnitOrder(functions, [pratt]).ToList();
        var caller = kind is "atom" or "token-suffix" or "virtual-suffix"
            ? order.FindIndex(u => u.Kind == EmitUnitKind.Pratt)
            : order.FindIndex(u => u.Kind == EmitUnitKind.Function && u.Index == 1);
        var callee = kind == "pratt" ? order.FindIndex(u => u.Kind == EmitUnitKind.Pratt)
            : order.FindIndex(u => u.Kind == EmitUnitKind.Function && u.Index == 0);
        Assert.True(caller < callee);
    }

    // spec: RDPG-CONTRACT-006(3)
    [Fact]
    public void TheEmitterConsumesTheOrderedNeutralSectionsUnchanged()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(
            "@tokens { Main { A: A; B: B; } } @ll { Start @start @recover($B) = $A | $B; }");
        var csObserved = new List<EmitSection>();
        TestPipelineHelpers.GenerateParserProgramCSharp(Observe(program, csObserved));
        Assert.Equal(program.ToArray(), csObserved);
        Assert.NotEmpty(csObserved.OfType<EmitRecoveryTable>());
        Assert.NotEmpty(csObserved.OfType<EmitParserFunction>());
    }

    private static IEnumerable<EmitSection> Observe(IEnumerable<EmitSection> program, List<EmitSection> observed)
    {
        foreach (var section in program)
        {
            observed.Add(section);
            yield return section;
        }
    }

    // spec: RDPG-CONTRACT-004(1), RDPG-CONTRACT-004(3), RDPG-CONTRACT-004(4), RDPG-CONTRACT-004(6)
    [Fact]
    public void CyclesStayTogetherAndIndependentComponentsUseOriginalOrder()
    {
        EmitParserFunction[] functions = [Function(0, 2), Function(1), Function(2, 0, 3), Function(3)];
        var builder = new EmitUnitOrderBuilder();
        var order = builder.BuildUnitOrder(functions, []).Select(unit => unit.Index).ToArray();
        Assert.Equal(order, builder.BuildUnitOrder(functions, []).Select(unit => unit.Index));
        var cyclePositions = new[] { Array.IndexOf(order, 0), Array.IndexOf(order, 2) };
        Assert.Equal(1, Math.Abs(cyclePositions[0] - cyclePositions[1]));
        Assert.True(cyclePositions.Max() < Array.IndexOf(order, 1));
        Assert.True(cyclePositions.Max() < Array.IndexOf(order, 3));
        Assert.True(Array.IndexOf(order, 1) < Array.IndexOf(order, 3));
    }

    // spec: RDPG-CONTRACT-004(5)
    [Fact]
    public void AGraphWithOneComponentPreservesItsOriginalUnitOrder()
    {
        EmitParserFunction[] functions = [Function(0, 2), Function(1, 0), Function(2, 1)];
        Assert.Equal([0, 1, 2], new EmitUnitOrderBuilder().BuildUnitOrder(functions, []).Select(unit => unit.Index));
    }

    // spec: RDPG-CONTRACT-001(2), RDPG-CONTRACT-006(2), RDPG-CONTRACT-006(4)
    [Fact]
    public void TheEmitterRendersOneFilePerPartFromAnUnchangedNeutralProgram()
    {
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(
            "@tokens { Main { A: A; } } @ll { Start @start = $A; }");
        var files = CSharpCodeGenerator.Render(program, TestPipelineHelpers.ParserOnly);
        Assert.Null(files.Lexer);
        Assert.Equal(files.Parser, TestPipelineHelpers.GenerateParserProgramCSharp(program));
        Assert.Contains("enum NodeKind", files.Parser, StringComparison.Ordinal);
    }

    private static EmitParserFunction Function(int id, params int[] calls) => new(
        EmitParserFunctionKind.LLRule, id, new EmitCallRef(id, EmitCallKind.GlobalRule, -1), null,
        calls.Select(target => (EmitInstruction)new EmitCallRule(new EmitCallRef(target, EmitCallKind.GlobalRule, -1))).ToArray());
}
