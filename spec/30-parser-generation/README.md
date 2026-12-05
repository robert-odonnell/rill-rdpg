---
id: RDPG-INDEX
title: Parser generation specification
part: parser-generation
authority: NORMATIVE
version: 0.1
conformance: NOT-REQUIRED
replaces: null
depends-on:
  - DOC-AUTHORITY
---

# Parser generation specification

This part owns the Rdpg grammar language and the contract by which a grammar
becomes a deterministic generated parser. It does not own Rill source
semantics.

## Chapters

| No. | Chapter | Current authority | Scope |
|---:|---|---|---|
| 01 | [Grammar language](01-grammar-language.md) | NORMATIVE | meta-language lexing, references, blocks, attributes, guards, and syntax |
| 02 | [Analysis and planning](02-analysis-and-planning.md) | NORMATIVE | pipeline, LL lowering, FIRST/FOLLOW, Pratt, guards, splitting, and plans |
| 03 | [Recovery and parser execution](03-recovery-and-parser-execution.md) | APPROVED | recovery sets, checkpoints, progress, nesting, and parser control flow |
| 04 | [Generated-parser contract](04-generated-parser-contract.md) | NORMATIVE | host contract, emitted tables, events, referential integrity, and the C# target |
| 05 | [Conformance](05-conformance.md) | NORMATIVE | structural, generated-runtime, parity, freshness, and Rill integration evidence |
| 06 | [Lexer generation](06-lexer-generation.md) | APPROVED | the `@lexer` block, generation checks, lexer tables, and the runtime lexer |
| 07 | [The Roslyn source generator](07-source-generator.md) | APPROVED | the `[RdpgParser]`/`[RdpgLexer]` bootstrap, grammar association, generated files, and Roslyn diagnostics |

An unlinked row is a planned chapter and has no authority.

Chapter metadata determines authority. Grammar-source files and generated
parsers are conformance artifacts; they do not override these contracts.
Operational commands remain under `docs/`.

## Pipeline

```mermaid
flowchart LR
    Grammar["Grammar source"]
    Parse["Grammar parse"]
    Model["Grammar model"]
    Analysis["Analysis facts"]
    Plan["Parser plan"]
    Emit["Neutral emit model"]
    Backend["Generated parser"]

    Grammar --> Parse --> Model --> Analysis --> Plan --> Emit --> Backend
```
