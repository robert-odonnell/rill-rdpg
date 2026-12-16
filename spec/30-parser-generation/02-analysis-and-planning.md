---
id: RDPG-ANALYSIS
title: Analysis and planning
part: parser-generation
authority: NORMATIVE
version: 0.2
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
---

# Analysis and planning

This chapter specifies the Analysis and Plan-building stages of the Rdpg pipeline: turning a lowered `GrammarModel` into an `AnalysisResult` snapshot of derived grammar facts, then applying the snapshot to a lowered model to build a `ParserPlan` ready for neutral-model emission. In scope: LL(1)/LL(k) lookahead computation and dispatch-conflict resolution, Pratt/`@op` precedence lowering, guard-expression liveness and required-surface computation, `@start`-rooted reachability pruning, `@split` composite-token decomposition, structural grammar validation, and the plan-stage dispatch/loop/optional lowering and terminal-action materialization that turns those facts into executable dispatch.

It does not own the grammar meta-language's own lexing/syntax/attribute extraction that produces the `GrammarModel` in the first place (chapter 01), nor the generated parser's runtime recovery/execution contract or host-facing emitted contract (chapters 03-04). Guard evaluation and trial parsing at runtime are outside this chapter; this chapter specifies the compile-time representation supplied to that runtime.

## Why LL, and where it stops

rdpg generates recursive-descent parsers for LL(k) grammars. It accepts some ambiguity and settles it by fixed rules. In the dangling `else`, an optional part that can take a token takes it, so the `else` binds to the nearest `if` (RDPG-ANALYSIS-004(2)); and a production that takes a token only conditionally is tried before the unconditional choice (RDPG-ANALYSIS-015). Other ambiguity the grammar settles itself, with `@ll(k)` lookahead, guards and soft tokens. Whatever is left is an `LL_CONFLICT` error (RDPG-ANALYSIS-004(4)).

A production that recurses on its own leftmost symbol would recurse before consuming any input, so left recursion is an error (RDPG-RECOVERY-009). A grammar usually needs left recursion to build an operator expression tree. For that, rdpg provides a safe escape from LL parsing into a Pratt binding-power parse through the `@op` block (RDPG-GRAMMAR-007, RDPG-ANALYSIS-006, RDPG-ANALYSIS-017).

## Why analysis and planning are separate

Analysis runs the conflict planner so that a grammar author gets `LL_CONFLICT` even when only analysis is requested, then keeps facts rather than plans (RDPG-ANALYSIS-001(1), (2), RDPG-ANALYSIS-002(1), (2)). Persisting only facts lets planning reproduce its decisions on a clean model without inheriting mutable planner state. A fresh model is supported, not required: a normal build passes the same model and its snapshot on to planning.

The Pratt candidate order and tie rules (RDPG-ANALYSIS-017(1), (2)) follow the usual way of writing a Pratt parser. Binding power decides whether an operator is eligible at the current depth; fixity order resolves competing readings at the same cursor, so that a guarded generic-call suffix such as Rill's `<T>(x)` is tried before `<` is taken as a comparison. The inclusive tie allows equal-power continuation, and `bp + 1` against `bp` on the right operand gives left against right associativity.

Leveled tables and sealing change what may follow an operand. TypeScript needs leveling to keep a tight call suffix from attaching to a looser cast, and sealing for arrow functions. They are opt-in so that a grammar asking for neither keeps its old loop and pays for neither check (RDPG-ANALYSIS-019(2), RDPG-ANALYSIS-020(4)). That promise belongs to these two features; there is no general rule that a change leaves generated output unchanged, and none should be inferred.

`@split` is declared, never inferred (RDPG-ANALYSIS-009). Spellings can show that a decomposition is possible, but only the grammar can say where it is legal and which one it wants: Rill's angle mode splits `>>=` into `>`, `>`, `=` while ordinary expressions still see one assignment operator. Exact concatenation and fixed widths let the runtime give each part its real source span. The two limits on split rules in RDPG-ANALYSIS-018(4) are by design; there is no commitment to remove them unless a case is made.

Only a virtual suffix takes a `@guard` (RDPG-ANALYSIS-006(2)). Other operators are selected by their token; a virtual suffix needs a predicate to recognise what a token alone cannot, such as TypeScript's postfix increment only when no line break intervenes. A guard on another fixity would claim to constrain a path that never consults it.

## Model

```mermaid
flowchart TB
    GM["GrammarModel (from lowering)"]
    subgraph Analysis["AnalysisPipeline.Analyze (fixed order)"]
        P1["Split-policy validation"] --> P2["LL-set computation"]
        P2 --> P3["Recovery-token-set computation"]
        P3 --> P4["Reachability"]
        P4 --> P5["Guard-liveness optimization"]
        P5 --> P6["Structural validation"]
        P6 --> CD["ConflictPlanner (emitDiagnostics: true)\nLL_CONFLICT surfaced, plans discarded"]
    end
    GM --> Analysis
    CD --> AR["AnalysisResult.Capture\n(snapshot)"]

    AR -. HydrateAnalyzedFactsInto .-> GM2["GrammarModel for planning"]
    GM --> GM2
    subgraph Plan["PlanBuilder.Build"]
        CD2["ConflictPlanner (emitDiagnostics: false)\ndecision plans persisted"] --> RE["Recovery emission sets"]
        RE --> GC["GuardCompactor + GuardDispatchPlanner"]
        GC --> FN["Functions / loops / optionals / Pratt tables"]
        FN --> VAL["PlanDispatchCaseValidator.Validate"]
    end
    GM2 --> Plan
    VAL --> PP["ParserPlan (immutable)"]
```

