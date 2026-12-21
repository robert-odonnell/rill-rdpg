using System.Collections.ObjectModel;
using Rdpg.Core.Ast;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar.Guard;
using Rdpg.Planning.Grammar.LL;
using Rdpg.Planning.Helpers;

namespace Rdpg.Planning.Grammar;

public sealed record BnfRule(RuleId Rule, IReadOnlyList<BnfProduction> Productions, SourceSpan Span);
public sealed record BnfProduction(IReadOnlyList<BnfProductionSymbol> Symbols, SourceSpan Span);
public enum SymbolKind : byte { Terminal, NonTerminal, Epsilon }
public readonly record struct BnfProductionSymbol(SymbolKind Kind, int Id, SourceSpan Span);
public sealed record RuleDiagnostic(int Code, int MessageTextId, bool Reject);
public sealed record RulePolicy(
    RuleId Rule,
    bool IsStart,
    int LLk,
    IReadOnlyList<FirstToken> FirstTokens,
    IReadOnlyList<RecoverToken> RecoverTokens,
    SourceSpan Span,
    int SplitModeId = -1);
public readonly record struct RecoverToken(TokenId Token, SourceSpan Span);
public readonly record struct FirstToken(TokenId Token, SourceSpan Span);
public sealed record PrattPlan(
    OPSpecId Spec,
    RuleId TargetRule,
    IReadOnlyList<PrattOp> PrefixOps,
    IReadOnlyList<PrattOp> InfixOps,
    IReadOnlyList<PrattOp> PostfixOps,
    IReadOnlyList<PrattSuffix> SuffixOps,
    RuleId AtomRule,
    IReadOnlyList<PatternId> PatternRules);
public enum PrattFixity : byte { Prefix, InfixL, InfixR, Postfix }
public readonly record struct PrattOp(PrattFixity Fixity, int Prec, TokenId Token, SourceSpan Span, int Over = 0);
public enum SuffixKind : byte { Token, Virtual }
public readonly record struct PrattSuffix(SuffixKind Kind, int Prec, int TokenOrPatternId, int GuardPlanIndex, RuleId SuffixRule, SourceSpan Span);
public enum GuardNodeKind : byte { Or, And, Not, Atom, Split }
public abstract record GuardExpr(GuardNodeKind Kind, SourceSpan Span);
public sealed record GuardOrExpr(IReadOnlyList<GuardExpr> Children, SourceSpan Span) : GuardExpr(GuardNodeKind.Or, Span);
public sealed record GuardAndExpr(IReadOnlyList<GuardExpr> Children, SourceSpan Span) : GuardExpr(GuardNodeKind.And, Span);
public sealed record GuardNotExpr(GuardExpr Child, SourceSpan Span) : GuardExpr(GuardNodeKind.Not, Span);
public sealed record GuardAtomExpr(GuardAtomPlan Atom, SourceSpan Span) : GuardExpr(GuardNodeKind.Atom, Span);
public sealed record GuardSplitExpr(SplitModeId SplitModeId, GuardExpr Child, SourceSpan Span) : GuardExpr(GuardNodeKind.Split, Span);
public sealed record GuardPlan(int Limit, GuardExpr Root, SourceSpan Span);
// Level is the binding level of a Level atom, which rdpg makes for an `@attach` rule.
public sealed record GuardAtomPlan(AstGuardAtomKind Kind, IReadOnlyList<GuardAtomArgument> Args, SourceSpan Span, int Level = 0);
public enum GuardArgKind : byte { Token, Pattern }
public readonly record struct GuardAtomArgument(GuardArgKind Kind, int Id);
public readonly record struct RuleTokenSets(RuleId Rule, IReadOnlyList<int> Follow, IReadOnlyList<int> Sync, IReadOnlyList<int> Expected);
public readonly record struct GuardPatternDispatch(PatternId Pattern, RuleId Rule);
public readonly record struct RecoveryTokenSet(IReadOnlyList<int> Tokens);
public readonly record struct RecoveryRuleSet(RuleId Rule, int FollowSet, int SyncSet, int ExpectedSet);
public readonly record struct SplitMapping(
    SplitModeId Mode,
    TokenId CompositeToken,
    IReadOnlyList<TokenId> Parts,
    IReadOnlyList<int> PartWidths,
    SourceSpan Span);

public class GrammarModel
{
    private bool isFinalized;

    internal SymbolContext? SymbolContext { get; private set; }
    internal SymbolResolver? SymbolResolver { get; private set; }

