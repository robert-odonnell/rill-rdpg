---
id: RDPG-RECOVERY
title: Recovery and parser execution
part: parser-generation
authority: APPROVED
version: 0.2
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
---

# Recovery and parser execution

This chapter specifies how the generator turns a rule's static recoverability facts — its FIRST/FOLLOW/Nullable status and any declared `@recover` token list — into the recovery machinery a generated parser actually ships with, how that parser's own control-flow shape (dispatch, loop, and optional-tokens regions) is assembled and rendered, and how the `Rdpg.Runtime` library executes a generated parser: its token buffer, split views, guard cursors, soft acceptance, the events it reports, and what it does on failure. Input is the grammar model after FIRST/FOLLOW/Nullable computation; output is a contract-validated emit program whose recovery functions, no-match branches, and structured regions render to C#.

Two recovery mechanisms coexist by design and are kept distinct throughout: an ordinary rule dispatch that fails to match performs at most one non-retrying sync, while a loop iteration that fails to match — only when its repeated element opts in via `@recover` — checkpoints, retries, and (when the grammar declares a token literally named `EndOfInput`) is guaranteed an eventual exit beyond the grammar's own computed lookahead. Left recursion is diagnosed during grammar analysis and gates the driver before any of this construction reaches plan-building or code generation, as required by RDPG-RECOVERY-009. The runtime bounds nesting instead (RDPG-RECOVERY-017), and the work a parse may do (RDPG-RECOVERY-020).

## Why recovery and limits work this way

A dispatch chooses one production. After one synchronisation it returns control to the enclosing construct, because retrying could make a second choice at the same token. A repetition has an explicit next iteration, so it can run the element's recovery, check that the cursor moved, and try for another element; that is how a block recovers a later valid statement (RDPG-RECOVERY-006(1), (3)). Loop recovery is opt-in (RDPG-RECOVERY-008(1)) because a non-matching token is the normal way a repetition ends: recovering on every mismatch could skip a delimiter or the start of the caller's next construct. `@recover` on the element lets the author choose which lists try to resume.

A non-empty `@recover` list names the tokens recovery may skip through; FOLLOW stays a separate boundary, and a token in both is left for the caller (RDPG-RECOVERY-001(1)). `Recover` consumes a sync-only token so parsing resumes beyond the damage; a failed `Expect` reports a zero-width missing token and keeps the actual token for the next expectation (RDPG-RECOVERY-016(1), (4)). Expecting end of input is the exception and drains trailing input. The forced loop exit on a token named `EndOfInput` (RDPG-RECOVERY-008(2)) exists so that one token stream can carry several translation units, for a target compiler that resolves names per file. It may no longer be needed.

Hitting a limit says nothing about whether the syntax matched, so a limit aborts the parse instead of failing an alternative (RDPG-RECOVERY-017(1), RDPG-RECOVERY-020(2)). Otherwise another production could be selected only because the host lowered its budget. The host gets one limit failure and no purported result. The limit values themselves are arbitrary. What they count is not: open nodes and active trials measure logical nesting, and charged operations count repeated and failed speculation at reproducible points, independent of machine speed. The work allowance grows with the input, and a full memo stops admitting entries, bounding storage without changing an answer. A guard's lookahead is unbounded by default so that a long valid prefix never looks like end of input at an arbitrary distance; an author can limit a particular guard (RDPG-RECOVERY-018(3)).

`@sealed` exists for TypeScript's arrow functions (RDPG-RECOVERY-019). After a block-bodied arrow, a following line that starts with `(` can begin a new statement, while `(() => {})()` must still be a call. The arrow seals every enclosing Pratt loop at the same cursor; consuming the parenthesis clears the seal so the enclosing expression can take the call. A trial keeps its own copy so it can predict that boundary without changing the real parse.

An open composite outlives the split that began it (RDPG-RECOVERY-012) because once an inner type has taken the first `>` of `>>`, the enclosing type must still be able to take the second. Only the first part inherits a preceding line break, since the other parts are contiguous within one physical token. A width mismatch means the supplied token and the declared decomposition disagree, so reporting it as a source syntax error would blame the wrong input (RDPG-RECOVERY-013(4)).

## Model

Recovery data flows from static grammar facts down to two independent rendering paths — one for ordinary dispatch failure, one for loop-iteration failure — that are gated and validated before they ever reach the emitter.