Plan building receives both the lowered model and the analysis snapshot. The source generator passes the model it analyzed. Plan building reapplies the snapshot before it shapes executable decisions.

## Rules and invariants

### RDPG-ANALYSIS-001 — Analysis runs a fixed pass order and commits to no dispatch shape

1. Analysis runs six passes over a `GrammarModel` in a fixed order — split-policy validation, LL-set computation, recovery-token-set computation, reachability, guard-liveness optimization, then structural validation. Split policy comes first because FIRST sets read the split mappings (RDPG-ANALYSIS-018). It then runs the same conflict/decision-planning logic plan building uses, but only to surface `LL_CONFLICT` diagnostics: the resulting LL decision plans are never part of the `AnalysisResult` snapshot, and are cleared from the shared `GrammarModel` immediately after the snapshot is captured.

2. Analysis therefore commits to no executable dispatch shape of its own; only plan building's later, silent rerun of that same logic persists decision plans for emission.

### RDPG-ANALYSIS-002 — The analysis snapshot is complete and its rehydration is exact

1. The immutable analysis snapshot must contain an independent copy of exactly the analyzed facts a fresh `GrammarModel` needs to resume planning — nullable/first/follow/follow2 sets, per-rule token sets, reachable-rule ids, required guard plan/pattern/rule ids, LL conflicts, and split mappings — and nothing else.

2. Rehydrating that snapshot into a freshly lowered model reproduces the original analyzed state exactly, and building a `ParserPlan` twice from the same (model, snapshot) pair is deterministic and leaves the shared model's decision-plan count unchanged between the two builds.

### RDPG-ANALYSIS-003 — FIRST/FOLLOW/NULLABLE are a bounded fixed point with @first injection

1. NULLABLE, FIRST, and FOLLOW are each computed to a fixed point over per-rule token sets, in that order; the tokens of an explicit `@first(...)` declaration are then added to whatever FIRST the rule's productions give it (none, for an operator rule), and the result propagates into any BNF rule referencing the rule.

2. NULLABLE, FIRST, and FOLLOW over BNF, the separate FIRST2 pair computation used by the trailing-separator repeat split, and the FIRST_k and FOLLOW_k string computations used by `@ll(k)` each have an iteration budget. Exhausting it raises a hard error. The subsequent FIRST propagation and the FOLLOW propagation through operator tables run until their sets stop changing.

3. FOLLOW also flows through operator tables, which no BNF production expresses. An operator rule is followed by whatever follows it where productions name it. That, together with every infix, postfix and suffix operator token and the FIRST tokens of each virtual suffix's backing rule, follows the table's atom rule and each of its suffix rules. So a rule an operator table calls recovers toward the tokens that can really come after it, not toward nothing.

### RDPG-ANALYSIS-004 — LL dispatch is classified per rule, and unresolved conflicts are hard errors

1. A rule's productions are classified by the lookahead tokens they claim: a rule where no token is claimed by more than one production dispatches as a single-token switch.

2. An ambiguous two-production epsilon/body repeat rule first tries to split its ambiguous tokens into a distinct continue-loop/exit-loop peek-2 pair; any other ambiguous two-production epsilon/body rule (or a repeat rule whose split attempts fail) instead falls back to a guarded-optional dispatch that routes each ambiguous token to the body production over the epsilon production. A rule with one epsilon production and several others, as `[ A | B ]` lowers to, is dispatched the same way when those others claim no token in common: each ambiguous token goes to whichever of them claims it.

3. A rule declaring `@ll(k)` with k of 2 or more that isn't resolved by that epsilon/body path dispatches on up to k tokens of lookahead, as RDPG-ANALYSIS-014 specifies.

4. Any token still claimed by more than one production after all of this is a hard `LL_CONFLICT` error naming `@ll(2)` or `@guarded` as the required fix — or, for a rule already declaring `@ll(k)`, naming the prefixes RDPG-ANALYSIS-014(4) describes — though the model still records a default (first-claiming) production choice for that token so the decision-plan shape stays complete.

### RDPG-ANALYSIS-005 — A trailing-separator repeat disambiguates one token past the separator

1. A repeat rule with exactly two productions, one epsilon and one that ends in self-recursion, splits its LL entries into a body set (continue the loop) and an exit set (stop at epsilon); when the separator token alone does not decide, the token that follows the separator does — another element continues the loop, a closing token or a second separator exits it. A repeat over several alternatives is dispatched as RDPG-ANALYSIS-004(2) says.

2. Plan building's loop lowering realizes this split as the loop's body-continue versus exit-stop peeked entries, checking the second peeked token before consuming the separator.

