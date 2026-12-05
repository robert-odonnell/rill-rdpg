using Rdpg.Core.Emit;

namespace Rdpg.Emit.CSharp;

public sealed class CSharpNameContext(
    IReadOnlyList<EmitToken> tokens,
    IReadOnlyList<EmitRuleName> rules,
    IReadOnlyList<EmitOPScopeName> opScopeTargets)
{
    private readonly Dictionary<int, string> tokenById = EmitNameMap.Build(
        tokens.Select(static t => (t.Id, t.KindName)),
        CSharpNaming.SanitizeName,
        ensureUnique: true);

    private readonly Dictionary<int, string> ruleById = EmitNameMap.Build(
        rules.Select(static r => (r.Id, r.Name)),
        CSharpNaming.SanitizeName,
        ensureUnique: true);

    private readonly Dictionary<int, string> opScopeById = EmitNameMap.Build(
        opScopeTargets.Select(static s => (s.Id, s.TargetRuleName)),
        CSharpNaming.SanitizeName,
        ensureUnique: true);

    public string TokenSymbol(int tokenId) => tokenById.TryGetValue(tokenId, out var name) ? name : "UnknownToken";

    public string RuleSymbol(int ruleId) => ruleById.TryGetValue(ruleId, out var name) ? name : "UnknownRule";

    private readonly HashSet<int> syntheticRules = [.. rules.Where(static r => r.Synthetic).Select(static r => r.Id)];

    public bool IsSynthetic(int ruleId) => syntheticRules.Contains(ruleId);

    public string ParseFunctionNameForRule(int ruleId) => $"Parse_{RuleSymbol(ruleId)}";

    public string ParseFunctionName(EmitCallRef callRef)
    {
        if (callRef.Kind == EmitCallKind.OPLocalRule)
        {
            var scope = opScopeById.TryGetValue(callRef.OPScopeId, out var scopeName) ? scopeName : "UnknownScope";
            return $"Parse_{scope}_{RuleSymbol(callRef.RuleId)}";
        }
        return ParseFunctionNameForRule(callRef.RuleId);
    }

    public string ParseCall(EmitCallRef callRef) => $"{ParseFunctionName(callRef)}()";

    public string ParseCallForRule(int ruleId) => $"{ParseFunctionNameForRule(ruleId)}()";

    public string ChooseFunctionName(int ruleId) => $"Choose_{RuleSymbol(ruleId)}";

    public string SyncFunctionName(int ruleId) => $"Sync_{RuleSymbol(ruleId)}";

    public string ExpectedFunctionName(int ruleId) => $"Expected_{RuleSymbol(ruleId)}";

    public string GuardParseFunctionName(int ruleId) => $"GuardParse_{RuleSymbol(ruleId)}";

    public string GuardPlanFunctionName(int planId) => $"GuardPlan_{planId}";
}
