---
id: RDPG-SOURCEGEN
title: The Roslyn source generator
part: parser-generation
authority: APPROVED
version: 0.1
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
  - RDPG-CONTRACT
  - RDPG-LEX
---

# The Roslyn source generator

This chapter specifies how rdpg runs as a Roslyn incremental source
generator: how a C# project declares the classes rdpg completes, how the
generator finds the grammar, what it adds to the compilation, and what it
reports. The generated text itself is RDPG-CONTRACT's and RDPG-LEX's. The
grammar language, analysis and planning are chapters 01 to 03.

A consumer declares a partial class for the parser and, if it wants one,
for the lexer, marks each with an attribute, and adds one grammar to the
project. An ordinary build generates the rest. There is no other step.

## Why the source generator works this way

A project has one grammar (RDPG-SOURCEGEN-001(2), RDPG-SOURCEGEN-003(1)), which gives the parser and lexer one token vocabulary and one owner for the generated enums, and lets the generator analyse the grammar once and render both targets from it. A grammar per target would need association and naming rules that this design does not define. The grammar is found as the one `.ebnf` file in `AdditionalFiles` (RDPG-SOURCEGEN-001(1)), which registers it as a build input Roslyn tracks; a path in an attribute would be a second place to update when the file moves. One class may not carry both attributes (RDPG-SOURCEGEN-001(3)): it could, but keeping the roles apart leaves consumers free to use their own lexer.

Any grammar error means nothing is generated (RDPG-SOURCEGEN-004(2)). Both targets come from one validated grammar, and the lexer may use a `TokenKind` enum emitted beside the parser; generating a supposedly healthy target after an error would need a separate contract for which shared artifacts are trustworthy. The gate gives one predictable outcome per compilation.

Each grammar diagnostic is reported under one of two Roslyn IDs by severity, with rdpg's own code in the message (RDPG-SOURCEGEN-005(1)). This follows from how Roslyn reports warnings and errors, and how the compiler behaves when warnings are treated as errors.

Roslyn stays out of the pipeline assemblies (RDPG-SOURCEGEN-008(1)) because Roslyn is only the host: grammar parsing, analysis, planning, rendering and the generated parser are used by tests and tools such as the grammar inspector without it, and the architecture tests check the references. C# 12 is the floor (RDPG-SOURCEGEN-007(1)) because it was the current version when rdpg was first written; it may rise, at a cost to consumers who cannot follow.

A target is a partial, top-level, non-generic, non-static, non-file-local class (RDPG-SOURCEGEN-002) because the generator emits a separate namespace-level `partial class` with an instance constructor and a runtime base class. A non-partial declaration cannot merge; a record cannot merge with a class declaration; a file-local type is not the same type from the generated file; a nested type would need its containing declarations reproduced, and a generic one its type parameters; a static class can have neither the constructor nor the base class.

## Terminology

- **Target.** A class that carries `[RdpgParser]` or `[RdpgLexer]`.
- **Grammar file.** An `AdditionalFiles` item of the compilation whose path
  ends in `.ebnf`, compared without regard to case.
- **Bootstrap diagnostic.** A diagnostic about the targets and grammar files
  rather than about the grammar's content. It is located on a target's
  declaration.

## Model

```mermaid
flowchart LR
    Grammar[".ebnf AdditionalFiles"]
    Targets["[RdpgParser] / [RdpgLexer]\npartial classes"]
    Associate["association\n(bootstrap diagnostics)"]
    Build["rdpg pipeline\n(cached by grammar path and text)"]
    Render["C# renderer"]
    Out["Ns.Parser.Rdpg.g.cs\nNs.Lexer.Rdpg.g.cs"]

    Grammar --> Associate
    Targets --> Associate
    Associate --> Build --> Render --> Out
    Associate --> Render
```

## Rules and invariants

### RDPG-SOURCEGEN-001 — The attributes