    // Symbols
    public ModelList<TokenSymbol> Tokens { get; }
    public ModelList<RuleSymbol> Rules { get; }
    public ModelList<PatternSymbol> Patterns { get; }
    public ModelList<OPSpecSymbol> OPSpecs { get; }
    public ModelList<SplitModeSymbol> SplitModes { get; }
    public ModelList<AstSplitDecl> SplitDecls { get; }
    public ModelList<SplitMapping> SplitMappings { get; }

    // LL
    public ModelList<BnfRule> BnfRules { get; }
    public ModelList<RulePolicy> RulePolicies { get; }
    public ModelSet<int> GuardedOptionalRules { get; }
    // A rule carrying `@guard` maps to the guard plan that gates it at every
    // decision point where a production leads with that rule.
    public ModelMap<int, int> RuleGuardPlans { get; }
    // A `@virtual` rule is chosen by its guard alone: a production leading with
    // it claims no lookahead token.
    public ModelSet<int> VirtualRules { get; }

    // Rules declared `@sealed`: what one parses takes no further operator
    // (RDPG-ANALYSIS-019).
    public ModelSet<int> SealedRules { get; }

    public ModelMap<int, RuleDiagnostic> RuleDiagnostics { get; }

    // Entries of an `@operators` table declared `@leveled`: a postfix or suffix
    // operator binds only to an operand at least as tight as itself (RDPG-ANALYSIS-020).
    public ModelSet<int> LeveledRules { get; }

    // The levels operator tables declare with `@level name { ... }`, by the name's
    // text: the binding power each name stands for (RDPG-GRAMMAR-007(5)).
    public ModelMap<int, int> LevelNames { get; }

    // `@attach(name)` on an entry of a `@leveled` table: the binding power an LL
    // rule enters the entry at (RDPG-GRAMMAR-015(3), RDPG-GRAMMAR-016(2)).
    public ModelMap<int, int> LeveledEntries { get; }

    // `@attach(name)` on any other rule: the binding level it stands at as an
    // operand (RDPG-GRAMMAR-015(2), RDPG-ANALYSIS-021).
    public ModelMap<int, int> RuleLevels { get; }
    // A soft token (from a `@soft(Base)` token group) is a word the grammar
    // names, but also its base token wherever the grammar expects that: maps
    // soft token id to base token id.
    public ModelMap<int, int> SoftTokens { get; }
    // Node kinds the host builds itself, from the `@nodes` block, in order.
    public ModelList<(int NameTextId, SourceSpan Span)> HostNodes { get; }
    public ModelList<int> OptionalRules { get; }
    public ModelList<int> RepeatRules { get; }
    public ModelMap<int, SplitModeId> RuleSplitScopes { get; }

    // Pratt
    public ModelList<PrattPlan> PrattPlans { get; }
    public ModelList<IReadOnlyList<RuleId>> OPLocalRuleGroups { get; }

    // Guards
    public ModelList<GuardPlan> GuardPlans { get; }
    public ModelSet<int> GuardRequiredPlans { get; }
    public ModelSet<int> GuardRequiredPatterns { get; }
    public ModelSet<int> GuardRequiredRules { get; }
    public ModelSet<int> ReachableRules { get; }
    public ModelList<RuleTokenSets> RuleTokenSets { get; }
    public ModelList<GuardPatternDispatch> GuardPatternDispatchTable { get; }
    public ModelList<RecoveryTokenSet> RecoveryTokenSets { get; }
    public ModelList<RecoveryRuleSet> RecoveryRuleSets { get; }
    
    // LL Decisions
    public ModelList<LLDecisionPlan> LLDecisionPlans { get; }
    public ModelList<LLConflict> LLConflicts { get; }

    // LL Sets
    public BitSet Nullable { get; private set; } = BitSet.Empty;
    public IReadOnlyList<BitSet> First { get; private set; } = [];
    public IReadOnlyList<BitSet> Follow { get; private set; } = [];
    public IReadOnlyList<IReadOnlyDictionary<int, BitSet>> Follow2 { get; private set; } = [];

