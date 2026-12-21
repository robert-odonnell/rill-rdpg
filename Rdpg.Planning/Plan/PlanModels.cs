using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Plan;

public enum PlanFunctionKind : byte { LLRule, OPLocalRule }
public enum PlanCallKind : byte { GlobalRule, OPLocalRule }
public abstract record PlanOperation;
public abstract record PlanOptionalRule(RuleId Rule) : PlanOperation;
public record PlanMarkNode(RuleId Rule) : PlanOperation;
public record PlanCommitNode(RuleId Rule) : PlanOperation;
public record PlanSeal : PlanOperation;
public record PlanSealAt(int Level) : PlanOperation;
// An `@attach` rule checks its level where it begins (RDPG-ANALYSIS-021(1)).
public record PlanRequireLevel(int Level) : PlanOperation;
public record PlanRuleDiagnostic(int Code, string Message, bool Reject) : PlanOperation;
public record PlanBeginSplit(int SplitModeId) : PlanOperation;
public record PlanEndSplit : PlanOperation;
public record PlanExpectTok(TokenId Token) : PlanOperation;
public record PlanCallRule(RuleId Rule, PlanCallKind Kind, OPSpecId OpScope) : PlanOperation;
public record PlanReturn : PlanOperation;
public record PlanCaseTransfer : PlanOperation;
public record PlanLoopContinue : PlanOperation;
public record PlanDecisionEntry(TokenId Lookahead, int ProdIndex);
// Matched by longest prefix, as LLLookaheadEntry is.
public record PlanDecisionLookaheadEntry(TokenId[] Lookahead, int ProdIndex);
public record PlanDecisionGuardEntry(TokenId Lookahead, int GuardPlanIndex, int ProdIndex, TokenId[][]? Continuations = null);
public record PlanDecisionCase(int ProdIndex, PlanOperation[] Actions);
public enum PlanDispatchKind : byte { Switch1, IfChain1, SwitchK, GuardedDispatch, Fallback, Guarded }
public enum PlanNoMatchActionKind : byte { None, Sync, Return, LoopContinue, Fail }
public record PlanNoMatchPlan(PlanNoMatchActionKind Kind, RuleId Rule);
public record PlanDispatchPlan(
    PlanDispatchKind Kind,
    int LookaheadDepth,
    PlanDecisionEntry[] Entries,
    PlanDecisionLookaheadEntry[] LookaheadEntries,
    int[] OrderedCases,
    int DefaultProdIndex,
    int CoverageSet,
    int[] GateSets,
    PlanDecisionGuardEntry[]? GuardEntries = null);
public record PlanDispatch(PlanDispatchPlan Plan, PlanDecisionCase[] Cases, PlanNoMatchPlan NoMatch) : PlanOperation;
public record PlanLoop(
    RuleId Rule,
    PlanDecisionEntry[] BodyEntries,
    PlanDecisionLookaheadEntry[] BodyLookaheadEntries,
    PlanDecisionLookaheadEntry[] ExitLookaheadEntries,
    PlanDecisionCase[] BodyCases,
    int StopSet,
    PlanCallRule? RecoveryCall = null) : PlanOptionalRule(Rule);