1. `Rdpg.Runtime` declares `Rdpg.Runtime.RdpgParserAttribute` and
   `Rdpg.Runtime.RdpgLexerAttribute`. Each takes no arguments, applies only to
   classes, and may appear once on a class.

2. A project has at most one class with each attribute. Every target of an
   attribute that more than one class carries gets `RDPG104`.

3. A class that carries both attributes gets `RDPG106`.

### RDPG-SOURCEGEN-002 — What a target may be

1. A target must be a class declared `partial`. A record, or a class with no
   `partial` declaration, gets `RDPG100`.

2. A target must be top-level, non-generic, not `static`, and not
   file-local. Anything else gets `RDPG103`.

3. The target's namespace, name, and accessibility are the ones RDPG-CONTRACT-010
   generates for. A target declared `public` is public; any other target is
   internal.

### RDPG-SOURCEGEN-003 — The grammar

1. When a project has a target, it must have exactly one grammar file. With
   none, every target gets `RDPG101`; with more than one, every target gets
   `RDPG102`.

2. A lexer target gets `RDPG105` when association and the grammar build succeed
   but the grammar has no `@lexer` block.

3. The grammar's name in the generated headers is the grammar file's name
   without its directory (RDPG-CONTRACT-010(2)).

### RDPG-SOURCEGEN-004 — What is generated

1. When there is no error, the generator adds one source file for each
   target, holding the text RDPG-CONTRACT-010 specifies for that class. The
   file is named for the target's full name: `{Namespace}.{Name}.Rdpg.g.cs`,
   or `{Name}.Rdpg.g.cs` in the global namespace.

2. A grammar error, or any bootstrap diagnostic, means nothing is generated.
   The compilation retains the consumer's declarations and may also report
   errors from uses of the missing generated members.

3. The generated text must be the same whatever the order of the
   compilation's syntax trees and additional files.

### RDPG-SOURCEGEN-005 — Grammar diagnostics

1. Each diagnostic the rdpg pipeline reports on the grammar is a Roslyn
   diagnostic located at its span in the grammar file: an error is
   `RDPG001` and a warning is `RDPG002`. The message begins with rdpg's own
   code.

2. An exception that escapes the rdpg pipeline or the renderer is `RDPG900`,
   an error with no source location that names the grammar file, exception
   type, and message. Cancellation propagates to Roslyn.

### RDPG-SOURCEGEN-006 — Incremental work

1. The incremental build stage uses the associated grammar's path and text as
   its input. An edit that leaves the grammar and all target identities and
   shapes the same reuses the pipeline and renderer results.

2. No stage's cached value holds a Roslyn symbol, syntax node, or location.
   Declaration locations are collected apart and feed only the diagnostics.

### RDPG-SOURCEGEN-007 — The language version

1. The generated text needs C# 12. When the compilation's language version
   is lower, every target gets `RDPG107`, which names the version the
   project uses and the version rdpg needs, and nothing is generated.

### RDPG-SOURCEGEN-008 — Roslyn is only the host

1. `Rdpg.Core`, `Rdpg.Planning`, `Rdpg.Emit.CSharp` and `Rdpg.Runtime`
   reference no Roslyn assembly. Only `Rdpg.SourceGenerator` does.

2. The generator runs on .NET Framework as on .NET. Both generate the same
   text from the same inputs (RDPG-CONTRACT-014(1)).

## Failure behavior

Normal bad input is a diagnostic: a malformed grammar is `RDPG001`, a missing
or ambiguous grammar, a misdeclared class, or too old a language version is a
bootstrap diagnostic.
`RDPG900` is the only diagnostic that indicates a defect in rdpg.

## Conformance

<!-- Evidence references correspond to // spec: links in tests. -->