    public GrammarModel()
    {
        Tokens = new(this);
        Rules = new(this);
        Patterns = new(this);
        OPSpecs = new(this);
        SplitModes = new(this);
        SplitDecls = new(this, d => d with { Parts = Copy(d.Parts) });
        SplitMappings = new(this, m => m with { Parts = Copy(m.Parts), PartWidths = Copy(m.PartWidths) });
        BnfRules = new(this, r => r with
        {
            Productions = Copy(r.Productions.Select(p => p with { Symbols = Copy(p.Symbols) }))
        });
        RulePolicies = new(this, p => p with { FirstTokens = Copy(p.FirstTokens), RecoverTokens = Copy(p.RecoverTokens) });
        GuardedOptionalRules = new(this);
        RuleGuardPlans = new(this);
        VirtualRules = new(this);
        SealedRules = new(this);
        RuleDiagnostics = new(this);
        LeveledRules = new(this);
        LevelNames = new(this);
        LeveledEntries = new(this);
        RuleLevels = new(this);
        SoftTokens = new(this);
        HostNodes = new(this);
        OptionalRules = new(this);
        RepeatRules = new(this);
        RuleSplitScopes = new(this);
        PrattPlans = new(this, p => p with
        {
            PrefixOps = Copy(p.PrefixOps), InfixOps = Copy(p.InfixOps), PostfixOps = Copy(p.PostfixOps),
            SuffixOps = Copy(p.SuffixOps), PatternRules = Copy(p.PatternRules)
        });
        OPLocalRuleGroups = new(this, Copy);
        GuardPlans = new(this, p => p with { Root = CopyGuard(p.Root) });
        GuardRequiredPlans = new(this);
        GuardRequiredPatterns = new(this);
        GuardRequiredRules = new(this);
        ReachableRules = new(this);
        RuleTokenSets = new(this, s => s with { Follow = Copy(s.Follow), Sync = Copy(s.Sync), Expected = Copy(s.Expected) });
        GuardPatternDispatchTable = new(this);
        RecoveryTokenSets = new(this, s => s with { Tokens = Copy(s.Tokens) });
        RecoveryRuleSets = new(this);
        LLDecisionPlans = new(this, p => p with
        {
            Entries = Copy(p.Entries),
            LookaheadEntries = Copy(p.LookaheadEntries.Select(e => e with { Lookahead = Copy(e.Lookahead) })),
            GuardEntries = p.GuardEntries is null ? null : Copy(p.GuardEntries.Select(e => e with
            {
                Continuations = e.Continuations is null ? null : Copy(e.Continuations.Select(Copy))
            }))
        });
        LLConflicts = new(this, c => c with { CandidateProdIndices = Copy(c.CandidateProdIndices) });
    }

    // RDPG-ANALYSIS-012: own nested facts too, including caller-supplied arrays.
    private sealed class Snapshot<T>(IEnumerable<T> source) : ReadOnlyCollection<T>(source.ToArray());

    private static IReadOnlyList<T> Copy<T>(IEnumerable<T> values) => values as Snapshot<T> ?? new Snapshot<T>(values);

    private static GuardExpr CopyGuard(GuardExpr guard) => guard switch
    {
        GuardOrExpr g => g with { Children = Copy(g.Children.Select(CopyGuard)) },
        GuardAndExpr g => g with { Children = Copy(g.Children.Select(CopyGuard)) },
        GuardNotExpr g => g with { Child = CopyGuard(g.Child) },
        GuardSplitExpr g => g with { Child = CopyGuard(g.Child) },
        GuardAtomExpr g => g with { Atom = g.Atom with { Args = Copy(g.Atom.Args) } },
        _ => guard
    };

    public bool IsFinalized => isFinalized;

    internal void SetSymbolContext(SymbolContext symbols, SymbolResolver? resolver)
    {
        ThrowIfFinalized();
        SymbolContext = symbols;
        SymbolResolver = resolver;
    }

    public GrammarBuilder CreateBuilder()
    {
        ThrowIfFinalized();
        return new(this);
    }

    public void ReplaceGuardStorage(List<GuardPlan> plans)
    {
        ThrowIfFinalized();
        GuardPlans.Clear();
        GuardPlans.AddRange(plans);
    }

    public void ReplaceGuardRequiredPlans(HashSet<int> planIds)
    {
        ThrowIfFinalized();
        GuardRequiredPlans.Clear();
        GuardRequiredPlans.UnionWith(planIds);
    }

    public void ResetLLDecisionStorage()
    {
        ThrowIfFinalized();
        LLDecisionPlans.Clear();
        LLConflicts.Clear();
    }

    public void SetLLSets(BitSet nullable, BitSet[] first, BitSet[] follow, Dictionary<int, BitSet>[] follow2)
    {
        ThrowIfFinalized();
        // The analysis workspace can keep changing its inputs after publication.
        Nullable = nullable.AsReadOnly();
        First = Copy(first.Select(s => s.AsReadOnly()));
        Follow = Copy(follow.Select(s => s.AsReadOnly()));
        Follow2 = Copy(follow2.Select(map => new ReadOnlyDictionary<int, BitSet>(
            map.ToDictionary(entry => entry.Key, entry => entry.Value.AsReadOnly()))));
    }

