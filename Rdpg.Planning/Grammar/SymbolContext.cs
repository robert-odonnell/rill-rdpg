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
    public readonly Dictionary<OPSpecId, List<RuleId>> OPLocalRulesBySpec = [];
    // Every production, by name, as the grammar declares it.
    public readonly Dictionary<int, AstRuleDecl> RuleDeclByName = [];
    // The `@operators` tables by name, and each level by its name: its table and
    // its place in it, loosest first (RDPG-GRAMMAR-007).
    public readonly Dictionary<int, AstOperatorsBlock> OperatorTableByName = [];
    public readonly Dictionary<int, (AstOperatorsBlock Table, int Index)> LevelByName = [];
    // The entry each `@op(Table)` production is, and the table it reads.
    public readonly Dictionary<OPSpecId, (AstRuleDecl Entry, AstOperatorsBlock? Table)> EntryBySpec = [];
    public readonly Dictionary<int, SplitModeId> SplitModeByName = [];
    // Each @soft token group's base reference and the tokens it declares,
    // resolved once every token is known.
    public readonly List<(AstRef BaseRef, List<TokenId> Tokens)> SoftGroups = [];
}
