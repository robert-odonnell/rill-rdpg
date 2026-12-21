using Rdpg.Core.Emit;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitBuildContext(ParserPlan parserPlan, IInterner interner)
{
    public ParserPlan ParserPlan { get; } = parserPlan;
    public IInterner Interner { get; } = interner;

    public static EmitCallRef BuildCallRef(RuleId ruleId) => new(ruleId.Value);

    public int MapRecoveryTokenSetId(int setId) => setId < 0 ? -1 : ParserPlan.TokenSets.Length + setId;

    public string RuleName(RuleId ruleId)
    {
        var names = ParserPlan.RuleIds;
        if (ruleId.Value < 0 || ruleId.Value >= names.Length)
        {
            return "error";
        }

        return Interner.Get(names[ruleId.Value]);
    }
}