3. When the pair split cannot see the separator — because the separator is a choice such as `( ";" | "," )` rather than one token — the repeat is split on two tokens of lookahead instead: FIRST_2 of each production followed by FOLLOW_2 of the repeat, as RDPG-ANALYSIS-014(1) computes them, provided no resulting entry is a prefix of another. Otherwise the fallback of RDPG-ANALYSIS-004(2) applies.

### RDPG-ANALYSIS-006 — An @op block requires exactly one @atom and classifies each operator by fixity

1. An `@op` block must resolve its target rule, or the whole block is dropped with an `OP_NO_TARGET` error. It must also discover exactly one `@atom` rule as its base case: discovering zero at lowering time is an `OP_NO_ATOM` error, and tagging more than one rule `@atom` in the same block is an `OP_MULTI_ATOM` error.

2. Each declared operator then lowers by fixity — prefix, infix-left, infix-right, or postfix — or, for `@suffix` entries, either an explicit token-to-rule mapping or an `@virtual` pattern-guarded suffix. A `@split` inside that guard splits only the lookahead the guard reads, so a guard may use any number of split modes; the suffix's backing rule parses under its own split policy, not the guard's. Only a virtual suffix consults a guard: a `@guard` on any other operator is an `OP_GUARD_NOT_VIRTUAL` error rather than being ignored.

### RDPG-ANALYSIS-007 — Reachability from @start gates guard-liveness and plan/function emission

1. Only rules transitively reachable from the grammar's `@start` rule(s) — through BNF productions and Pratt atom/local/virtual-suffix rules — feed guard-liveness computation and plan/function emission; unreachable rules are pruned from both.

2. The analysis stage's own recovery-token-set computation runs before reachability is known and computes token sets for every BNF rule; reachability only prunes recovery sets later, when plan building compacts those per-rule token sets into the emitted recovery rule sets.

3. A grammar that declares no `@start` rule is treated as though every declared rule were reachable, rather than pruning everything to nothing.

### RDPG-ANALYSIS-008 — The guard-required surface is the minimal live set reachable from live suffixes

1. The guard plans, patterns, and rules retained for emission are exactly those reachable from guard expressions actually attached to Pratt suffixes on reachable target rules, together with those attached to reachable rules themselves: required guard-plan indices come from those live suffixes and live rule guards, required patterns from walking each required plan's expression tree, and required rules by following each required pattern's backing rule through BNF productions.

3. A required rule that is an `@op` target has no BNF productions to follow, so walking it instead pulls in that operator table's atom rule and every suffix rule it can select — a token suffix by its rule and a virtual suffix by the backing rule of the pattern its guard selects — so a guard that trial-parses into an operator-precedence expression has every rule it needs.

4. A rule that a required guard's trial parse reaches may carry a guard of its own, which the trial copy of a decision consults (RDPG-ANALYSIS-016(1)). That guard is required too, whether or not any production the start rule reaches names its rule, and so are the patterns and rules it requires in turn.

2. A grammar with no live rule guards and no live suffix guards retains none of these three sets. An LL-only grammar with a reachable rule guard still retains its required guard surface. Renumbering retained guard plans into a dense index range is a plan-building concern and is not performed during analysis.

### RDPG-ANALYSIS-009 — @split composite-token decomposition is validated exactly, not inferred

A `@split` declaration must resolve to a known split mode and a composite token, decompose into two or more parts, and reference only fixed string-literal tokens whose recorded widths let a generated runtime reconstruct exact source spans; concatenating the declared parts' spellings must equal the composite token's own spelling exactly, and a `(mode, composite-token)` pair may be declared at most once.

### RDPG-ANALYSIS-010 — Structural validation runs unconditionally as the last analysis pass

Every analysis run checks four independent structural properties: at most one `@start` rule is declared (`DUPLICATE_START` error, `NO_START` warning if zero); a repeat rule's self-recursive production has a non-nullable prefix, since a nullable prefix before self-recursion risks an infinite loop (`REPEAT_NULLABLE`); every `@op` block declares an `@atom` rule (`NO_ATOM` warning if not); and every Pratt suffix reference resolves to a valid rule, pattern, and guard (`OP_SUFFIX_RULE`, `UNKNOWN_PATTERN`, `INVALID_GUARD`).

### RDPG-ANALYSIS-011 — Every emitted dispatch, loop, and optional case ends in an explicit terminal action

1. Plan building fills in a missing terminal action for any dispatch or optional case that would otherwise fall through (an implicit transfer-to-caller) and for any loop case that would (an implicit continue-looping); a case may otherwise end only in an explicit return or the loop's own continue action. It is a build-time failure, not one deferred to emission, for any function's dispatch, loop, or optional case to still lack a valid terminal action after this materialization step runs.

### RDPG-ANALYSIS-012 — GrammarModel is mutable through narrow gateways until explicitly finalized

1. `GrammarModel` is the single mutable owner of every analyzed and planned fact — symbols, BNF rules, rule policies, Pratt plans, guard plans and required sets, LL sets and decision plans, recovery sets, and split mappings — mutated only through narrow gateway methods.

2. Finalizing it for emission validates that every Pratt-suffix guard-plan index is in range and that every retained guard plan has a defined expression tree, then makes the model immutable; subsequent mutation must fail.