```mermaid
flowchart TD
    G["GrammarModel: FIRST / FOLLOW / Nullable / @recover"] --> RP["RecoveryPlanner.ComputeTokenSets\n(Follow, Sync, Expected per rule)"]
    RP --> DE["Intern + dedupe by content"]
    DE --> RE["Reachability filter\n(from start symbol)"]
    RE --> RRS["RecoveryRuleSet table"]
    RRS --> GATE{"Sync no-match action, or\nmulti-production Pratt/local rule?"}
    GATE -- yes --> ERF["EmitRecoveryFunc"]
    GATE -- no --> NONE["no recovery func emitted"]
    ERF --> VAL["EmitProgramContractValidator\n.ValidateRecoveryContracts"]
    VAL --> BE["C# emitter"]
    BE --> CP["EmitRecoveryCheckpoint"]
    BE --> EP["EmitEnsureRecoveryProgress"]
    CP --> LOOP["Loop no-match:\nstop-set break, else\ncheckpoint -> splice -> assert -> continue"]
    EP --> LOOP
    ERF --> DISP["Dispatch no-match:\nSync -> one-shot break, no checkpoint"]
```

Left recursion is diagnosed upstream of this whole diagram, at grammar-analysis time — checked immediately after FIRST/FOLLOW/Nullable computation, in the same analysis pass — and the source generator stops before plan-building or code generation whenever any analysis error is present, so a left-recursive grammar never actually reaches recovery-rule-set emission or control-flow rendering.

## Rules and invariants

### RDPG-RECOVERY-001 — derived recovery sets

1. Recovery sets are computed for rules with BNF productions. A rule's Expected set is its FIRST set, extended with FOLLOW when the rule is nullable. Its Follow set is its FOLLOW set. Its Sync set is the rule's declared `@recover` token list when non-empty, otherwise its Follow set.

2. All three are computed from static FIRST/FOLLOW/Nullable facts; none is authored directly in the grammar beyond the optional `@recover` list.

### RDPG-RECOVERY-002 — interned, reachability-scoped tables

1. Nonempty Follow, Sync, and Expected token lists share one interned table. Lists with identical token IDs in the same order share an entry. An empty list uses the sentinel ID `-1`.

2. Plan building creates a `RecoveryRuleSet` for each reachable rule with computed recovery sets. With no start rule, it keeps every computed set (RDPG-ANALYSIS-007(3)).

### RDPG-RECOVERY-003 — gated recovery-function emission

1. A rule surfaces as a callable `EmitRecoveryFunc` only when its recovery data is actually consumed: one of its dispatch branches carries a Sync no-match action, or it is a Pratt-atom / OP-local rule with more than one production case.

2. Every other reachable rule keeps its computed sets in the shared table but emits no recovery function.

### RDPG-RECOVERY-004 — recovery reference integrity is a build-time contract

1. Before code generation, every emitted recovery function's rule id must exist in the program's rule-id set, and each of its Follow/Sync/Expected token-set ids that is present must resolve to a real token-set id.

2. A dangling reference must fail contract validation before a parser is generated.

### RDPG-RECOVERY-005 — checkpoint and progress as a matched pair

1. `EmitRecoveryCheckpoint` and `EmitEnsureRecoveryProgress` are always used together as a matched pair around a spliced recovery parse: a position marker is captured immediately before the splice, and forward progress is asserted against that marker immediately after.

2. The emitter must render this pair as an assignment from a capture call, then an assert call against the captured value.

### RDPG-RECOVERY-006 — no-match rendering is region-dependent

1. Inside a loop, a no-match first tests the stop-token set: a stop token breaks the loop immediately, otherwise the loop checkpoints, splices exactly one recovery parse, asserts progress, and unconditionally continues.

2. A loop with no recovery call breaks unconditionally instead.

3. Outside a loop, a dispatch's no-match runs a closed, non-retrying action list (`None`/`Sync`/`Return`/`LoopContinue`/`Fail`) with no checkpoint or progress wrapper; `Sync` sets the rule's expected-token set, invokes its one-shot sync function once, and the dispatch unconditionally breaks immediately afterward.

### RDPG-RECOVERY-007 — structured regions nest but must balance

1. The flat neutral instruction stream is reassembled into a nested tree of Dispatch/Loop/OptionalTokens regions that may nest to arbitrary depth.

2. Every Begin/End region and case pair must close in strict matching order; an unterminated region, a mismatched pair, or an operation emitted outside an active case is a build-time failure, not a renderable state.

