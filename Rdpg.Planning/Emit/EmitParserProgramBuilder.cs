using Rdpg.Core.Emit;
using Rdpg.Core.Text;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

// The emit model for one grammar; `lexer` is the grammar's generated lexer,
// when it has a @lexer block, which follows the parser's sections.
public sealed class EmitParserProgramBuilder(ParserPlan parserPlan, IInterner interner, EmitLexer? lexer = null)
{
    public EmitParserProgram Build()
    {
        var context = new EmitBuildContext(parserPlan, interner);
        var items = new List<EmitSection>();

        var tokens = new EmitTokensSectionBuilder(context);
        items.Add(tokens.BuildTokensTable());
        items.Add(tokens.BuildNameTable());
        items.Add(tokens.BuildTokenSetsTable());
        items.Add(tokens.BuildSplitPoliciesTable());

        items.Add(new EmitGuardsSectionBuilder(context).Build());

        var decisions = new EmitDecisionsSectionBuilder(context).Build();
        items.Add(decisions.Table);

        items.Add(new EmitRecoverySectionBuilder(context).Build());

        var prattSpecs = new EmitPrattSectionBuilder(context).BuildSpecs();
        items.Add(new EmitPrattTable(prattSpecs));

        var units = new EmitUnitsSectionBuilder(context, decisions.PlanIndex, prattSpecs).Build();
        items.AddRange(units);

        EmitProgramContractValidator.Validate(items, parserPlan);
        if (lexer is not null)
        {
            items.Add(lexer);
        }

        return new EmitParserProgram(items);
    }
}
