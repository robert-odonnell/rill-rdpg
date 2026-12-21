namespace Rdpg.Core.Emit;

public abstract record EmitSection;

public sealed record EmitTokensTable(IReadOnlyList<EmitToken> Tokens, IReadOnlyList<EmitSoftToken>? SoftTokens = null) : EmitSection;
public sealed record EmitNameTable(
    IReadOnlyList<EmitRuleName> Rules,
    IReadOnlyList<EmitOPScopeName> OPScopeTargets,
    IReadOnlyList<string>? HostNodes = null,
    int StartRule = -1) : EmitSection;
public sealed record EmitTokenSetsTable(IReadOnlyList<EmitTokenSet> TokenSets) : EmitSection;
public sealed record EmitSplitPoliciesTable(
    IReadOnlyList<EmitSplitMode> Modes,
    IReadOnlyList<EmitSplitMapping> Mappings) : EmitSection;
public sealed record EmitGuardsTable(
    IReadOnlyList<EmitGuardPlan> GuardPlans,
    IReadOnlyList<EmitGuardNode> GuardNodes,
    IReadOnlyList<EmitGuardAtom> GuardAtoms,
    IReadOnlyList<EmitGuardPatternDispatch> GuardPatternDispatch,
    IReadOnlyList<EmitGuardRulePayload> GuardRules) : EmitSection;

public sealed record EmitDecisionsTable(
    IReadOnlyList<EmitDecisionPlan> Decisions,
    IReadOnlyList<EmitDecisionFunction> Functions) : EmitSection;

public sealed record EmitDecisionFunction(int RuleId, int PlanId);

public sealed record EmitRecoveryTable(IReadOnlyList<EmitRecoveryFunc> RecoveryFuncs) : EmitSection;

public sealed record EmitPrattTable(IReadOnlyList<EmitPrattSpec> PrattSpecs) : EmitSection;

public sealed record EmitPrattUnit(int SpecIndex) : EmitSection;

// `Spelling` is the quoted text a token def declares, without its quotes.
public sealed record EmitToken(int Id, string KindName);
public sealed record EmitSoftToken(int Token, int Base);
// `Synthetic` marks a rule rdpg made rather than one the grammar declares.
public sealed record EmitRuleName(int Id, string Name, bool Synthetic = false);
public sealed record EmitOPScopeName(int Id, string TargetRuleName);
public sealed record EmitTokenSet(int Id, IReadOnlyList<int> Tokens);
public sealed record EmitSplitMode(int Id, string Name);
public sealed record EmitSplitMapping(
    int ModeId,
    int CompositeTokenId,
    IReadOnlyList<int> Parts,
    IReadOnlyList<int> PartWidths);

public sealed record EmitGuardPlan(int PlanId, int Limit, int RootNode);

public enum EmitGuardNodeKind : byte { Or, And, Not, Atom, Split }
public enum EmitGuardAtomKind : byte { Any, Sequence, Try, Newline, Level }
public enum EmitGuardArgKind : byte { Token, Pattern }
public enum EmitGuardSymbolKind : byte { Terminal, NonTerminal, Epsilon }

public sealed record EmitGuardNode(EmitGuardNodeKind Kind, IReadOnlyList<int> Children, int AtomIndex, int SplitModeId = -1);
// Level is the binding level a Level atom allows its rule at (RDPG-ANALYSIS-021).
public sealed record EmitGuardAtom(EmitGuardAtomKind Kind, IReadOnlyList<EmitGuardArg> Args, int Level = 0);
public sealed record EmitGuardArg(EmitGuardArgKind Kind, int Id);
public sealed record EmitGuardPatternDispatch(int PatternId, int RuleId);
// Decision, when present, is the parser's own choice among the productions,
// which a guard's trial parse makes the same way.
// SealLevel is an `@attach` rule's level: the trial fails where its operand is read tighter
// (RDPG-ANALYSIS-021(1)) and, unless the rule is also Sealed, is sealed above it (RDPG-RECOVERY-022).
public sealed record EmitGuardRulePayload(int RuleId, IReadOnlyList<EmitGuardProduction> Productions, EmitDecisionPlan? Decision = null, int SplitModeId = -1, bool Sealed = false, int? SealLevel = null);
public sealed record EmitGuardProduction(IReadOnlyList<EmitGuardProductionSymbol> Symbols);
public sealed record EmitGuardProductionSymbol(EmitGuardSymbolKind Kind, int Id);

public enum EmitDispatchKind : byte { Switch1, IfChain1, SwitchK, GuardedDispatch, Fallback, Guarded }
public abstract record EmitNoMatchAction;
public sealed record EmitNoMatchNone : EmitNoMatchAction;
public sealed record EmitNoMatchSync(int RuleId) : EmitNoMatchAction;
public sealed record EmitNoMatchReturn : EmitNoMatchAction;
public sealed record EmitNoMatchLoopContinue : EmitNoMatchAction;
public sealed record EmitNoMatchFail : EmitNoMatchAction;

public sealed record EmitNoMatchPlan(IReadOnlyList<EmitNoMatchAction> Actions);

public sealed record EmitDecisionPlan(
    int PlanId,
    EmitDispatchKind Kind,
    int LookaheadDepth,
    IReadOnlyList<EmitDecisionEntry> Entries,
    IReadOnlyList<EmitDecisionLookaheadEntry> LookaheadEntries,
    IReadOnlyList<int> OrderedCases,
    int DefaultProdIndex,
    int CoverageSetId,
    IReadOnlyList<int> GateSetIds,
    IReadOnlyList<EmitDecisionGuardEntry>? GuardEntries = null);