3. A case-transfer or loop-continue instruction is only meaningful relative to its own enclosing region kind and likewise fails to build without one.

### RDPG-RECOVERY-008 — loop recovery is opt-in, with a token-gated forced exit

1. A repeated-element loop gets a synthetic in-loop recovery call only when the repeated element rule itself declares one or more `@recover` tokens; without that declaration, a non-matching iteration simply breaks the loop.

2. When a loop does get a recovery call and the grammar declares a token literally named `EndOfInput`, that token is added to the loop's stop-token set, giving the loop a reachable exit beyond the grammar's own computed lookahead; if no token by that exact name exists in the grammar, nothing is added and the stop set is left as computed.

### RDPG-RECOVERY-009 — left recursion diagnosed during analysis

1. A rule with direct left recursion is flagged with an `LL_LEFT_RECURSION` diagnostic during grammar analysis, checked immediately after FIRST/FOLLOW/Nullable computation within the same analysis pass (not before it).

2. The source generator reads back all accumulated analysis diagnostics and stops before the plan-building stage — and therefore before recovery-rule-set emission or code generation — whenever any error is present (RDPG-SOURCEGEN-004(2)), so this chapter's construction never actually runs against a left-recursive grammar.

3. Reference: Recursion that does not open a node, such as Pratt binding-power recursion, has no counted guard of its own. The nesting limit (RDPG-RECOVERY-017) counts open nodes and guard trial parses.

### RDPG-RECOVERY-010 — every loop iteration consumes input

1. Every emitted loop marks the input position at the start of each iteration. From the second iteration on, it asserts progress against the previous mark. An iteration that consumed nothing skips one token as a recovery skip. So a loop whose body can match the empty string, or whose recovery consumed nothing, still ends. Each loop in a function has its own mark.

### RDPG-RECOVERY-011 — the token buffer

1. A parser reads physical tokens from a `TokenBuffer`. Each token is a `LexToken`: its kind, its start and length in the source, whether a line terminator precedes it, and a lexical error code that is zero when there is none.

2. The buffer must end with exactly one token of the grammar's `EndOfInput` kind, and no earlier token may have that kind. The buffer rejects anything else when it is constructed.

3. Reading at or past the last position reads the `EndOfInput` token, so lookahead never runs out of input.

### RDPG-RECOVERY-012 — split views

1. While a split mode is in force, a physical token that the mode declares as a composite reads as its parts, in order. Each part has its declared kind and width. A part starts at the composite's start plus the widths of the parts before it. Only the first part keeps the composite's line-terminator flag.

2. A composite whose length differs from the sum of its part widths is a runtime error, not a parse error.

3. Split scopes close from innermost to outermost. A composite the parser has begun to read in parts goes on reading in parts after the split that began it closes.

4. The innermost split mode decides how an untouched token reads. The parser reads it whole when that mode has no mapping or no mode is active.

### RDPG-RECOVERY-013 — guard cursors

1. A guard reads tokens through cursors that only the runtime moves; generated code does no arithmetic on them. Cursor 0 is where the parser stands. `GuardPeek(cursor, limit)`, `GuardPeekAhead(cursor, n, limit)`, and `GuardExpect(ref cursor, limit, kind)` read through a cursor, and `GuardAdvance(cursor)` moves one past it.

2. A cursor packs a physical token offset and a part within that token, so cursors order as the tokens they denote do. The generated parser relies on that order when it takes the lesser of two limits. `GuardLimit(cursor, n)` is the cursor n whole physical tokens past `cursor`, and a read at or beyond a limit reads `EndOfInput`.

3. The split in force when a cursor reaches a composite decides whether it reads in parts. A cursor already inside a composite goes on reading its parts (RDPG-ANALYSIS-016(2)).

4. `GuardNewlineBefore(cursor)` holds when a line terminator precedes the token at the cursor. It never holds for a part after the first.

5. A guard never consumes a token, never changes the parser's position, and emits no event.

### RDPG-RECOVERY-014 — soft acceptance

1. Where the parser expects kind `K`, it accepts a token of kind `K` and a token of any soft token of `K`. `Expect`, `Match`, `InSet`, `GuardExpect`, and `Accepts` all apply this rule.

### RDPG-RECOVERY-015 — the parser reports as it goes

1. A parser reports its parse to an `IParseSink` as a stream of events, each delivered when the parser decides it. The runtime buffers none of them.