    // RDPG-ANALYSIS-012: check finalization before remapping any plan reference.
    internal void ApplyGuardCompaction(GuardReducedData reduced)
    {
        ThrowIfFinalized();
        for (var i = 0; i < PrattPlans.Count; i++)
        {
            var plan = PrattPlans[i];
            var remappedSuffixes = new PrattSuffix[plan.SuffixOps.Count];
            for (var si = 0; si < plan.SuffixOps.Count; si++)
            {
                var suffix = plan.SuffixOps[si];
                if (suffix.GuardPlanIndex < 0)
                {
                    remappedSuffixes[si] = suffix;
                    continue;
                }

                remappedSuffixes[si] = reduced.PlanMap.TryGetValue(suffix.GuardPlanIndex, out var newIndex)
                    ? suffix with { GuardPlanIndex = newIndex }
                    : suffix with { GuardPlanIndex = -1 };
            }

            PrattPlans.Set(i, plan with { SuffixOps = remappedSuffixes });
        }

        foreach (var ruleId in RuleGuardPlans.Keys.ToList())
        {
            var guardPlanIndex = RuleGuardPlans[ruleId];
            RuleGuardPlans.Set(ruleId, reduced.PlanMap.TryGetValue(guardPlanIndex, out var newIndex)
                ? newIndex
                : -1);
        }

        // Decision plans are built before this compaction runs, so the guard
        // indices they already carry are renumbered here too.
        for (var i = 0; i < LLDecisionPlans.Count; i++)
        {
            var decision = LLDecisionPlans[i];
            if (decision.GuardEntries is null || decision.GuardEntries.Count == 0)
            {
                continue;
            }

            var remappedEntries = new LLGuardEntry[decision.GuardEntries.Count];
            for (var ei = 0; ei < decision.GuardEntries.Count; ei++)
            {
                var entry = decision.GuardEntries[ei];
                remappedEntries[ei] = entry.GuardPlanIndex < 0
                    ? entry
                    : entry with
                    {
                        GuardPlanIndex = reduced.PlanMap.TryGetValue(entry.GuardPlanIndex, out var mapped) ? mapped : -1
                    };
            }

            LLDecisionPlans.Set(i, decision with { GuardEntries = remappedEntries });
        }

        ReplaceGuardStorage(reduced.Plans);
        ReplaceGuardRequiredPlans([..Enumerable.Range(0, GuardPlans.Count)]);
    }

    // RDPG-ANALYSIS-012: the model owns the replacement of all captured facts.
    internal void ReplaceAnalyzedFacts(AnalysisResult facts)
    {
        ThrowIfFinalized();
        SetLLSets(facts.Nullable, facts.First, facts.Follow, facts.Follow2);
        RuleTokenSets.Clear();
        RuleTokenSets.AddRange(facts.RuleTokenSets);

        ReachableRules.Clear();
        ReachableRules.UnionWith(facts.ReachableRuleIds);

        GuardRequiredPlans.Clear();
        GuardRequiredPlans.UnionWith(facts.RequiredGuardPlanIds);
        GuardRequiredPatterns.Clear();
        GuardRequiredPatterns.UnionWith(facts.RequiredGuardPatternIds);
        GuardRequiredRules.Clear();
        GuardRequiredRules.UnionWith(facts.RequiredGuardRuleIds);

        SplitMappings.Clear();
        foreach (var mapping in facts.SplitMappings)
        {
            SplitMappings.Add(new SplitMapping(
                mapping.Mode,
                mapping.CompositeToken,
                mapping.Parts,
                mapping.PartWidths,
                SourceSpan.Empty));
        }
    }

    public void FinalizeForEmission()
    {
        ThrowIfFinalized();
        ValidateInvariants();
        // Lowering's transient lookup tables serve no purpose in emission.
        SymbolContext = null;
        SymbolResolver = null;
        isFinalized = true;
    }

    private void ValidateInvariants()
    {
        for (var i = 0; i < PrattPlans.Count; i++)
        {
            var plan = PrattPlans[i];
            for (var si = 0; si < plan.SuffixOps.Count; si++)
            {
                var suffix = plan.SuffixOps[si];
                if (suffix.GuardPlanIndex >= GuardPlans.Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(PrattPlans), $"Pratt suffix {si} references guard plan {suffix.GuardPlanIndex}, but only {GuardPlans.Count} plan(s) exist.");
                }
            }
        }

        for (var i = 0; i < GuardPlans.Count; i++)
        {
            if (GuardPlans[i].Root is null)
            {
                throw new ArgumentOutOfRangeException(nameof(GuardPlans), $"Guard plan {i} has a null root.");
            }
        }
    }

    internal void ThrowIfFinalized()
    {
        if (isFinalized)
        {
            throw new InvalidOperationException("Grammar model has been finalized and can no longer be mutated.");
        }
    }

}