### RDPG-ANALYSIS-013 — A guarded production is decided by its guard before ordinary LL(1) choice

1. A production is guarded when its leading symbol is a nonterminal whose rule carries `@guard`; a rule with at least one guarded production dispatches as a guarded decision instead of by the classification above. A guarded rule that is nullable cannot gate a production, because it does not own the production's whole FIRST set, and is reported as `GUARD_NULLABLE_RULE` and then ignored.

2. For each lookahead token the guarded productions claiming it are consulted in production order, ahead of every unguarded production claiming the same token. A guard that holds selects its production outright. A guard that fails removes only that production from the token's candidates.

3. Once every guard for a token has failed, the token falls back to the ordinary LL(1) choice among the productions that are not guarded; where the rule has an epsilon production and no unguarded production claims the token, that epsilon production is the fallback, which is how an optional `[ X ]` over a guarded `X` is simply skipped. A token with no candidate left is a no-match.

4. Only unguarded productions can conflict with one another: a token claimed by two or more unguarded productions is still a hard `LL_CONFLICT`, and a token claimed by any number of guarded productions plus at most one unguarded production is not.

5. A production led by a `@virtual` rule claims no lookahead token. The rule's guard is tried, in production order, for any token that no other production of the decision claims, and choosing nothing is a no-match as before.

6. An optional or repeat whose decision guards decide is planned as a rule of its own with a guarded dispatch, called where it is used, rather than inlined as a start-set test that could not consult the guard; choosing none of its productions matches nothing rather than starting recovery.

7. An optional still inlined as a start-set test over a rule `X` tests every token `X`'s decision takes, including a token only a guarded candidate claims: once entered, `X`'s own decision consults the guard.

### RDPG-ANALYSIS-014 — `@ll(k)` reads only as much lookahead as settles each production

1. Each production of a rule declaring `@ll(k)` claims every string of at most k tokens it can begin, completed by what may follow the rule: its FIRST_k strings, each shorter one continued by the rule's FOLLOW_k strings and cut to k tokens. FOLLOW_k is the end of input after a start rule, and an unseen continuation after a rule that an operator table calls or that no BNF production calls; elsewhere it is derived from the productions that call the rule.

2. An operator rule exposes only its `@first` tokens, so a string that reaches one stops after its first token with an unseen continuation. A string shorter than k that ends at the end of input selects its production whenever no longer string matches the input; a string that ends in an unseen continuation cannot be told apart from any longer string sharing its prefix.

3. The decision reads one more token only below a prefix that more than one production still claims, so each production is selected by the shortest prefix that settles it and a larger k than the grammar needs costs nothing. Generated code nests one switch per token read, and input matching no claimed prefix selects no production.

4. A prefix still claimed by more than one production once k tokens have been read, or one where a production's string ends in an unseen continuation while another's goes on, is a hard `LL_CONFLICT` naming each such prefix and suggesting a larger `@ll(k)` or `@guarded`; the model then records the rule's first-claiming production per token, as RDPG-ANALYSIS-004(4) describes.

5. A rule declared inside an `@op` block takes `@ll(k)` exactly as an `@ll` rule does.

6. A string a production claims that begins with a base token is claimed beginning with each of that token's soft tokens as well (RDPG-GRAMMAR-004(3)). Where another production claims a string beginning with the soft token itself, the tokens after it decide between them; the soft token is not settled on one token.

### RDPG-ANALYSIS-015 — A production that takes a token only conditionally is tried before the unconditional choice

1. Where two or more productions of a decision claim a token, an unguarded production whose leading rule takes that token only conditionally becomes a candidate tried in production order alongside the guarded ones. A leading rule with a `@guard` needs its guard to hold. A leading rule declaring `@ll(k)` needs the tokens after this one to begin one of its k-token strings, and needs nothing when one of those strings stops at this token. Any other leading rule needs whatever each of its productions taking the token needs, and nothing if any of them needs nothing. A nullable leading rule needs nothing.

2. After every candidate has failed, the one production left that needs nothing takes the token, or the epsilon production when none is left. A token with two or more such productions is still an `LL_CONFLICT`, and the diagnostic names only the tokens the candidates could not settle.

### RDPG-ANALYSIS-016 — A guard's trial parse decides as the parser would

1. When a guard trial-parses a rule with more than one production, it chooses the production with a trial copy of the rule's own decision. That copy reads the same lookahead depth, consults the same guards and conditional candidates, and reads its tokens from the trial position rather than the parser's. The trial does not take the first production that happens to parse. A rule with an epsilon production matches nothing when its decision chooses none. Guard evaluation receives the trial cursor and limit as specified by `RDPG-RECOVERY-018`.

2. A trial parse of a rule declaring `@split` splits composite tokens as the rule's parse function does. A split that closes during the trial leaves any token it has begun splitting in parts, so the `>>` that ends `A<B<C>>` reads as two closers even though the inner rule's split has closed before the outer rule reads the second one.

### RDPG-ANALYSIS-017 — Pratt binding power and candidate order

1. An operator's declared precedence is its binding power for its fixity; there is no extra fixity offset. Parsing starts with minimum binding power zero. Prefix parsing consumes its operator then recurses at that prefix's binding power. A continuation is eligible when its binding power is greater than or equal to the current minimum. Infix-left recurses on its right operand at `bp + 1`; infix-right recurses at `bp`. Postfix and suffix consume their own token or backing rule and continue without a right-operand recursion.