public sealed record EmitDecisionEntry(int LookaheadTokenId, int ProdIndex);
// Selects ProdIndex when LookaheadTokenIds is the longest entry prefix of the
// upcoming tokens; an entry that longer entries extend is their fallback.
public sealed record EmitDecisionLookaheadEntry(IReadOnlyList<int> LookaheadTokenIds, int ProdIndex);

// One step of a lookahead token's guarded candidate chain. GuardPlanId >= 0 tests
// that guard plan and takes ProdIndex when it holds; -1 is the chain's
// unconditional terminal.
//
// GuardPlanId -1 with Continuations set takes ProdIndex when the tokens after
// the lookahead begin one of the continuations; LookaheadTokenId -1 is a
// @virtual production's guard, tried for any token no other entry claims.
public sealed record EmitDecisionGuardEntry(
    int LookaheadTokenId,
    int GuardPlanId,
    int ProdIndex,
    IReadOnlyList<IReadOnlyList<int>>? Continuations = null);

public sealed record EmitRecoveryFunc(int RuleId, int FollowSetId, int SyncSetId, int ExpectedSetId);

public sealed record EmitPrattSpec(
    int RuleId,
    int AtomRuleId,
    EmitCallRef AtomCall,
    IReadOnlyList<EmitPrefixOp> PrefixOps,
    IReadOnlyList<EmitPostfixOp> PostfixOps,
    IReadOnlyList<EmitInfixOp> InfixOps,
    IReadOnlyList<EmitTokenSuffix> TokenSuffixes,
    IReadOnlyList<EmitVirtualSuffix> VirtualSuffixes,
    // A postfix or suffix operator binds only to an operand at least as tight
    // as itself (RDPG-ANALYSIS-020).
    bool Leveled = false,
    // The binding power the loop starts at when an LL rule enters the table.
    int Entry = 0,
    // The loop records where its operand begins and how tightly it is bound,
    // for the `@attach` rules a decision there asks (RDPG-ANALYSIS-021).
    bool Operands = false);

public sealed record EmitPrefixOp(int TokenId, int Prec);
public sealed record EmitPostfixOp(int TokenId, int Prec);
public sealed record EmitInfixOp(int TokenId, int Prec, bool RightAssociative, int Over = 0);
public sealed record EmitTokenSuffix(int TokenId, int Prec, EmitCallRef Call);
public sealed record EmitVirtualSuffix(int RuleId, int Prec, int GuardPlanId, EmitCallRef Call);

public enum EmitParserFunctionKind : byte { LLRule, OPLocalRule }
public enum EmitCallKind : byte { GlobalRule, OPLocalRule }
public sealed record EmitCallRef(int RuleId, EmitCallKind Kind, int OPScopeId);

public sealed record EmitParserFunction(
    EmitParserFunctionKind Kind,
    int RuleId,
    EmitCallRef SelfCall,
    int? DecisionPlanId,
    IReadOnlyList<EmitInstruction> Instructions) : EmitSection;

public abstract record EmitInstruction;
public sealed record EmitBeginNode(int RuleId) : EmitInstruction;
public sealed record EmitEndNode(int RuleId) : EmitInstruction;
// The rule just parsed is `@sealed`: no operator continues it (RDPG-CONTRACT-013(4)).
public sealed record EmitSeal : EmitInstruction;
// The `@attach` rule just parsed ends its operand at its level: no tighter operator continues it (RDPG-RECOVERY-022).
public sealed record EmitSealAt(int Level) : EmitInstruction;
// An `@attach` rule about to be parsed checks its level (RDPG-ANALYSIS-021(1)).
public sealed record EmitRequireLevel(int Level) : EmitInstruction;
public sealed record EmitRuleDiagnostic(int Code, string Message, bool Reject) : EmitInstruction;
public sealed record EmitBeginSplit(int SplitModeId) : EmitInstruction;
public sealed record EmitEndSplit : EmitInstruction;
public sealed record EmitExpectToken(int TokenId) : EmitInstruction;
public sealed record EmitCallRule(EmitCallRef Call) : EmitInstruction;
public sealed record EmitPrattParse(int ExprRuleId) : EmitInstruction;
public sealed record EmitOptionalExpr(int StartSetId, EmitCallRef Call) : EmitInstruction;
public sealed record EmitOptionalExprList(int StartSetId, EmitCallRef Call, int SeparatorTokenId) : EmitInstruction;
public sealed record EmitReturn : EmitInstruction;
public sealed record EmitCaseTransfer : EmitInstruction;
public sealed record EmitLoopContinue : EmitInstruction;
public sealed record EmitBeginDispatch(int PlanId, EmitNoMatchPlan NoMatch) : EmitInstruction;
public sealed record EmitBeginCaseRegion(int ProdIndex) : EmitInstruction;
public sealed record EmitEndCaseRegion : EmitInstruction;
public sealed record EmitEndDispatch : EmitInstruction;
public sealed record EmitBeginLoop(
    int StopSetId,
    IReadOnlyList<EmitDecisionEntry> Entries,
    IReadOnlyList<EmitDecisionLookaheadEntry> BodyLookaheadEntries,
    IReadOnlyList<EmitDecisionLookaheadEntry> ExitLookaheadEntries,
    EmitCallRef? RecoveryCall = null) : EmitInstruction;
public sealed record EmitEndLoop : EmitInstruction;
public sealed record EmitBeginOptionalTokens(int StartSetId, IReadOnlyList<EmitDecisionEntry> Entries) : EmitInstruction;
public sealed record EmitEndOptionalTokens : EmitInstruction;
