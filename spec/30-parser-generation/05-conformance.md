---
id: RDPG-CONFORM
title: Conformance
part: parser-generation
authority: NORMATIVE
version: 0.1
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
---

# Conformance

This chapter specifies the evidence required to assess grammar parsing, analysis, planning, generated output, and consumer integration against chapters 01–04.

Evidence is classified as structural validation, golden or snapshot comparison, generated-runtime execution, or downstream integration. A conformance claim must identify the category it covers; static output comparison does not establish executed behavior.

## Why conformance is split this way

The consumer owns the integration evidence for its language (RDPG-CONFORM-009(1), (3)). Only the consumer combines its real grammar, token handling, sink and later compiler stages. A fixture can prove that rdpg executes a split or an operator correctly; only the Rill compiler can show that real programs produce the syntax and diagnostics Rill promises, and keeping those tests there keeps their expected results under the authority that can change the language.

Whether a failure is a diagnostic or an exception depends on who can fix the input (RDPG-CONFORM-004(3), RDPG-CONFORM-005(3), RDPG-CONFORM-006(2)). A grammar author can correct an invalid split or guard argument, so rdpg reports a diagnostic at that construct. A dangling ID or illegal terminator in a plan rdpg built means generation itself broke an invariant; the validator throws, and the Roslyn adapter reports it as `RDPG900`. Contract validation builds all its ID sets before the first check, so the fixed order (RDPG-CONFORM-004(2)) decides only which defect is reported first: generally a broken table before the instructions that use it.

Every case ends in an explicit terminator (RDPG-CONFORM-005(1), (2)) because a token expectation or a call alone cannot say whether execution returns or continues the surrounding construct. A loop has its own continuation point, so its endings are `Return` and `LoopContinue`; `CaseTransfer` belongs to dispatch and optional cases and would give a loop the wrong control flow.

The trailing-separator check is verified at two levels (RDPG-CONFORM-007(2)) because either stage could lose it. In `[1,2]` the repeat owns the comma; in `[1,]` it must leave the comma for the optional trailing separator. The plan test checks that comma-plus-item enters the loop and comma-plus-`]` exits; the emitted-source test checks that the C# looks at the second token before consuming the first. Stage boundaries are a conformance rule (RDPG-CONFORM-001) because empty tables are observable evidence that a stage kept its contract: a caller can inspect or rehydrate analysis facts without picking up executable decisions from an earlier run, and the tests catch such leakage even when a full build happens to render correct C#.

## Model

The four evidence categories cover different properties. A claim about one category must not be used as evidence for another category without the corresponding checks.

```mermaid
flowchart TD
    A["Structural pipeline tests\n(stage boundaries, determinism,\nhydration, graph projection,\ncontract validators)"]
    B["Golden/snapshot regression\n(DSL, dispatch/token-set\nfragments, emitted C#)"]
    C["Executed generated-runtime test"]
    D["Downstream freshness + Rill\nintegration evidence\n(rill-compiler)"]

    A --> T["Generated parser trusted"]
    B --> T
    C --> T
    D --> T
```

Rdpg owns structural, generated-text, and generated-runtime checks for its fixtures. A downstream consumer owns freshness and language-integration evidence for its generated parser.

## Rules and invariants

### RDPG-CONFORM-001 — Pipeline stage ownership boundaries

1. Each stage of the grammar-to-parser pipeline produces only the artifacts that belong to it.

2. The grammar stage yields an empty LL decision-plan table, an empty recovery-rule set, and an empty guard-pattern dispatch table.

3. The analysis stage adds FIRST/FOLLOW/reachable-rule facts but still produces no dispatch plans.

4. The plan stage is the first to produce an executable `PlanDispatch` operation, and a stage that leaks another stage's artifacts or withholds its own is a conformance failure.

### RDPG-CONFORM-002 — Deterministic rebuild and fact hydration

1. Building the parser plan twice from the same analyzed grammar model produces an identical LL-decision-plan count and identical pretty-printed DSL text, with no error-severity diagnostics from either build.

2. Rehydrating previously-computed analysis facts onto a freshly parsed and lowered grammar model reproduces the original Nullable/First/Follow/Follow2 bitsets, rule token sets, reachable-rule ids, and the three guard-required id sets bit-for-bit.

3. Analysis and planning behave as pure functions of the grammar model: same input, same output, no accumulated residue between runs.

### RDPG-CONFORM-003 — Grammar-graph projection conformance

1. The projected grammar graph embeds correct parent/child links for productions, non-terminal rule references, and Pratt/guard suffix links. Its element counts equal the packed HIR collections it was built from, and projecting the same grammar model twice yields the same graph.

2. The graph view is cached per grammar-model instance rather than recomputed on each access.

### RDPG-CONFORM-004 — Emitted-program referential integrity

1. Every identifier an emitted parser program references — token, token set, decision plan, guard plan (including one reachable only via a virtual suffix), rule, and OP scope — must resolve within that same program.

2. Contract validation must check token tables, split policies, decision-plan coverage, guard-plan coverage, recovery contracts, Pratt call-ref validity, and per-unit contracts, in that order, over a `ParserDslProgram` view of the emitted sections.

3. A dangling or out-of-range reference throws `InvalidOperationException` naming the specific missing id, rather than surfacing later as a runtime surprise.

### RDPG-CONFORM-005 — Dispatch, loop, and optional-case shape validation

1. A dispatch case and an optional-tokens case in a parser plan must end in a `Return` or `CaseTransfer` operation; a loop case must end in a `Return` or `LoopContinue` operation.