2. `Enter(kind)` delivers `StartNode(kind, start)`, where `start` is the start of the token at the parser's position. `Exit(kind)` delivers `FinishNode(end)`, where `end` is the greater of that start and the end of the last token consumed or skipped. `EndOfInput` is not source text and moves no node's end. Exiting a kind other than the one open is a runtime error.

3. The runtime counts each `StartNode`, `StartNodeAt`, `Token`, `Skipped`, and `Missing` event as a child of the node open when it is delivered. The indices in `StartNodeAt` use this event count. `Mark()` records the open node's number of children and the start of the token at the parser's position. `EnterAt(mark, kind)` delivers `StartNodeAt(firstChild, kind, start)` from that record. The new node takes the open node's children from `firstChild` on, which must be in the same open node the mark was taken in.

4. A consumed token is delivered as `Token`, with the kind the parser accepted it as, and, for a split token, its part. A skipped token is delivered as `Skipped`, with a run number and why it was skipped: by a rule's recovery, to make progress, or as input after the start rule. The tokens one recovery skips share a run, and each run has a new number.

5. A consumed or skipped token is delivered once, or once per part when the parser reads it in parts. Parsing the start rule reports trailing input when the rule expects `EndOfInput` and reaches that expectation.

6. Reference: `Problem` and `Missing` events report failures (RDPG-RECOVERY-016).

### RDPG-RECOVERY-016 — failures

1. When `Expect(kind)` finds another token, the parser delivers `Problem` with the expected kind and the token found, then `Missing` for a token of that kind at the found token's start, and consumes nothing.

2. When the expected kind is `EndOfInput`, the parser delivers the `Problem`, then delivers every remaining token as one skipped run, then consumes `EndOfInput`.

3. `SetExpected(set)`, which a decision calls when no production applies, delivers `Problem` with the set and the token found, then `Missing` for a production at the found token's start.

4. `Recover(sync, follow)` skips tokens as one run until the next token is `EndOfInput` or accepted by `follow`, which it leaves in place, or until it has skipped a token accepted by `sync`.

5. `EnsureRecoveryProgress(checkpoint)`, when the parser has not moved since `CaptureRecoveryPosition()` returned the checkpoint, skips one token as its own run, unless that token is `EndOfInput`. A position inside a split token counts its part.

### RDPG-RECOVERY-017 — nesting limit

1. The open nodes plus the active guard trial parses may not exceed the parser's nesting limit, 512 unless the host sets another. Trying to open another node or enter another trial parse at that depth delivers `Problem` with the nesting-limit kind and throws `NestingLimitException`. The parse delivers nothing after that.

### RDPG-RECOVERY-018 — guard evaluation

1. Guard evaluation is a boolean function of `(expression, start cursor, limit)` under the active split policy. It never consumes parser input or emits parse events. Every child of `&&` and `||`, and the operand of `!`, receives the same start cursor and limit; boolean operators short-circuit left to right. Successful children do not advance the next child's start. Thus `@sequence($A) && @sequence($B)` tests both at one position, not consecutive positions.

2. `@any` tests the token at the start cursor against its token alternatives. `@sequence` matches its arguments consecutively through a private advancing cursor. `@try` likewise matches all arguments consecutively, tokens by expectation and rules/patterns by trial parsing; it is not a choice between arguments. Failure discards that private cursor.

3. An explicit positive `@limit(N)` uses the lesser of the caller's limit and `GuardLimit(start, N)`. An absent or nonpositive limit inherits the caller's limit; an ordinary parser guard defaults to `int.MaxValue`, with no finite token budget. Nested rule guards inherit the trial's current cursor and limit. Reads at or beyond the limit see `EndOfInput` (`RDPG-RECOVERY-013(2)`).

4. An inline `@split(mode, expr)` holds `mode` in force while `expr` is evaluated and no longer. As the whole guard it scopes the guard; anywhere else in the expression it scopes only what it wraps, so one guard may read different parts of its lookahead under different modes.

### RDPG-RECOVERY-019 — a sealed rule ends its operand

1. When the parse of a `@sealed` rule finishes, the parser is sealed. It stays sealed until it next consumes or skips a token.

2. While the parser is sealed an operator loop takes no postfix, suffix or infix operator and returns. That holds for every loop the sealed rule ends: the loop that parsed the rule as its operand, a loop whose prefix operand or right operand ended with it, and a loop whose suffix rule ended with it, in any operator table. A token that would have been an operator is left for whatever follows the expression.

