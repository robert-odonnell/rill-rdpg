---
id: RDPG-CONTRACT
title: Generated-parser contract
part: parser-generation
authority: NORMATIVE
version: 0.1
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
---

# Generated-parser contract

This chapter specifies the boundary between the parser plan produced by analysis and planning and the C# source file the emitter writes: the neutral emit model the emitter consumes, the referential-integrity gate that model must pass before it is rendered, and the observable contract — the runtime library the parser compiles against, deterministic emission order, naming and provenance, and emission choices — that a generated parser presents once emitted. It does not own how a `ParserPlan` is derived (analysis and planning), how the runtime behaves when a parser runs (RDPG-RECOVERY), code-generation mechanics beyond what is contractually observable, or Rill-language host integration (conformance).

Input is a validated `ParserPlan`; output is generated C# source that completes the consumer's partial parser and lexer classes, produced by assembling the plan into an ordered, referentially-checked emit model and then rendering that model. The source compiles against the `Rdpg.Runtime` library as emitted.

## Why the generated parser looks like this

Parse functions report Enter/Exit events to a sink rather than returning a tree (RDPG-CONTRACT-013). The sink lets each consumer keep what it needs: a compiler builds its syntax tree, an inspector records tokens, missing input and skipped runs, from the same parser. `Mark` and `EnterAt` let a Pratt operator take its already-parsed left operand as its first child without imposing a tree class.

The neutral emit model stays even with one target (RDPG-CONTRACT-001, RDPG-CONTRACT-006(1)). It gives the validator, the DSL snapshots and the C# renderer the same named tables and instructions, so the renderer works without the interner and without repeating analysis; the architecture tests enforce the dependency. It does not wait on a second backend for its justification.

The runtime primitives live in the shared `Rdpg.Runtime` (RDPG-CONTRACT-009(1), (2)). Before rdpg became a Roslyn source generator, every host supplied them (RDPG-CONTRACT-005), which was brittle and error-prone: a fix to split traversal, guard cursors or recovery had to reach each copy. There is no reason to move them back. The runtime builds for `netstandard2.0` and the generator must give the same output on .NET Framework (RDPG-CONTRACT-009(8), RDPG-CONTRACT-014(3)) because Roslyn source generators require it, for as long as Roslyn does. Token and node kinds are `ushort` by design (RDPG-CONTRACT-009(3)); there is no plan to widen them.

Units are ordered by call dependency (RDPG-CONTRACT-004) for reproducibility, not for C#: equivalent builds give the same sequence for source review, DSL snapshots and golden files, strongly connected components keep mutually recursive units together, and the lowest original index settles otherwise arbitrary choices. The parser carries no token spellings (RDPG-CONTRACT-009(7)) because it consumes an already-classified token buffer: prediction, soft tokens and splitting need kind IDs and part widths, which a handwritten lexer supplies as readily as a generated one.

A consumer's build generates its parser from the grammar it compiles, so there is no stored copy to go stale and nothing to check in (RDPG-CONTRACT-010(3)). rdpg's own fixture parsers are different: they are test inputs and reviewable expected output, compiled and executed by the runtime suite, with a freshness test that regenerates them and detects drift (RDPG-CONFORM-008(2)).

## Model

The emit model contains token, guard, decision, recovery, Pratt, and rule-unit sections. Its units must be ordered by call dependency and its references validated before rendering. The C# emitter is its only consumer.

```mermaid
flowchart LR
    Plan["ParserPlan"]
    Sections["Per-concern section builders"]
    Order["EmitUnitOrderBuilder\n(call-dependency order)"]
    Validate["EmitProgramContractValidator.Validate"]
    Model["Neutral emit model\n(EmitParserProgram)"]
    Emitter["CSharpCodeGenerator"]
    Out["one .cs file per class"]
    Runtime["Rdpg.Runtime"]

    Plan --> Sections --> Order --> Validate --> Model
    Model --> Emitter --> Out
    Out -. "compiles against" .-> Runtime
```

