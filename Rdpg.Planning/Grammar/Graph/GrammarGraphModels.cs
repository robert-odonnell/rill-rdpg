using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Graph;

public readonly record struct GraphNodeId(int Value);

public abstract record GrammarGraphNode(GraphNodeId GraphId, SourceSpan Span);

public sealed record GrammarGraph(
    GraphNodeId GraphId,
    IReadOnlyList<GraphTokenSymbol> Tokens,
    IReadOnlyList<GraphRuleSymbol> Rules,
    IReadOnlyList<GraphPatternSymbol> Patterns,
    IReadOnlyList<GraphOPSpec> OPSpecs,
    IReadOnlyList<GraphBnfRule> BnfRules,
    IReadOnlyList<GraphRulePolicy> RulePolicies,
    IReadOnlyList<GraphPrattPlan> PrattPlans,
    IReadOnlyList<GraphGuardPlan> GuardPlans,
    IReadOnlyList<GraphRecoveryTokenSet> RecoveryTokenSets,
    IReadOnlyList<GraphRecoveryRuleSet> RecoveryRuleSets)
    : GrammarGraphNode(GraphId, SourceSpan.Empty);

public sealed record GraphTokenSymbol(
    GraphNodeId GraphId,
    SourceSpan Span,
    TokenId TokenId,
    int GroupNameTextId,
    string GroupName,
    AstTokenKeyKind KeyKind,
    int KeyTextId,
    string KeyText,
    int KindNameTextId,
    string KindName)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphRuleSymbol(
    GraphNodeId GraphId,
    SourceSpan Span,
    RuleId RuleId,
    int NameTextId,
    string Name,
    RuleScope Scope,
    OPSpecId OPScopeId)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphOPSpec(
    GraphNodeId GraphId,
    SourceSpan Span,
    OPSpecId OPSpecId,
    int TargetRuleNameTextId,
    string TargetRuleName,
    GraphRuleSymbol? TargetRule,
    IReadOnlyList<GraphRuleSymbol> LocalRules)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphPatternSymbol(
    GraphNodeId GraphId,
    SourceSpan Span,
    PatternId PatternId,
    int NameTextId,
    string Name,
    GraphOPSpec? OPSpec,
    GraphRuleSymbol? BackingRule)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphBnfRule(
    GraphNodeId GraphId,
    SourceSpan Span,
    RuleId RuleId,
    GraphRuleSymbol? Rule,
    IReadOnlyList<GraphBnfProduction> Productions)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphBnfProduction(
    GraphNodeId GraphId,
    SourceSpan Span,
    IReadOnlyList<GraphBnfSymbol> Symbols)
    : GrammarGraphNode(GraphId, Span);

public abstract record GraphBnfSymbol(GraphNodeId GraphId, SourceSpan Span, SymbolKind Kind)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphTerminalSymbol(
    GraphNodeId GraphId,
    SourceSpan Span,
    TokenId TokenId,
    GraphTokenSymbol? Token)
    : GraphBnfSymbol(GraphId, Span, SymbolKind.Terminal);

public sealed record GraphNonTerminalSymbol(
    GraphNodeId GraphId,
    SourceSpan Span,
    RuleId RuleId,
    GraphRuleSymbol? Rule)
    : GraphBnfSymbol(GraphId, Span, SymbolKind.NonTerminal);

public sealed record GraphEpsilonSymbol(GraphNodeId GraphId, SourceSpan Span)
    : GraphBnfSymbol(GraphId, Span, SymbolKind.Epsilon);

public sealed record GraphRulePolicy(
    GraphNodeId GraphId,
    SourceSpan Span,
    GraphRuleSymbol? Rule,
    bool IsStart,
    int LLk,
    IReadOnlyList<GraphTokenSymbol> FirstTokens,
    IReadOnlyList<GraphTokenSymbol> RecoverTokens)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphPrattOp(
    GraphNodeId GraphId,
    SourceSpan Span,
    PrattFixity Fixity,
    int Precedence,
    TokenId TokenId,
    GraphTokenSymbol? Token)
    : GrammarGraphNode(GraphId, Span);