2. Ending in any other operation — a bare token-expectation or rule-call action with no explicit terminator, or a loop case ending in `CaseTransfer` — is rejected before the plan is trusted for emission.

3. Plan validation must enforce this per-context rule across every function's dispatch, loop, and optional-tokens cases and across Pratt atom/local-rule dispatch cases, throwing `InvalidOperationException` naming the rule id and case index on violation.

### RDPG-CONFORM-006 — Mechanism-specific structural and diagnostic conformance

1. Conformance evidence must cover acceptance and diagnostic paths for split policies and guard-atom argument shapes, including `@any`, `@sequence`, `@try`, pattern arguments, and token arguments.

2. Diagnostic cases must include duplicate split declarations, wrong split arity, failure to reconstruct the composite token spelling, variable-width split tokens, and an unknown split mode in a guard. These cases must produce diagnostics rather than uncaught exceptions.

3. Grammar-source recovery tests must verify continuation past malformed `@tokens`, `@ll`, and `@op` constructs at the next token group, rule declaration, or following rule, respectively.

4. Token-stream mark tests must verify failure on commit after disposal, repeated commit, and commit or disposal outside strict nesting order.

### RDPG-CONFORM-007 — Golden and snapshot regression coverage

1. Parser-generation output must be regression-tested against checked-in golden text at multiple levels: parser-event DSL for base, Pratt, and split grammars; per-kind dispatch-decision and token-set/recovery-branch fragments; and full emitted C# source for three representative fixture grammars.

2. A specific planning decision — the two-token boundary check before consuming a separator in a Pratt-local separated repeat with a trailing separator — must be verified directly at the plan level and in the emitted C# text.

3. Every golden file must have exactly one update path, gated by `RDPG_UPDATE_SNAPSHOTS`. The update and skip conditions both require the exact value `1`, making update mode and verify mode mutually exclusive within one test run.

### RDPG-CONFORM-008 — Executed generated-runtime evidence

1. Executed evidence is required: generated C# parser source must be compiled and run, not merely inspected.

2. Parsers generated from the fixture grammars are checked in beside the runtime's tests and compiled against `Rdpg.Runtime` with them. A test regenerates each one and requires it to match the checked-in file. The executing tests cover nested split scopes, exact virtual-part spans, operators left unsplit outside scope, guard-lookahead rollback and commit, a virtual suffix parsing outside its guard's split, a guard's trial parse through a rule's own split, recovery reaching end-of-input within a composite token and within a repetition, several tokens of lookahead, `@newline` and conditional candidates, soft acceptance, the event stream an operator binding produces, and the nesting limit. A generated lexer is checked in and run the same way; its tests cover keywords, the longest match, recovery forms, trivia and line breaks, every condition, modes and frames, `@eof`, and invalid characters (RDPG-LEX).

### RDPG-CONFORM-009 — Downstream freshness and Rill-language integration evidence

1. Freshness and Rill-language integration evidence must be supplied by the consuming component. It generates the lexer and parser it compiles with rdpg's source generator (RDPG-SOURCEGEN) on every build.

2. Reference: A parser generated by the build cannot be stale, so it needs no separate freshness check. A checked-in snapshot is checked by regenerating the lexer and parser and comparing their text with it.

3. Integration evidence must cover module, function, and expression recognition; generic angle-bracket splitting; contextual spellings; delimiter recovery; and parsing the three standard-library fixtures.

4. Event-sink evidence must cover parent/child ownership, end-marker and lookahead requirements, deterministic child ordering, and skipped tokens becoming typed error nodes.

## Conformance

| Rule | Evidence | Level |
|---|---|---|
| RDPG-CONFORM-001 | `PipelineBoundaryTests` (3 dedicated methods, one per stage) | structural |
| RDPG-CONFORM-002 | `PipelineIdempotencyTests`, `AnalysisHydrationTests` | structural |
| RDPG-CONFORM-003 | `GrammarGraphProjectionTests` (5 methods: production/rule links, Pratt/guard suffix links, packed-HIR count parity, build determinism, per-model view caching) | structural |
| RDPG-CONFORM-004 | `EmitProgramContractValidator` + `EmitProgramContractValidatorTests` (4 corruption cases, exact messages) | structural |
| RDPG-CONFORM-005 | `PlanDispatchCaseValidator` + `PlanDispatchCaseMaterializationTests` (accept across dispatch/loop/optional + 4 reject shapes, one nested in another case) | structural |
| RDPG-CONFORM-006 | `SplitPolicyAnalysisTests`, `GuardAtomValidationTests`, `ParserRecoveryTests`, `TokenStreamMarkLifecycleTests` | structural |
| RDPG-CONFORM-007 | `GenerationOutputParityTests`, `ParserDslGoldenTests`, `DispatchPlanGoldenTests`, `TokenSetSnapshotTests`, `TrailingSeparatorListPlanningTests`, `SnapshotUpdateTests` (single gated path); proves generated text only, never executed behavior (see RDPG-CONFORM-008) | structural |
| RDPG-CONFORM-008 | `Rdpg.Runtime.Tests` compiles checked-in generated parsers against the runtime and runs them; `GeneratedFixtureFreshnessTests` keeps them current | executable |
| RDPG-CONFORM-009 | the compiler's syntax projects reference `Rdpg.SourceGenerator` and list their grammar as an additional file; `ParserIntegrationTests`, `SyntaxOwnershipTests` — all owned by the compiler component under `compiler/`, not by `rdpg/` | structural and executable |