The parser's generated file holds the token enum, the node enum, and the parser class's part. When the grammar has a `@lexer` block, the lexer's file holds the lexer class's part and its error enum (RDPG-LEX-016). The parser class derives from the runtime's `Parser<TToken, TNode>` and carries the grammar's tables. A host constructs it over a token buffer and a sink, calls `Parse()`, which parses the start rule, and receives the parse as events (RDPG-RECOVERY-015).

## Emitter-owned choices

The neutral emit model does not mandate node-kind declarations or identifier collision-safety; the emitter decides them. The C# emitter emits a node-kind enum and de-duplicates token, rule, and OP-scope names with a deterministic numeric suffix on collision.

## Rules and invariants

### RDPG-CONTRACT-001 — A single neutral emit model feeds the emitter

1. A generated parser is rendered from one neutral emit model: a fixed-order, flat sequence of table sections (tokens, names, token-sets, split-policies, guards, decisions, recovery, Pratt) followed by per-rule and per-Pratt instruction units. When built, the lexer section follows the parser sections.

2. Generation must assemble one `EmitParserProgram` per run and supply it unchanged to the emitter.

3. The emitter reads nothing else: `Rdpg.Emit.CSharp` references no rdpg assembly but `Rdpg.Core`, where the emit model lives, and does not use the grammar's interner.

### RDPG-CONTRACT-002 — Referential integrity gates rendering

1. Before the emitter renders the emit model, contract validation must check every token, token-set, rule, decision-plan, guard-plan, split-mode, and OP-scope reference the model carries against the ids the model itself declares, and check every call reference's rule id and OP-scope against the originating `ParserPlan`. This check runs on the parser sections before the builder adds the optional lexer section and returns the model.

### RDPG-CONTRACT-003 — A contract violation is an unconditional hard failure

1. Any referential-integrity violation throws `InvalidOperationException` naming the missing or invalid id; there is no severity level, warning, or recoverable path.

2. In the source generator this, like any other exception raised while assembling, validating, or rendering the program, is reported as `RDPG900`, a generation failure distinct from the grammar-level diagnostics of the same run (RDPG-SOURCEGEN-005(2)).

### RDPG-CONTRACT-004 — Deterministic call-dependency order

1. Parser functions and Pratt units must be ordered by their call-dependency graph.

2. Dependencies include rule calls, optional-expression calls, Pratt-parse calls, and Pratt atom and suffix calls.

3. The ordering must use strongly connected components and a topological ordering of those components.

4. Ties are broken by each component's minimum original unit index.

5. Reordering occurs only when there is more than one component.

6. Identical grammar input must produce identical emitted unit order.

### RDPG-CONTRACT-006 — One C# target

1. Reference: C# is the only output target, so there is no setting that chooses another.

2. Generation must write one file for each class it completes (RDPG-CONTRACT-010(5)).

3. The emitter must render the neutral section sequence it is given, in order and unchanged.

4. C# syntax and declarations are governed by the emitter's own requirements.

### RDPG-CONTRACT-008 — Runtime and generated-text evidence

1. Runtime conformance requires generating a parser from a fixture grammar, compiling it against `Rdpg.Runtime` as emitted, and executing split, guard, and recovery scenarios.

2. Golden-file comparison of emitted C# establishes generated-text conformance only.

3. Comparison normalizes line endings and trims the ends. It must not be reported as executed-parser conformance.

4. Reference: Recorded evidence and required conformance categories are specified in RDPG-CONFORM.

### RDPG-CONTRACT-009 — A generated parser compiles against the runtime library

1. Reference: This rule replaces RDPG-CONTRACT-005, under which every host defined the runtime primitives a generated parser calls.

2. A generated file must compile against `Rdpg.Runtime` with no change. It defines everything else it uses, and it never requires a host to define a primitive.

3. The parser class must derive from `Rdpg.Runtime.Parser<TToken, TNode>`, where `TToken` and `TNode` are the file's own token and node enums. Both enums have underlying type `ushort`.

4. The file must name the runtime contract it was generated for, as `Rdpg.Runtime.ContractV1`, when it builds its tables. A file generated for another contract therefore fails to compile rather than misbehaving at run time.