public abstract record GraphPrattSuffix(GraphNodeId GraphId, SourceSpan Span, int Precedence)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphTokenPrattSuffix(
    GraphNodeId GraphId,
    SourceSpan Span,
    int Precedence,
    GraphTokenSymbol? Token,
    GraphRuleSymbol? SuffixRule)
    : GraphPrattSuffix(GraphId, Span, Precedence);

public sealed record GraphVirtualPrattSuffix(
    GraphNodeId GraphId,
    SourceSpan Span,
    int Precedence,
    GraphPatternSymbol? Pattern,
    GraphGuardPlan? GuardPlan,
    GraphRuleSymbol? SuffixRule)
    : GraphPrattSuffix(GraphId, Span, Precedence);

public sealed record GraphPrattPlan(
    GraphNodeId GraphId,
    SourceSpan Span,
    GraphOPSpec? Spec,
    GraphRuleSymbol? TargetRule,
    GraphRuleSymbol? AtomRule,
    IReadOnlyList<GraphPrattOp> PrefixOps,
    IReadOnlyList<GraphPrattOp> InfixOps,
    IReadOnlyList<GraphPrattOp> PostfixOps,
    IReadOnlyList<GraphPrattSuffix> SuffixOps,
    IReadOnlyList<GraphPatternSymbol> PatternRules)
    : GrammarGraphNode(GraphId, Span);

public abstract record GraphGuardExpr(GraphNodeId GraphId, SourceSpan Span, GuardNodeKind Kind)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphGuardOrExpr(GraphNodeId GraphId, SourceSpan Span, IReadOnlyList<GraphGuardExpr> Children)
    : GraphGuardExpr(GraphId, Span, GuardNodeKind.Or);

public sealed record GraphGuardAndExpr(GraphNodeId GraphId, SourceSpan Span, IReadOnlyList<GraphGuardExpr> Children)
    : GraphGuardExpr(GraphId, Span, GuardNodeKind.And);

public sealed record GraphGuardNotExpr(GraphNodeId GraphId, SourceSpan Span, GraphGuardExpr Child)
    : GraphGuardExpr(GraphId, Span, GuardNodeKind.Not);

public sealed record GraphGuardAtomExpr(GraphNodeId GraphId, SourceSpan Span, GraphGuardAtom Atom)
    : GraphGuardExpr(GraphId, Span, GuardNodeKind.Atom);

public sealed record GraphGuardSplitExpr(GraphNodeId GraphId, SourceSpan Span, int SplitModeId, GraphGuardExpr Child)
    : GraphGuardExpr(GraphId, Span, GuardNodeKind.Split);

public sealed record GraphGuardPlan(
    GraphNodeId GraphId,
    SourceSpan Span,
    int Limit,
    GraphGuardExpr Root)
    : GrammarGraphNode(GraphId, Span);

public sealed record GraphGuardAtom(
    GraphNodeId GraphId,
    SourceSpan Span,
    AstGuardAtomKind Kind,
    IReadOnlyList<GraphGuardArg> Args)
    : GrammarGraphNode(GraphId, Span);

public abstract record GraphGuardArg(GraphNodeId GraphId)
    : GrammarGraphNode(GraphId, SourceSpan.Empty);

public sealed record GraphTokenGuardArg(GraphNodeId GraphId, GraphTokenSymbol? Token)
    : GraphGuardArg(GraphId);

public sealed record GraphPatternGuardArg(GraphNodeId GraphId, GraphPatternSymbol? Pattern)
    : GraphGuardArg(GraphId);

public sealed record GraphRecoveryTokenSet(
    GraphNodeId GraphId,
    int Index,
    IReadOnlyList<GraphTokenSymbol> Tokens)
    : GrammarGraphNode(GraphId, SourceSpan.Empty);

public sealed record GraphRecoveryRuleSet(
    GraphNodeId GraphId,
    GraphRuleSymbol? Rule,
    GraphRecoveryTokenSet? FollowSet,
    GraphRecoveryTokenSet? SyncSet,
    GraphRecoveryTokenSet? ExpectedSet)
    : GrammarGraphNode(GraphId, SourceSpan.Empty);