| Rule | Evidence | Level |
|---|---|---|
| RDPG-SOURCEGEN-001(1) | `GenerationTests.TheAttributesTakeNothingAndMarkOneClassOnce` | structural |
| RDPG-SOURCEGEN-001(2) | `DiagnosticTests.TwoParsersAreAnErrorOnBoth` | structural |
| RDPG-SOURCEGEN-001(3) | `DiagnosticTests.OneClassCannotBeBoth` | structural |
| RDPG-SOURCEGEN-002(1) | `DiagnosticTests.ATargetThatIsNotAPartialClassIsAnError` | structural |
| RDPG-SOURCEGEN-002(2) | `DiagnosticTests.ATargetMustBeTopLevelNonGenericAndNonStatic` | structural |
| RDPG-SOURCEGEN-002(3) | `GenerationTests.TheEnumsTakeTheTargetsAccessibility` | structural |
| RDPG-SOURCEGEN-003(1) | `DiagnosticTests.AProjectWithoutAGrammarIsAnErrorOnEachTarget`, `DiagnosticTests.AProjectWithTwoGrammarsIsAnErrorNamingThemInOrder` | structural |
| RDPG-SOURCEGEN-003(2) | `DiagnosticTests.ALexerNeedsTheGrammarsLexerBlock` | structural |
| RDPG-SOURCEGEN-003(3) | `GenerationTests.TheHeaderNamesTheGrammarFileWithoutItsDirectory` | structural |
| RDPG-SOURCEGEN-004(1) | `FixtureGrammarTests.TheGeneratedCodeNeedsNoConsumerUsingsAndCompilesCleanly`, `GenerationTests.ALexerAndParserNamedLikeTheRuntimesClassesCompileAndRun`, `GenerationTests.AParserNeedsNoLexerAndALexerNeedsNoParser`, `GenerationTests.EachTargetGetsOneFileNamedForIt`, `GenerationTests.TheExampleBuiltByMSBuildParses` | structural |
| RDPG-SOURCEGEN-004(2) | `DiagnosticTests.AGrammarErrorIsReportedAtItsSpanInTheGrammarFile`, `DiagnosticTests.ATargetMustBeTopLevelNonGenericAndNonStatic`, `DiagnosticTests.ATargetThatIsNotAPartialClassIsAnError`, `DiagnosticTests.LeftRecursionStopsBeforeAnythingIsGenerated` | structural |
| RDPG-SOURCEGEN-004(3) | `DiagnosticTests.AProjectWithTwoGrammarsIsAnErrorNamingThemInOrder`, `GenerationTests.TheOrderOfTreesAndFilesDoesNotChangeTheOutput` | structural |
| RDPG-SOURCEGEN-005(1) | `DiagnosticTests.AGrammarErrorIsReportedAtItsSpanInTheGrammarFile`, `DiagnosticTests.AGrammarWarningIsAWarning` | structural |
| RDPG-SOURCEGEN-005(2) | `DiagnosticTests.AnExceptionFromRdpgIsAnErrorNotAThrow`, `DiagnosticTests.NoPrefixOfAGrammarMakesRdpgFail` | structural |
| RDPG-SOURCEGEN-006(1) | `IncrementalTests.AGrammarEditRebuildsOnce`, `IncrementalTests.AnEditThatLeavesGrammarAndTargetsAloneRebuildsNothing` | structural |
| RDPG-SOURCEGEN-006(2) | `IncrementalTests.CachedValuesHoldNoRoslynObjects` | structural |
| RDPG-SOURCEGEN-007 | `DiagnosticTests.AProjectBelowCSharp12IsAnErrorOnEachTarget`, `DiagnosticTests.CSharp12IsEnough` | structural |
| RDPG-SOURCEGEN-008(1) | `ArchitectureTests.ThePipelineAndTheRuntimeReferenceNoRoslynAssembly` | structural |
| RDPG-SOURCEGEN-008(2) | `FrameworkHostTests.TheGeneratorOnDotNetFrameworkWritesTheCheckedInFiles` | structural |