5. The tables the parser hands the runtime are the grammar's `EndOfInput` kind (added after the declared token kinds if the grammar omits it), every soft token with its base token (RDPG-GRAMMAR-004(3)), and every split mapping with its mode, composite, parts, and part widths.

6. The parser's generated part declares one public constructor, taking a `TokenBuffer` and an `IParseSink`.

7. The parser class exposes its tables as `Tables`, from which a host reads which kinds stand in for another. It carries no list of token spellings: a grammar's spellings reach text through its generated lexer (RDPG-LEX).

8. `Rdpg.Runtime` has a `net10.0` build and a `netstandard2.0` build. A generated file must compile and run against either.

### RDPG-CONTRACT-010 — Names, visibility, and provenance

1. Generation completes partial classes that the consumer declares: the parser class, and the lexer class when one is asked for (RDPG-LEX-016(1)). It is given each class's namespace, its name, and whether it is public; the source generator takes them from the attributed classes themselves (RDPG-SOURCEGEN-002(3)).

2. Each file must begin with `// <auto-generated />`, followed by a generation comment and the runtime-contract comment. In a source-generator build the header also names the grammar file and gives the SHA-256 of its UTF-8 text with CRLF normalized to LF. Direct emitter calls take the grammar name and hash as optional inputs.

3. Reference: Generated files are not checked in. The consumer's build generates them (RDPG-CONFORM-009), so there is no separate step that verifies them.

4. The emitted files must compile without warnings. They must contain no unreachable code, unused locals, or unused fields.

5. The parser's file declares the token enum `TokenKind`, the node enum `NodeKind`, and the parser's part. The lexer's file declares the lexer's error enum and the lexer's part, and declares `TokenKind` itself when no parser is generated. Each enum is in the namespace of the class whose file declares it, and is public when that class is public and internal otherwise. A file in another namespace names `TokenKind` qualified.

6. A generated part declares `partial class`, the class's name, and its base class, and no other modifier: the consumer's declaration gives the class's accessibility and any `sealed`. The base class is written with `global::`, so a consumer class named `Parser` or `Lexer` compiles.

7. The parse function of an emitted, named `@ll` rule, including an operator-table target, is `public void Parse_<Rule>()`, using the rule's emitted C# identifier. Synthesised rule functions, operator-local rule functions, and binding-power helpers are private. When the grammar declares a `@start` rule, the parser also declares `public void Parse()`, which parses that rule.

### RDPG-CONTRACT-011 — Host-built node kinds

1. The node enum lists every rule's node kind, then the names of the grammar's `@nodes` block (RDPG-GRAMMAR-011) in declaration order. A `@nodes` name is a node kind the host builds; no parse function opens a node of that kind.

### RDPG-CONTRACT-012 — Soft tokens are accepted where their base is

1. Generated code must never compare a token against a kind that has soft tokens with `==`. It asks the runtime's `Accepts(expected, actual)`, which holds for the kind itself and each of its soft tokens.

2. A switch that has a case for a token with soft tokens must also route each of those soft tokens to that case, unless another case of the same switch names it.

3. `Expect`, `Match`, `InSet`, and `GuardExpect` accept soft tokens through the runtime's own table (RDPG-RECOVERY-014).

### RDPG-CONTRACT-013 — Parse functions report structure; they return nothing

1. A rule's parse function returns nothing. It opens its node with `Enter(kind)` and closes it with `Exit(kind)`; a nested rule's node becomes a child of whatever node is open when it starts.

2. A Pratt parse function notes `Mark()` before it parses a left operand. When an operator binds, it opens the operator's node with `EnterAt(mark, kind)`, which makes the left operand that node's first child. A left-associative chain reuses the same mark.

3. A guard trial-parse function opens a guard-depth scope with `EnterGuard()` and emits nothing.

4. The parse function of a `@sealed` rule calls `Seal()` after `Exit(kind)`, and its trial-parse function calls `GuardSeal()` when the trial succeeds. In a grammar that declares a sealed rule, each turn of an operator loop begins by leaving the loop when `Sealed` holds, and each turn of a trial's operator loop when `GuardSealed` holds (RDPG-RECOVERY-019). A grammar that declares none has neither test.