2. At each continuation cursor, candidates are tested in this order: postfix token, token suffix, virtual suffix, infix token. The first eligible match is used, then the loop restarts. Virtual suffixes are tested in decreasing precedence and declaration order within a tie. Fixity groups are not globally sorted by precedence; their group order still applies when binding powers tie. At a tie, prefix recursion can include the continuation because comparison is inclusive.
3. A guard trial uses the same binding powers and recursion thresholds, but first classifies its candidate in fixity-group order and then tests that candidate against the minimum; an ineligible first match ends the continuation instead of considering later groups. Trial virtual suffix candidates use declaration order, whereas the ordinary parse uses the precedence ordering of clause 2. This records the current trial behavior; it does not promise identical selection for overlapping virtual guards of different precedence.

### RDPG-ANALYSIS-018 — A decision enters a split rule on the token the rule will read

1. A rule that declares `@split(mode)`, and the rule rdpg makes for an inline `@split(mode, …)`, reads its first token with that mode in force. So every composite the mode splits whose first part is in the rule's FIRST set is in that FIRST set too, and from there in the FIRST set of each production the rule leads. Every decision on one token is planned from FIRST: an optional, a dispatch, a repeat's test to go on, and a guard trial's copy of each (RDPG-ANALYSIS-016) enter the rule on the composite, and the rule then reads it in parts. The decision and the rule it enters see the same token.

2. A rule's own choice among its productions is made inside its split and reads the parts. Only what stands outside the rule sees the composite.

3. Nothing else gains the composite. A caller that reaches the same productions without the split keeps the whole token: `[ List ]` is skipped at a composite that `[ @split(open, List) ]` enters. A composite of a mode the rule does not declare, and one whose first part does not begin the rule, do not enter it.

4. Reference: A rule with both `@first(...)` and `@split` gains the composites of the tokens it lists as well. Two limits. An `@ll(k)` decision of two or more tokens reads its lookahead as its caller reads it and is not extended. And the composites are added from the rule's whole FIRST set, so where the rule leads with another rule that declares a different mode, the outer mode's composites are added though the inner rule will read the token.

### RDPG-ANALYSIS-019 — A `@sealed` rule is planned to end its operand

1. A rule declared `@sealed` (RDPG-GRAMMAR-012) is planned with a seal after its node closes, in its parse function and in its trial copy alike. What sealing does at run time is RDPG-RECOVERY-019.

2. Operator loops test for a sealed operand only in a grammar that declares a sealed rule. A grammar that declares none generates the parser it generated before.

### RDPG-ANALYSIS-020 — In a leveled table a suffix binds only to an operand as tight as itself

1. In the table of a `@leveled` operator rule, the operand a loop has built has a level: an atom's is above every operator's, and after an operator takes it the level is that operator's binding power, for a prefix, a postfix, a suffix and an infix operator alike. A postfix or suffix operator is eligible only when its binding power is no greater than that level. So after `x as T`, where `as` is a suffix at the level of the relational operators, a call suffix does not apply: `(` there begins whatever follows the expression.

2. An infix operator is not held to the level: it takes any left operand, as RDPG-ANALYSIS-017 says. A postfix or suffix operator no tighter than the level applies to the whole operand, so a loose suffix after an infix operator takes the whole binary expression.

3. A guard's trial parse of a leveled table keeps the level the same way, and a candidate the level rules out is passed over for the next.

4. A table that is not leveled is planned as RDPG-ANALYSIS-017 says and no otherwise: its generated loop is unchanged.

5. In a leveled table an infix declaration may say `@over(N)` after its precedence (`@right 10 @over(130): "="`). Such an operator does not take a left operand whose level is at least the operator's own binding power and less than N: an operand bound tighter than the operator, but not tight enough. An operand looser than the operator, which the loop holds only because it was built in the same loop, is taken as ever.

6. In a leveled table an infix operator must also bind looser than the least binding power the loop's last operand was parsed at: the binding power of a prefix operator for its operand, and of an infix operator's right side for that side. What an operand's own loop was offered and did not take is not taken by the loop that holds it.

## Conformance

<!-- Evidence references correspond to // spec: links in tests. -->