public record PlanOptionalTokens(RuleId Rule, int StartSet, PlanDecisionEntry[] BodyEntries, PlanDecisionCase[] BodyCases) : PlanOptionalRule(Rule);
public record PlanOptionalExpr(RuleId Rule, RuleId ExprRule, int StartSet, PlanCallKind ExprKind, OPSpecId ExprOpScope) : PlanOptionalRule(Rule);
public record PlanOptionalExprList(RuleId Rule, RuleId ElemRule, TokenId Separator, int StartSet, PlanCallKind ElemKind, OPSpecId ElemOpScope) : PlanOptionalRule(Rule);
public record PlanOptionalEmptyOr(RuleId Rule, RuleId BodyRule) : PlanOperation;
public record PlanFunction(PlanFunctionKind Kind, RuleId Rule, PlanOperation[] Ops);
public record PlanTokenSuffixRule(TokenId Token, int Prec, RuleId SuffixRule);
public record PlanVirtualSuffix(RuleId Rule, int Prec, int GuardPlanIndex, PlanCallKind Kind, OPSpecId OpScope);
public record PlanPrefixOp(TokenId Token, int Prec);
public record PlanPrattTable(int PlanIndex, short[] InfixBp, byte[] InfixRight, short[] PostfixBp);
public record PlanTokenSet(TokenId[] Tokens);
public record PlanRuleStartSet(RuleId Rule, int TokenSet);
public readonly record struct PlanSplitMode(SplitModeId ModeId, int NameTextId);
public sealed record PlanSplitMapping(
    SplitModeId ModeId,
    TokenId CompositeToken,
    TokenId[] Parts,
    int[] PartWidths);
public enum PlanGrammarSymbolKind : byte { Terminal, NonTerminal, Epsilon }
public record PlanGrammarSymbol(PlanGrammarSymbolKind Kind, int Id);
public record PlanGrammarProduction(PlanGrammarSymbol[] Symbols);
// Decision is how the parser chooses among the productions, so a guard's trial
// parse of the rule chooses the same way; null for a single production.
// SplitModeId is the rule's own `@split` scope, which a trial parse of the
// rule honours just as the rule's parse function does; -1 when it has none.
public record PlanGrammarRule(RuleId Rule, PlanGrammarProduction[] Productions, PlanDispatchPlan? Decision = null, int SplitModeId = -1, bool Sealed = false, int? SealLevel = null);
public readonly record struct PlanRuleCallMetadata(PlanCallKind Kind, OPSpecId OPScope);
public record PlanPrattProductionPayload(int[] ProductionIndices, PlanDecisionCase[] ProductionCases);
public record PlanPrattLocalRule(RuleId Rule, PlanPrattProductionPayload Productions);
public record PlanPrattExpr(
    RuleId Rule,
    int PlanIndex,
    int TableIndex,
    RuleId AtomRule,
    PlanCallKind AtomKind,
    OPSpecId AtomOpScope,
    PlanPrattProductionPayload AtomProductions,
    PlanPrefixOp[] PrefixOps,
    PlanTokenSuffixRule[] TokenSuffixes,
    PlanVirtualSuffix[] VirtualSuffixes,
    PlanPrattLocalRule[] LocalRules,
    bool Leveled = false,
    // Infix tokens with the level their left operand must reach (`@over`).
    (int Token, int Over)[]? InfixOver = null,
    // `@attach(name)` on the table: the binding power an LL rule enters the loop at.
    int Entry = 0,
    // The loop records its operand's floor for `@attach` rules (RDPG-ANALYSIS-021).
    bool Operands = false);
public sealed record ParserPlan(
    PlanFunction[] Functions,
    PlanTokenSet[] TokenSets,
    PlanRuleStartSet[] RuleStartSets,
    PlanPrattExpr[] PrattExprs,
    PlanPrattTable[] PrattTables,
    RecoveryTokenSet[] RecoveryTokenSets,
    RecoveryRuleSet[] RecoveryRuleSets,
    GuardPlan[] GuardPlans,
    GuardPatternDispatch[] GuardPatternDispatch,
    PlanGrammarRule[] GuardGrammarRules,
    int[] ReachableRuleIds,
    int[] RequiredGuardPlanIds,
    int[] RequiredGuardRuleIds,
    PlanSplitMode[] SplitModes,
    PlanSplitMapping[] SplitMappings,
    int[] TokenKindIds,
    int[] RuleIds,
    PlanRuleCallMetadata[] RuleCallMetadata,
    int[] OPScopeTargetIds,
    PlanSoftToken[] SoftTokens,
    int[] HostNodeNameIds,
    bool[] SyntheticRules,
    int StartRule);

// A soft token and the base token it stands in for (RDPG-GRAMMAR-004(3)).
public readonly record struct PlanSoftToken(int Token, int Base);


