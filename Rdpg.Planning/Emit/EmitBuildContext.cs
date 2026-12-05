using Rdpg.Core.Emit;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Plan;

namespace Rdpg.Planning.Emit;

internal sealed class EmitBuildContext(ParserPlan parserPlan, IInterner interner)
{
    public ParserPlan ParserPlan { get; } = parserPlan;
    public IInterner Interner { get; } = interner;

    public EmitCallRef BuildCallRef(RuleId ruleId, PlanCallKind kind, OPSpecId opScope)
        => new(
            ruleId.Value,
            kind == PlanCallKind.OPLocalRule ? EmitCallKind.OPLocalRule : EmitCallKind.GlobalRule,
            kind == PlanCallKind.OPLocalRule ? opScope.Value : -1);

    public EmitCallRef BuildCallRefFromMetadata(RuleId ruleId)
    {
        var callMetadata = ParserPlan.RuleCallMetadata;
        if (ruleId.Value < 0 || ruleId.Value >= callMetadata.Length)
        {
            return BuildCallRef(ruleId, PlanCallKind.GlobalRule, new OPSpecId(-1));
        }

        var metadata = callMetadata[ruleId.Value];
        return BuildCallRef(ruleId, metadata.Kind, metadata.OPScope);
    }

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