| Rule | Evidence | Level |
|---|---|---|
| RDPG-ANALYSIS-001(1) | `OperandPlanningTests.AnOptionalOverASplitRuleTestsForTheCompositeTheRuleSplits`, `PipelineBoundaryTests.AnalyseStage_ProducesFactsWithoutDispatchPlans` | structural |
| RDPG-ANALYSIS-001(2) | `PipelineBoundaryTests.AnalyseStage_ProducesFactsWithoutDispatchPlans`, `PipelineBoundaryTests.PlanStage_ProducesExecutableDispatch` | structural |
| RDPG-ANALYSIS-002(1) | `AnalysisHydrationTests.HydrateAnalyzedFactsInto_RehydratesCapturedFacts` | structural |
| RDPG-ANALYSIS-002(2) | `AnalysisHydrationTests.HydrateAnalyzedFactsInto_RehydratesCapturedFacts`, `PipelineIdempotencyTests.AnalysisThenPlan_DoubleBuild_IsDeterministicAndResidueFree` | structural |
| RDPG-ANALYSIS-003(1) | `TrailingSeparatorListPlanningTests.CSharpEmissionChecksSecondTokenBeforeConsumingSeparator`, `TrailingSeparatorListPlanningTests.PrattLocalSeparatedRepeatUsesTwoTokenBoundaryPlan` | structural |
| RDPG-ANALYSIS-003(2) | `AnalysisClauseConformanceTests.FixedPointComputationRejectsNonconvergenceInsteadOfPublishingPartialFacts` | structural |
| RDPG-ANALYSIS-003(3) | `GrammarExtensionConformanceTests.WhatFollowsAnOperatorRuleFollowsTheRulesItsTableCalls` | structural |
| RDPG-ANALYSIS-004(1) | `AnalysisClauseConformanceTests.DisjointLookaheadSelectsTheSpecifiedDispatch` | structural |
| RDPG-ANALYSIS-004(2) | `GuardedDecisionConformanceTests.AnOptionalOverSeveralAlternativesEntersWhicheverClaimsTheToken`, `TrailingSeparatorListPlanningTests.PrattLocalSeparatedRepeatUsesTwoTokenBoundaryPlan` | structural |
| RDPG-ANALYSIS-004(3) | `AnalysisClauseConformanceTests.DisjointLookaheadSelectsTheSpecifiedDispatch`, `LookaheadKConformanceTests.ThreeTokenLookaheadReadsOnlyAsDeepAsEachProductionNeeds` | structural |
| RDPG-ANALYSIS-004(4) | `GuardedDecisionConformanceTests.OnlyTheTokensConditionsCannotSettleAreReportedAsConflicts`, `LookaheadKConformanceTests.TooLittleLookaheadIsAConflictNamingTheSharedPrefix`, `RemainingAnalysisConformanceTests.UnresolvedConflictIsAnErrorButRetainsTheFirstClaimingProduction` | structural |
| RDPG-ANALYSIS-005(1) | `TrailingSeparatorListPlanningTests.PrattLocalSeparatedRepeatUsesTwoTokenBoundaryPlan`, `TrailingSeparatorParserTests.FlatListsAcceptZeroOrOneTrailingSeparator`, `TrailingSeparatorParserTests.FlatListsHandleOneThousandTwentyFourElementsWithoutRecursiveListParsing`, `TrailingSeparatorParserTests.FlatListsRejectTwoTrailingSeparators` | structural |
| RDPG-ANALYSIS-005(2) | `TrailingSeparatorListPlanningTests.CSharpEmissionChecksSecondTokenBeforeConsumingSeparator`, `TrailingSeparatorListPlanningTests.PrattLocalSeparatedRepeatUsesTwoTokenBoundaryPlan`, `TrailingSeparatorParserTests.FlatListsHandleOneThousandTwentyFourElementsWithoutRecursiveListParsing` | structural |
| RDPG-ANALYSIS-005(3) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.ARepeatWhoseSeparatorIsAChoiceSplitsOnTwoTokens` | structural |
| RDPG-ANALYSIS-006(1) | `RemainingAnalysisConformanceTests.InvalidOperatorBlocksReportTheirSpecificErrors` | structural |
| RDPG-ANALYSIS-006(2) | `GuardAtomValidationTests.GuardOnANonVirtualOperator_ReportsDiagnostic`, `SplitPolicyAnalysisTests.Analyze_VirtualSuffixWithMultipleSplitModes_IsAccepted`, `SplitPolicyAnalysisTests.PlanAndEmit_PropagateSplitModes_AndScopeTheGuardOnly` | structural |
| RDPG-ANALYSIS-007(1) | `AnalysisClauseConformanceTests.ReachabilityPrunesEmissionButNotAnalyzedRecoveryFacts` | structural |
| RDPG-ANALYSIS-007(2) | `AnalysisClauseConformanceTests.ReachabilityPrunesEmissionButNotAnalyzedRecoveryFacts` | structural |
| RDPG-ANALYSIS-007(3) | `AnalysisClauseConformanceTests.WithoutAStartRuleAllRulesRemainReachable` | structural |
| RDPG-ANALYSIS-008(1) | `GuardedProductionConformanceTests.ALiveRuleGuardRetainsItsPlanForEmission`, `RemainingAnalysisConformanceTests.LiveSuffixRetainsOnlyItsGuardPatternAndTransitiveBackingRules` | structural |
| RDPG-ANALYSIS-008(2) | `AnalysisClauseConformanceTests.ReachabilityPrunesEmissionButNotAnalyzedRecoveryFacts`, `GuardedProductionConformanceTests.ALiveRuleGuardRetainsItsPlanForEmission` | structural |
| RDPG-ANALYSIS-008(3) | `GuardedProductionConformanceTests.AGuardReachingAnOperatorRuleGetsAGuardModeWalkOfItsOperatorTable` | structural |
| RDPG-ANALYSIS-008(4) | `GuardedProductionConformanceTests.AGuardOnARuleOnlyATrialParseReachesIsRetained` | structural |
| RDPG-ANALYSIS-009 | `SplitPolicyAnalysisTests.Analyze_DerivesSplitMappings_FromExplicitDeclarations`, `SplitPolicyAnalysisTests.Analyze_DuplicateSplitDecl_ReportsDiagnostic`, `SplitPolicyAnalysisTests.Analyze_SplitDeclArity_ReportsDiagnostic`, `SplitPolicyAnalysisTests.Analyze_SplitDeclThatDoesNotReconstructComposite_ReportsDiagnostic`, `SplitPolicyAnalysisTests.Analyze_SplitDeclWithVariableWidthToken_ReportsDiagnostic` | structural |
| RDPG-ANALYSIS-010 | `AnalysisClauseConformanceTests.StructuralStartValidationAlwaysRuns` | structural |
| RDPG-ANALYSIS-011 | `PlanDispatchCaseMaterializationTests.GetImplicitTerminator_Uses_Context_Specific_Terminal`, `PlanDispatchCaseMaterializationTests.Materialize_DispatchCase_Appends_CaseTransfer_For_Nested_Call_Case`, `PlanDispatchCaseMaterializationTests.Materialize_LoopCase_Treats_NonTerminal_As_NonTerminal_And_Appends_LoopContinue`, `PlanDispatchCaseMaterializationTests.NeedsImplicitTerminator_Returns_Expected_Values`, `PlanDispatchCaseMaterializationTests.Validator_Accepts_Dispatch_Loop_And_Optional_Cases_With_Explicit_Terminal_Behavior`, `PlanDispatchCaseMaterializationTests.Validator_Rejects_Dispatch_Case_Ending_In_LoopContinue`, `PlanDispatchCaseMaterializationTests.Validator_Rejects_Dispatch_Case_Ending_In_NonTerminal_Only`, `PlanDispatchCaseMaterializationTests.Validator_Rejects_Loop_Case_Ending_In_CaseTransfer` | structural |
| RDPG-ANALYSIS-012(1) | `AnalysisClauseConformanceTests.FinalizationClosesEveryMutationGateway` | structural |
| RDPG-ANALYSIS-012(2) | `AnalysisClauseConformanceTests.FinalizationClosesEveryMutationGateway` | structural |
| RDPG-ANALYSIS-013(1) | `GuardedProductionConformanceTests.AGuardedProductionIsConsultedBeforeTheUnguardedOneClaimingTheSameToken`, `GuardedProductionConformanceTests.ANullableGuardedRuleCannotGateAnAlternative` | structural |
| RDPG-ANALYSIS-013(2) | `GuardedProductionConformanceTests.AGuardedProductionIsConsultedBeforeTheUnguardedOneClaimingTheSameToken`, `GuardedProductionConformanceTests.TheEmittedDecisionFunctionTestsTheGuardBeforeTheFallback` | structural |
| RDPG-ANALYSIS-013(3) | `GuardedProductionConformanceTests.AFailedGuardOverAnOptionalFallsBackToItsEpsilonProduction` | structural |
| RDPG-ANALYSIS-013(4) | `GuardedProductionConformanceTests.OnlyUnguardedProductionsStillConflict` | structural |
| RDPG-ANALYSIS-013(5) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.AVirtualRuleClaimsNoTokenAndItsGuardDecidesAnyOther` | structural |
| RDPG-ANALYSIS-013(6) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.AnOptionalThatAGuardDecidesKeepsAFunctionThatConsultsIt` | structural |
| RDPG-ANALYSIS-013(7) | `GuardedDecisionConformanceTests.AnInlinedOptionalStartsWithTokensOnlyAGuardedCandidateClaims` | structural |
| RDPG-ANALYSIS-014(1) | `DecisionTests.SeveralTokensOfLookaheadDecide`, `LookaheadKConformanceTests.ALargerKThanTheGrammarNeedsStopsAtTheDepthThatDecides`, `LookaheadKConformanceTests.FourTokenLookaheadSeparatesProductionsThatShareThreeTokens`, `LookaheadKConformanceTests.LookaheadStringsContinueIntoWhatFollowsTheRule`, `LookaheadKConformanceTests.LookaheadStringsRunThroughNonterminalsInTheProduction`, `LookaheadKConformanceTests.ThreeTokenLookaheadReadsOnlyAsDeepAsEachProductionNeeds` | structural |
| RDPG-ANALYSIS-014(2) | `DecisionTests.SeveralTokensOfLookaheadDecide`, `LookaheadKConformanceTests.AnOperatorRuleEndsWhatLookaheadCanSeeAfterItsFirstToken`, `LookaheadKConformanceTests.InputEndingAfterAPrefixTakesTheProductionThatEndsThere` | structural |
| RDPG-ANALYSIS-014(3) | `DecisionTests.LookaheadNoProductionClaimsIsRejected`, `DecisionTests.SeveralTokensOfLookaheadDecide`, `LookaheadKConformanceTests.ALargerKThanTheGrammarNeedsStopsAtTheDepthThatDecides`, `LookaheadKConformanceTests.EmittedDecisionNestsOneSwitchPerLookaheadToken`, `LookaheadKConformanceTests.ThreeTokenLookaheadReadsOnlyAsDeepAsEachProductionNeeds` | structural |
| RDPG-ANALYSIS-014(4) | `LookaheadKConformanceTests.AnOperatorRuleEndsWhatLookaheadCanSeeAfterItsFirstToken`, `LookaheadKConformanceTests.TooLittleLookaheadIsAConflictNamingTheSharedPrefix` | structural |
| RDPG-ANALYSIS-014(5) | `GrammarExtensionConformanceTests.ARuleInsideAnOperatorBlockCanDeclareLookahead` | structural |
| RDPG-ANALYSIS-014(6) | `GrammarExtensionConformanceTests.ALookaheadStringThatBeginsWithABaseTokenBeginsWithItsSoftTokens` | structural |
| RDPG-ANALYSIS-015(1) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.AGuardReachedThroughALeadingRuleDecidesTheTokenItClaims`, `GuardedDecisionConformanceTests.ALeadingLookaheadRuleIsTriedBeforeTheUnconditionalChoice` | structural |
| RDPG-ANALYSIS-015(2) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.ALeadingLookaheadRuleIsTriedBeforeTheUnconditionalChoice`, `GuardedDecisionConformanceTests.OnlyTheTokensConditionsCannotSettleAreReportedAsConflicts` | structural |
| RDPG-ANALYSIS-016(1) | `GrammarExtensionConformanceTests.AGuardsTrialParseDecidesAsTheParserWould` | structural |
| RDPG-ANALYSIS-016(2) | `GrammarExtensionConformanceTests.AGuardReadsTokensThroughCursorsOnlyTheRuntimeMoves` | structural |
| RDPG-ANALYSIS-017(1) | `ReviewSemanticsTests.MixedFixityTiesUseInclusiveContinuationAndFixityThresholds` | structural |
| RDPG-ANALYSIS-017(2) | `ReviewSemanticsTests.MixedFixityTiesUseInclusiveContinuationAndFixityThresholds` | structural |
| RDPG-ANALYSIS-017(3) | `GrammarExtensionConformanceTests.TrialPrattClassifiesBeforeThresholdAndKeepsVirtualDeclarationOrder` | structural |
| RDPG-ANALYSIS-018(1) | `OperandPlanningTests.ADispatchClaimsTheCompositeForTheAlternativeThatSplitsIt`, `OperandPlanningTests.AnOptionalOverASplitRuleTestsForTheCompositeTheRuleSplits`, `OperandPlanningTests.OnlyTheCallerThatSplitsGainsTheComposite`, `OperandTests.ADecisionEntersASplitRuleOnTheCompositeItWillReadInParts`, `OperandTests.NestedSplitScopesOpenOnOneCompositeAndCloseOnAnother`, `OperandTests.TheEnteredRuleReadsTheCompositeInPartsWithExactSpans` | structural |
| RDPG-ANALYSIS-018(2) | `OperandPlanningTests.AnOptionalOverASplitRuleTestsForTheCompositeTheRuleSplits`, `OperandTests.ADecisionEntersASplitRuleOnTheCompositeItWillReadInParts` | structural |
| RDPG-ANALYSIS-018(3) | `OperandPlanningTests.OnlyTheCallerThatSplitsGainsTheComposite`, `OperandTests.ACallerThatDoesNotSplitKeepsTheWholeToken`, `OperandTests.AGuardThatFailsAfterReadingPartsLeavesTheCompositeWhole`, `OperandTests.ARuleWithoutTheClosingSplitDoesNotReadAClosingCompositeInParts` | structural |
| RDPG-ANALYSIS-018(4) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-ANALYSIS-019(1) | `OperandPlanningTests.OperatorLoopsTestForASealedOperandOnlyInAGrammarThatSealsOne`, `OperandTests.NoOperatorContinuesASealedRule` | structural |
| RDPG-ANALYSIS-019(2) | `OperandPlanningTests.OperatorLoopsTestForASealedOperandOnlyInAGrammarThatSealsOne` | structural |
| RDPG-ANALYSIS-020(1) | `OperandPlanningTests.OnlyALeveledTableTracksHowTightlyItsOperandIsBound`, `OperandTests.ATighterSuffixDoesNotBindToALooserOperand`, `OperandTests.InALeveledTableOperatorsBindAsTheirLevelsSay` | structural |
| RDPG-ANALYSIS-020(2) | `OperandTests.InALeveledTableOperatorsBindAsTheirLevelsSay` | structural |
| RDPG-ANALYSIS-020(3) | `OperandTests.ATrialParseOfALeveledTableEndsWhereTheParseDoes` | structural |
| RDPG-ANALYSIS-020(4) | `OperandPlanningTests.OnlyALeveledTableTracksHowTightlyItsOperandIsBound` | structural |
| RDPG-ANALYSIS-020(5) | `OperandTests.AnOperatorWithALeftLevelRefusesAnOperandBetween`, `OperandTests.AnOperatorWithALeftLevelTakesTightAndLooseOperands` | structural |
| RDPG-ANALYSIS-020(6) | `OperandTests.AnOperatorWithALeftLevelRefusesAnOperandBetween`, `OperandTests.AnOperatorWithALeftLevelTakesTightAndLooseOperands` | structural |