3. A token consumed after the sealed rule unseals the parser. A rule that holds a sealed rule and then takes a token, as a parenthesised expression takes its `)`, is an ordinary operand, and operators apply to it. A sealed rule in the middle of a suffix rule seals nothing that follows it.

4. A trial parse keeps the same state of its own. A trial of a sealed rule that succeeds seals the trial; a token the trial takes unseals it; and asking a guard leaves the trial as sealed or unsealed as it was. A trial never changes whether the parser is sealed.

### RDPG-RECOVERY-020 — work limit

1. A parser counts its work in steps: one for each node it opens (`Enter`, `EnterAt`), each token it consumes or skips, each trial parse of a rule it enters (`EnterGuard`), each token a trial tries to take or takes (`GuardExpect`, `GuardAdvance`), and each guard it asks of the memo (`GuardKey`). The count belongs to the parser object. It starts at zero and only grows: a trial that fails, a guard asked again, a rule parsed after its trial and a recovery that skips all pay like any other step, and nothing is given back.

2. When the count has reached the parser's `WorkLimit`, the next step delivers `Problem` with the work-limit kind and throws `WorkLimitException`. The problem is delivered once and nothing is delivered after it; every later step of that parser throws again. The exception is not a failed alternative: it passes through every guard, trial and decision, and the split and guard scopes it passes close as they would have. A parse it ends has no result.

3. The default limit is `ParseLimits.WorkFor(n)` for a buffer of `n` tokens: 1,000,000 steps and 256 more for each token, including `EndOfInput`. A host may set another limit. Zero or less disables it.

4. Reference: The nesting limit (RDPG-RECOVERY-017) bounds how deep a parse goes and the work limit bounds how much it does; neither implies the other. A host turns both into its own diagnostic (CMP-LEX-011).

### RDPG-RECOVERY-021 — guard memo

1. The answer of a guard is a function of the guard, the position it is asked at, the splits that position is read under and where its lookahead ends (RDPG-RECOVERY-018). The runtime keeps each answer under those and gives it again when the same guard is asked at the same place, without evaluating it. A guard asked during a trial parse and again when the parser arrives is evaluated once. Only a guard that trial-parses, one with a `@try`, is kept: a guard that only reads the tokens where it stands costs less to evaluate than to keep.

2. An answer is kept under: the guard plan; the physical token and the part within it; the mode that part was reached in, when the position is inside a composite; the split mode in force; and the limit, as a position in the buffer. Positions are the buffer's, not offsets from the parser, so an answer serves from wherever it is asked again.

3. Only an answer is kept. A guard that a limit ends (RDPG-RECOVERY-017, RDPG-RECOVERY-020) throws past the memo and keeps nothing. The memo changes no event of any parse: with `MemoizeGuards` false, nothing is kept and every parse delivers what it delivers with the memo.

4. The memo keeps at most `GuardMemoLimit` answers, 262,144 unless the host sets another. Past that a guard is evaluated each time it is asked, as it is without the memo.

5. Reference: Three limits of the key. Two modes that split one composite into different parts are not told apart for a position the parser has already begun to read in parts. An answer found at one nesting depth is given at a greater one, where evaluating the guard again might have reached the nesting limit, so the memo can let a parse finish that would otherwise stop at that limit, never the reverse. And whether a trial is sealed is not in the key, which is exact as long as no operand of an operator table is empty. No grammar of this repository meets any of the three.

6. Reference: What is kept is a yes or a no. No trial parse's cursor, tree or events are kept, and a trial that is evaluated still walks its tokens, so the work of nested guards grows with the depth of nesting times the length of what is nested, not with a power of the depth.

## Conformance

<!-- Evidence references correspond to // spec: links in tests. -->