5. The plan function of a guard with a `@try` first asks the runtime for a kept answer (`GuardKey`, `GuardRecall`). Only when there is none does it evaluate the guard, in a function of its own, and it hands the answer to `GuardRemember` (RDPG-RECOVERY-021). A guard with no `@try` is evaluated where it is asked, as before; where it has a `@sequence` and the grammar seals a rule, it returns through `GuardKeepSeal`, which leaves a trial parse as sealed as the guard found it (RDPG-RECOVERY-019(4)).

6. A `@split` below a guard's root is evaluated through `GuardInSplit(mode, …)`, which holds the mode for that part of the expression (RDPG-RECOVERY-018(4)).

### RDPG-CONTRACT-014 — The generated text depends only on its inputs

1. The generated text depends on the grammar, the target namespaces, class names and accessibility, the header name and hash, and the inspection option. The runtime that hosts the generator, and that runtime's culture, must not change it.

2. Numbers in the generated text are written in the invariant culture.

3. Reference: Character data is carried with rdpg rather than read from the host (RDPG-LEX-003(2)). The source generator running on .NET Framework and on .NET 10 generates the same files.

### RDPG-CONTRACT-015 — Optional inspection observations

1. Inspection instrumentation is opt-in. With it disabled, generated output is byte-identical to output before inspection support.

2. An observer records the result of a predicate evaluated by the parser; it must never re-evaluate that predicate.

3. Observations made during trial parsing are marked speculative and are excluded from committed alternative coverage.

## Conformance

<!-- Evidence references correspond to // spec: links in tests. -->

