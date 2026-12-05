using Rdpg.Core.Ast;

namespace Rdpg.Planning.Grammar;

public sealed class SymbolContext
{
    public readonly Dictionary<int, TokenId> TokenByName = [];
    public readonly Dictionary<int, TokenId> TokenByLiteral = [];
    public readonly Dictionary<int, RuleId> GlobalRuleByName = [];
    public readonly Dictionary<int, OPSpecId> OPSpecByTargetRuleName = [];
    public readonly Dictionary<(OPSpecId, int), RuleId> OPLocalRuleByName = [];
    public readonly Dictionary<(OPSpecId, int), PatternId> PatternByName = [];
    public readonly Dictionary<OPSpecId, RuleId> AtomRuleByOPSpec = [];
    public readonly Dictionary<int, OPSpecId> OPSpecForBlock = [];
    public readonly Dictionary<OPSpecId, List<RuleId>> OPLocalRulesBySpec = [];
    public readonly Dictionary<int, SplitModeId> SplitModeByName = [];
    // Each @soft token group's base reference and the tokens it declares,
    // resolved once every token is known.
    public readonly List<(AstRef BaseRef, List<TokenId> Tokens)> SoftGroups = [];
}