| Rule | Evidence | Level |
|---|---|---|
| RDPG-RECOVERY-001(1) | `RecoveryClauseConformanceTests.StaticFactsDeriveNullableExpectedAndExplicitOrFallbackSyncSets` | structural |
| RDPG-RECOVERY-001(2) | `RecoveryClauseConformanceTests.StaticFactsDeriveNullableExpectedAndExplicitOrFallbackSyncSets` | structural |
| RDPG-RECOVERY-002 | `TokenSetSnapshotTests.TokenSetTable_MatchesSnapshot` | unattributed |
| RDPG-RECOVERY-002(1) | `TokenSetSnapshotTests.RecoveryBranch_MatchesSnapshot` | structural |
| RDPG-RECOVERY-002(2) | `RecoveryClauseConformanceTests.StaticFactsDeriveNullableExpectedAndExplicitOrFallbackSyncSets` | structural |
| RDPG-RECOVERY-003(1) | `TokenSetSnapshotTests.RecoveryBranch_MatchesSnapshot` | structural |
| RDPG-RECOVERY-003(2) | `RecoveryClauseConformanceTests.StaticFactsDeriveNullableExpectedAndExplicitOrFallbackSyncSets` | structural |
| RDPG-RECOVERY-004(1) | `RecoveryClauseConformanceTests.RecoveryReferencesAreValidatedBeforeRendering` | structural |
| RDPG-RECOVERY-004(2) | `RecoveryClauseConformanceTests.RecoveryReferencesAreValidatedBeforeRendering` | structural |
| RDPG-RECOVERY-005(1) | `ControlFlowEmissionTests.RecoverableRepeat_EmitsStopAwareProgressCheckedFallback` | structural |
| RDPG-RECOVERY-005(2) | `RecoveryClauseConformanceTests.OnlyAnOptedInRepeatedElementGetsMatchedRecoveryCalls` | structural |
| RDPG-RECOVERY-006(1) | `ControlFlowEmissionTests.RecoverableRepeat_EmitsStopAwareProgressCheckedFallback` | structural |
| RDPG-RECOVERY-006(2) | `RecoveryClauseConformanceTests.OnlyAnOptedInRepeatedElementGetsMatchedRecoveryCalls` | structural |
| RDPG-RECOVERY-006(3) | `ControlFlowEmissionTests.OrdinaryDispatchSyncIsOneShotAndHasNoProgressWrapper` | structural |
| RDPG-RECOVERY-007(1) | `EmitStructuredStatementBuilderTests.Build_NestedRegions_ProducesStructuredTree` | structural |
| RDPG-RECOVERY-007(2) | `EmitStructuredStatementBuilderTests.Build_EndCaseWithoutActiveCase_Throws`, `EmitStructuredStatementBuilderTests.Build_MismatchedRegionEnd_Throws`, `EmitStructuredStatementBuilderTests.Build_OperationInsideRegionOutsideCase_Throws` | structural |
| RDPG-RECOVERY-007(3) | `ControlFlowEmissionTests.CaseTransferOutsideStructuredRegion_Throws`, `ControlFlowEmissionTests.DispatchCaseCaseTransfer_EmitsBreak`, `ControlFlowEmissionTests.LoopCaseLoopContinue_EmitsContinue`, `ControlFlowEmissionTests.LoopContinueOutsideStructuredRegion_Throws`, `ControlFlowEmissionTests.NoMatchLoopContinue_OutsideLoop_Throws`, `ControlFlowEmissionTests.OptionalInlineCaseTransfer_EmitsNoTransfer`, `CSharpProgramRenderingTests.NoMatchLoopContinueWithoutLoopFailsToRender` | structural |
| RDPG-RECOVERY-008(1) | `RecoveryClauseConformanceTests.OnlyAnOptedInRepeatedElementGetsMatchedRecoveryCalls` | structural |
| RDPG-RECOVERY-008(2) | `ControlFlowEmissionTests.RecoverableRepeat_AlwaysStopsAtEndOfInput` | structural |
| RDPG-RECOVERY-009(1) | `GrammarLlLoweringComponentsTests.GrammarPipeline_ReportsLeftRecursionDiagnostic` | structural |
| RDPG-RECOVERY-009(2) | `DiagnosticTests.LeftRecursionStopsBeforeAnythingIsGenerated` | structural |
| RDPG-RECOVERY-009(3) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-RECOVERY-010 | `GrammarExtensionConformanceTests.EveryLoopIterationMustConsumeInput` | structural |
| RDPG-RECOVERY-011(1) | `PrimitiveTests.ABufferMustEndInExactlyOneEndOfInput` | structural |
| RDPG-RECOVERY-011(2) | `PrimitiveTests.ABufferMustEndInExactlyOneEndOfInput` | structural |
| RDPG-RECOVERY-011(3) | `PrimitiveTests.ReadingPastTheEndReadsEndOfInput` | structural |
| RDPG-RECOVERY-012(1) | `OperandTests.TheEnteredRuleReadsTheCompositeInPartsWithExactSpans`, `SplitGuardRecoveryTests.EachPartHasItsExactSpan`, `SplitGuardRecoveryTests.NestedSplitScopesReadAClosingCompositeAsParts` | structural |
| RDPG-RECOVERY-012(2) | `PrimitiveTests.ACompositeOfTheWrongWidthIsARuntimeError` | structural |
| RDPG-RECOVERY-012(3) | `OperandTests.NestedSplitScopesOpenOnOneCompositeAndCloseOnAnother`, `OperandTests.TheEnteredRuleReadsTheCompositeInPartsWithExactSpans`, `PrimitiveTests.SplitScopesCloseInOrderAndOnlyForDeclaredModes`, `SplitGuardRecoveryTests.NestedSplitScopesReadAClosingCompositeAsParts` | structural |
| RDPG-RECOVERY-012(4) | `OperandTests.ACallerThatDoesNotSplitKeepsTheWholeToken`, `SplitGuardRecoveryTests.ASuffixParsesOutsideItsGuardsSplit`, `SplitGuardRecoveryTests.OperatorsOutsideEverySplitReadWhole` | structural |
| RDPG-RECOVERY-013(1) | `GrammarExtensionConformanceTests.AGuardReadsTokensThroughCursorsOnlyTheRuntimeMoves` | structural |
| RDPG-RECOVERY-013(2) | `PrimitiveTests.GuardCursorsStopAtTheirLimitAndSeeLineBreaksOnlyBeforeFirstParts` | structural |
| RDPG-RECOVERY-013(3) | `SplitGuardRecoveryTests.AGuardsTrialParseHonoursARulesSplit`, `SplitGuardRecoveryTests.ASucceedingGuardIsFollowedByOneConsumingParse` | structural |
| RDPG-RECOVERY-013(4) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.NewlineIsAGuardAtomTheRuntimeAnswers`, `PrimitiveTests.GuardCursorsStopAtTheirLimitAndSeeLineBreaksOnlyBeforeFirstParts` | structural |
| RDPG-RECOVERY-013(5) | `OperandTests.AGuardThatFailsAfterReadingPartsLeavesTheCompositeWhole`, `OperandTests.ASplitInsideAGuardScopesOnlyWhatItWraps`, `SplitGuardRecoveryTests.AFailedGuardMovesNothingAndReportsNothing` | structural |
| RDPG-RECOVERY-014 | `PrimitiveTests.ASoftTokenStandsInForItsBaseOnly`, `RuntimeEventsTests.ASoftTokenIsItsBaseWhereTheBaseIsExpected`, `RuntimeEventsTests.ASoftTokenIsItselfWhereTheGrammarNamesIt` | structural |
| RDPG-RECOVERY-015(1) | `RuntimeEventsTests.NestingPastTheLimitStopsTheParse` | structural |
| RDPG-RECOVERY-015(2) | `OperandTests.TheEnteredRuleReadsTheCompositeInPartsWithExactSpans`, `PrimitiveTests.ExitingAKindThatIsNotOpenIsARuntimeError`, `RuntimeEventsTests.NodesSpanFromTheirFirstTokenToTheirLastConsumed` | structural |
| RDPG-RECOVERY-015(3) | `PrimitiveTests.AMarkOpensOnlyInTheNodeItWasTakenIn`, `RuntimeEventsTests.ALeftAssociativeChainWrapsTheSameOperandAgain`, `RuntimeEventsTests.NodesSpanFromTheirFirstTokenToTheirLastConsumed`, `RuntimeEventsTests.PrefixInfixAndPostfixOperatorsBindByPrecedence` | structural |
| RDPG-RECOVERY-015(4) | `RuntimeEventsTests.ASoftTokenIsItsBaseWhereTheBaseIsExpected`, `SplitGuardRecoveryTests.RecoveryInsideACompositeSkipsItsRemainingParts` | structural |
| RDPG-RECOVERY-015(5) | `PrimitiveTests.EndOfInputIsConsumedOnce`, `RuntimeEventsTests.AStartRuleParseReportsEveryTokenExactlyOnce`, `RuntimeEventsTests.InputAfterTheStartRuleIsSkippedAsOneRun` | structural |
| RDPG-RECOVERY-015(6) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-RECOVERY-016(1) | `RuntimeEventsTests.AMissingTokenIsReportedAndNothingIsConsumed`, `SplitGuardRecoveryTests.ARecoverableRepetitionReachesTheEndOfInput` | structural |
| RDPG-RECOVERY-016(2) | `RuntimeEventsTests.InputAfterTheStartRuleIsSkippedAsOneRun` | structural |
| RDPG-RECOVERY-016(3) | `RuntimeEventsTests.ADecisionWithNoAlternativeReportsWhatItExpected` | structural |
| RDPG-RECOVERY-016(4) | `RuntimeEventsTests.ADecisionWithNoAlternativeReportsWhatItExpected`, `SplitGuardRecoveryTests.RecoveryInsideACompositeSkipsItsRemainingParts` | structural |
| RDPG-RECOVERY-016(5) | `SplitGuardRecoveryTests.ARecoverableRepetitionReachesTheEndOfInput` | structural |
| RDPG-RECOVERY-017 | `PrimitiveTests.GuardTrialParsesCountTowardTheNestingLimit`, `RuntimeEventsTests.NestingPastTheLimitStopsTheParse` | structural |
| RDPG-RECOVERY-018(1) | `ReviewSemanticsTests.GuardsUseOneStartCursorAndOnlyAtomsAdvance` | structural |
| RDPG-RECOVERY-018(2) | `ReviewSemanticsTests.GuardsUseOneStartCursorAndOnlyAtomsAdvance` | structural |
| RDPG-RECOVERY-018(3) | `ReviewSemanticsTests.GuardsUseOneStartCursorAndOnlyAtomsAdvance` | structural |
| RDPG-RECOVERY-018(4) | `OperandPlanningTests.ASplitBelowAGuardsRootScopesOnlyWhatItWraps`, `OperandTests.AGuardThatFailsAfterReadingPartsLeavesTheCompositeWhole`, `OperandTests.ASplitInsideAGuardScopesOnlyWhatItWraps` | structural |
| RDPG-RECOVERY-019(1) | `OperandTests.NoOperatorContinuesASealedRule` | structural |
| RDPG-RECOVERY-019(2) | `OperandTests.AnOperatorAfterASealedRuleIsNotPartOfItsExpression`, `OperandTests.NoOperatorContinuesASealedRule`, `OperandTests.OperatorsApplyAgainOnceATokenFollowsTheSealedRule` | structural |
| RDPG-RECOVERY-019(3) | `OperandTests.OperatorsApplyAgainOnceATokenFollowsTheSealedRule` | structural |
| RDPG-RECOVERY-019(4) | `OperandPlanningTests.AGuardThatTakesTokensWithoutATrialKeepsATrialsSeal`, `OperandTests.ATrialParseIsSealedWhereTheParseIs` | structural |
| RDPG-RECOVERY-020(1) | `OperandTests.AParseStopsAtItsWorkLimitWhereverThatFalls`, `OperandTests.TrialParsesThatMultiplyAreStoppedByTheLimitAndNotByTime`, `OperandTests.WorkIsCountedTheSameEveryTimeAndStartsAgainForEachParser` | structural |
| RDPG-RECOVERY-020(2) | `OperandTests.ALimitReachedInsideAGuardIsNotKeptAsItsAnswer`, `OperandTests.AParseStopsAtItsWorkLimitWhereverThatFalls`, `OperandTests.TrialParsesThatMultiplyAreStoppedByTheLimitAndNotByTime` | structural |
| RDPG-RECOVERY-020(3) | `OperandTests.TheDefaultLimitGrowsWithTheTokens` | structural |
| RDPG-RECOVERY-020(4) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-RECOVERY-021(1) | `OperandPlanningTests.AGuardPlanAsksTheMemoBeforeItEvaluates`, `OperandPlanningTests.AGuardThatOnlyReadsWhereItStandsIsNotKept`, `OperandTests.AGuardAskedAgainAtTheSamePlaceIsAnsweredFromTheMemo`, `OperandTests.TheMemoChangesNoEventOfAnyParse`, `OperandTests.TrialParsesThatMultiplyAreStoppedByTheLimitAndNotByTime` | structural |
| RDPG-RECOVERY-021(2) | `OperandTests.AGuardAskedAgainAtTheSamePlaceIsAnsweredFromTheMemo` | structural |
| RDPG-RECOVERY-021(3) | `OperandTests.ALimitReachedInsideAGuardIsNotKeptAsItsAnswer`, `OperandTests.TheMemoChangesNoEventOfAnyParse` | structural |
| RDPG-RECOVERY-021(4) | `OperandTests.TheMemoKeepsNoMoreAnswersThanItsLimit` | structural |
| RDPG-RECOVERY-021(5) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-RECOVERY-021(6) | no evidence required — the obligation is stated elsewhere | reference |