| Rule | Evidence | Level |
|---|---|---|
| RDPG-CONTRACT-001(1) | `CSharpProgramRenderingTests.RenderedProgramFollowsTheSectionOrder` | structural |
| RDPG-CONTRACT-001(2) | `EmissionClauseConformanceTests.TheEmitterRendersOneFilePerPartFromAnUnchangedNeutralProgram` | structural |
| RDPG-CONTRACT-001(3) | `ArchitectureTests.TheEmitterReadsOnlyTheEmitModel` | structural |
| RDPG-CONTRACT-002 | `EmitProgramContractValidatorTests.InvalidCallRefScopeOrRule_Throws`, `EmitProgramContractValidatorTests.MissingDecisionPlan_Throws`, `EmitProgramContractValidatorTests.MissingGuardPlanReferencedByVirtualSuffix_Throws`, `EmitProgramContractValidatorTests.OutOfRangeTokenSetReference_Throws` | structural |
| RDPG-CONTRACT-003(1) | `EmitProgramContractValidatorTests.InvalidCallRefScopeOrRule_Throws`, `EmitProgramContractValidatorTests.MissingDecisionPlan_Throws`, `EmitProgramContractValidatorTests.MissingGuardPlanReferencedByVirtualSuffix_Throws`, `EmitProgramContractValidatorTests.OutOfRangeTokenSetReference_Throws` | structural |
| RDPG-CONTRACT-003(2) | `DiagnosticTests.AnExceptionFromRdpgIsAnErrorNotAThrow` | structural |
| RDPG-CONTRACT-004(1) | `EmissionClauseConformanceTests.CyclesStayTogetherAndIndependentComponentsUseOriginalOrder` | structural |
| RDPG-CONTRACT-004(2) | `EmissionClauseConformanceTests.EveryCallFormContributesADependencyEdge` | structural |
| RDPG-CONTRACT-004(3) | `EmissionClauseConformanceTests.CyclesStayTogetherAndIndependentComponentsUseOriginalOrder` | structural |
| RDPG-CONTRACT-004(4) | `EmissionClauseConformanceTests.CyclesStayTogetherAndIndependentComponentsUseOriginalOrder` | structural |
| RDPG-CONTRACT-004(5) | `EmissionClauseConformanceTests.AGraphWithOneComponentPreservesItsOriginalUnitOrder` | structural |
| RDPG-CONTRACT-004(6) | `EmissionClauseConformanceTests.CyclesStayTogetherAndIndependentComponentsUseOriginalOrder` | structural |
| RDPG-CONTRACT-006(1) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-CONTRACT-006(2) | `EmissionClauseConformanceTests.TheEmitterRendersOneFilePerPartFromAnUnchangedNeutralProgram`, `PartialEmissionTests.EachEnumGoesWithItsClassAndTakesItsAccessibility` | structural |
| RDPG-CONTRACT-006(3) | `EmissionClauseConformanceTests.TheEmitterConsumesTheOrderedNeutralSectionsUnchanged` | structural |
| RDPG-CONTRACT-006(4) | `EmissionClauseConformanceTests.TheEmitterRendersOneFilePerPartFromAnUnchangedNeutralProgram` | structural |
| RDPG-CONTRACT-008(1) | `GeneratedFixtureFreshnessTests.CheckedInFixtureParserIsCurrent` | structural |
| RDPG-CONTRACT-008(2) | `GenerationOutputParityTests.CSharpOutputMatchesComplexLanguageGolden` | structural |
| RDPG-CONTRACT-008(3) | `GenerationOutputParityTests.GoldenTextNormalizationIgnoresLineEndingsAndOuterWhitespaceOnly` | structural |
| RDPG-CONTRACT-008(4) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-CONTRACT-009(1) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-CONTRACT-009(2) | `ContractTests.AGeneratedParserIsARuntimeParserOverItsOwnEnums`, `FixtureGrammarTests.TheGeneratedCodeNeedsNoConsumerUsingsAndCompilesCleanly` | structural |
| RDPG-CONTRACT-009(3) | `ContractTests.AGeneratedParserIsARuntimeParserOverItsOwnEnums`, `CSharpProgramRenderingTests.RenderedProgramFollowsTheSectionOrder` | structural |
| RDPG-CONTRACT-009(4) | `CSharpProgramRenderingTests.RenderedProgramFollowsTheSectionOrder` | structural |
| RDPG-CONTRACT-009(5) | `PrimitiveTests.ContractTablesRejectMalformedSoftTokensAndSplits`, `PrimitiveTests.TheBufferAndTheTablesMustAgreeOnEndOfInput` | structural |
| RDPG-CONTRACT-009(6) | `ContractTests.AGeneratedParserIsARuntimeParserOverItsOwnEnums`, `CSharpProgramRenderingTests.RenderedProgramFollowsTheSectionOrder`, `PrimitiveTests.TheBufferAndTheTablesMustAgreeOnEndOfInput` | structural |
| RDPG-CONTRACT-009(7) | `RuntimeContractEmissionTests.TheParserExposesItsTablesAndNoSpellingList` | structural |
| RDPG-CONTRACT-009(8) | `FrameworkHostTests.AGeneratedLexerAndParserRunOnTheNetStandardRuntime` | structural |
| RDPG-CONTRACT-010(1) | `GenerationTests.EachTargetGetsOneFileNamedForIt`, `GenerationTests.TheEnumsTakeTheTargetsAccessibility` | structural |
| RDPG-CONTRACT-010(2) | `GenerationTests.TheGrammarHashIgnoresLineEndings`, `GenerationTests.TheHeaderNamesTheGrammarFileWithoutItsDirectory` | structural |
| RDPG-CONTRACT-010(3) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-CONTRACT-010(4) | `ContractTests.AGeneratedParserIsARuntimeParserOverItsOwnEnums`, `FixtureGrammarTests.TheGeneratedCodeNeedsNoConsumerUsingsAndCompilesCleanly` | structural |
| RDPG-CONTRACT-010(5) | `GenerationTests.AParserNeedsNoLexerAndALexerNeedsNoParser`, `PartialEmissionTests.ALexerWithoutAParserDeclaresTheTokenEnum`, `PartialEmissionTests.EachEnumGoesWithItsClassAndTakesItsAccessibility` | structural |
| RDPG-CONTRACT-010(6) | `GenerationTests.ALexerAndParserNamedLikeTheRuntimesClassesCompileAndRun`, `PartialEmissionTests.APartDeclaresNoModifiersAndQualifiesItsBase` | structural |
| RDPG-CONTRACT-010(7) | `FixtureGrammarTests.ARuleRdpgSynthesisesIsPrivate`, `GenerationTests.AGrammarWithoutAStartRuleHasNoParse`, `GenerationTests.TheParsersApiIsParseAndTheGrammarsOwnRules` | structural |
| RDPG-CONTRACT-011 | `RuntimeContractEmissionTests.HostNodeKindsFollowTheRulesKinds` | structural |
| RDPG-CONTRACT-012(1) | `RuntimeContractEmissionTests.KindsWithSoftTokensAreTestedThroughTheRuntime`, `RuntimeEventsTests.ASoftTokenIsItsBaseWhereTheBaseIsExpected` | structural |
| RDPG-CONTRACT-012(2) | `RuntimeContractEmissionTests.KindsWithSoftTokensAreTestedThroughTheRuntime`, `RuntimeEventsTests.ASoftTokenIsItselfWhereTheGrammarNamesIt` | structural |
| RDPG-CONTRACT-012(3) | `RuntimeEventsTests.ASoftTokenIsItsBaseWhereTheBaseIsExpected` | structural |
| RDPG-CONTRACT-013(1) | `RuntimeContractEmissionTests.ParseFunctionsReportStructureAndReturnNothing` | structural |
| RDPG-CONTRACT-013(2) | `RuntimeContractEmissionTests.ParseFunctionsReportStructureAndReturnNothing`, `RuntimeEventsTests.ALeftAssociativeChainWrapsTheSameOperandAgain`, `RuntimeEventsTests.PrefixInfixAndPostfixOperatorsBindByPrecedence` | structural |
| RDPG-CONTRACT-013(3) | `PrimitiveTests.GuardTrialParsesCountTowardTheNestingLimit`, `RuntimeContractEmissionTests.ParseFunctionsReportStructureAndReturnNothing` | structural |
| RDPG-CONTRACT-013(4) | `OperandPlanningTests.OperatorLoopsTestForASealedOperandOnlyInAGrammarThatSealsOne`, `OperandTests.ATrialParseIsSealedWhereTheParseIs`, `OperandTests.NoOperatorContinuesASealedRule` | structural |
| RDPG-CONTRACT-013(5) | `OperandPlanningTests.AGuardPlanAsksTheMemoBeforeItEvaluates`, `OperandPlanningTests.AGuardThatOnlyReadsWhereItStandsIsNotKept`, `OperandPlanningTests.AGuardThatTakesTokensWithoutATrialKeepsATrialsSeal`, `OperandTests.AGuardAskedAgainAtTheSamePlaceIsAnsweredFromTheMemo` | structural |
| RDPG-CONTRACT-013(6) | `OperandPlanningTests.ASplitBelowAGuardsRootScopesOnlyWhatItWraps` | structural |
| RDPG-CONTRACT-014(1) | `FrameworkHostTests.TheGeneratorOnDotNetFrameworkWritesTheCheckedInFiles`, `HostIndependenceTests.TheHostCultureDoesNotChangeTheGeneratedText` | structural |
| RDPG-CONTRACT-014(2) | `HostIndependenceTests.TheHostCultureDoesNotChangeTheGeneratedText` | structural |
| RDPG-CONTRACT-014(3) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-CONTRACT-015(1) | `InspectionEmissionTests.InspectionOffPreservesExistingGeneratedBytes` | structural |
| RDPG-CONTRACT-015(2) | `InspectorTests.InspectionPreservesParsingAndDetectsReferenceDifferences`, `InspectorTests.ObserversReceiveOneEvaluationAndExcludeTrialCoverage` | structural |
| RDPG-CONTRACT-015(3) | `InspectorTests.InspectionPreservesParsingAndDetectsReferenceDifferences`, `InspectorTests.ObserversReceiveOneEvaluationAndExcludeTrialCoverage` | structural |
