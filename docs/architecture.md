# Architecture Overview

This document describes the current Rdpg architecture from grammar source text to generated parser output.

## Pipeline Overview
`Rdpg.SourceGenerator` runs the flow inside a Roslyn build
(`Pipeline/GrammarBuild.cs` for steps 1 to 6, `Pipeline/Renderer.cs` for steps
7 and 8). The pipeline projects target `netstandard2.0` and know nothing of Roslyn:


1. Parse source grammar (`Rdpg.Core.Parsing`)
   - `Lexer` tokenizes source text.
   - `TokenStream` provides lookahead/marking over lexer tokens.
   - `Parser` produces `AstGrammar`.
2. Lower AST into grammar program (`Rdpg.Planning.Grammar.GrammarPipeline`)
   - Produces `GrammarModel` with symbols, LL BNF, Pratt structures, split declarations, and guards.
3. Analyze grammar program (`Rdpg.Planning.Grammar.AnalysisPipeline`)
   - Computes LL sets, recovery sets, reachability, split policies (including
     exact virtual-part widths), guard optimization, repetition
     separator/trailing-separator lookahead, and validation diagnostics.
   - Ignores the `@lexer` block, which does not change the parser.
4. Build the lexer, when the grammar has a `@lexer` block (`Rdpg.Planning.Lexing.LexerBuilder`)
   - Resolves classes, fragments, token sets, modes, spellings, and keywords against `@tokens`, and reports lexer diagnostics.
   - Partitions the code units into classes, builds a Thompson NFA per mode and phase (a difference `A - B` becomes a product automaton), determinizes and minimizes it, and lays every mode's automata into one transition table (`EmitLexer`).
5. Build executable plan (`Rdpg.Planning.Plan.PlanBuilder`)
   - Hydrates captured analysis facts into grammar model via `AnalysisResult.HydrateAnalyzedFactsInto(...)`.
   - Produces `ParserPlan`.
6. Build emit program sections (`Rdpg.Planning.Emit.EmitParserProgramBuilder`)
   - Converts `ParserPlan` into an ordered sequence of emit sections.
   - Runs `EmitProgramContractValidator` on the parser sections, then appends the lexer's `EmitLexer` section when present.
7. Build the parser DSL view (`Rdpg.Core.Emit`)
   - `ParserDslProgram.Build` groups the emit sections into the view the renderer and the DSL snapshots read.
8. Render C# source (`Rdpg.Emit.CSharp`)
   - `ParserDslRenderer` shapes parser control flow, including the Pratt algorithm; `CSharpDialect` supplies the C# syntax and names.
   - `CSharpCodeGenerator.Render` returns one file for each requested partial class, in the namespaces and with the accessibility of the classes the consumer declared.
   - `CSharpDialect.Lexer.cs` renders the lexer's error enum and class.
9. Run: a generated lexer derives from `Rdpg.Runtime.Lexer` and turns text into
   a `TokenBuffer`; a generated parser derives from
   `Rdpg.Runtime.Parser<TToken, TNode>`, reads the buffer, and reports the parse
   to an `IParseSink`.

## Pass Ordering

### GrammarPipeline Pass Order
Defined in `Rdpg.Planning/Grammar/GrammarPipeline.cs` and `Rdpg.Planning/Grammar/GrammarPasses.cs`:

1. `SymbolCollectionPass`
2. `LLBlockLoweringPass`
3. `PrattLoweringPass`
4. `OPLocalRuleLoweringPass`

### AnalysisPipeline Pass Order
Defined in `Rdpg.Planning/Grammar/AnalysisPipeline.cs`:

1. `SplitPolicyAnalysisPass`
2. `LLSetComputationPass`
3. `RecoveryTokenSetPass`
4. `ReachabilityPass`
5. `GuardOptimizationPass`
6. `GrammarValidationPass`
7. `ConflictPlanner.BuildDecisionPlans()` (diagnostics-only analysis step)

### Plan Pre-Shaping Order
Defined in `Rdpg.Planning/Plan/PlanBuilder.cs`:

1. `analysisResult.HydrateAnalyzedFactsInto(grammarProgram)`
2. `ConflictPlanner.BuildDecisionPlans()` (non-diagnostic executable shaping)
3. `RecoveryPlanner.BuildRecoveryEmissionSets()`
4. `GuardCompactor.Optimize()`
5. `GuardDispatchPlanner.Compute()`
6. Plan assembly (`PlanInitializer`, `PlanFunctionBuilder`, `PlanPrattBuilder`, `PlanProgramFinalizer`)
7. `PlanDispatchCaseValidator.Validate(program)`

## Data Contracts
Stage chain:

`AstGrammar -> GrammarModel -> AnalysisResult -> ParserPlan -> EmitParserProgram -> ParserDslProgram`

### AST -> GrammarModel
- AST types live in `Rdpg.Core.Ast`.
- Grammar model is assembled by lowering passes and stored in `Rdpg.Planning.Grammar.GrammarModel`.

### GrammarModel -> AnalysisResult
- Analysis computes derived sets/policies and captures them in `AnalysisResult`.
- The source generator passes the same model and its `AnalysisResult` to planning, which applies the snapshot with `HydrateAnalyzedFactsInto`.

### GrammarModel + AnalysisResult -> ParserPlan
- `PlanBuilder` lowers structural/semantic facts into executable parser operations and runtime tables.
- Split mappings carry their mode, composite token, ordered parts, and exact
  part widths into `ParserPlan` for emission/runtime integration.
- Recoverable repetitions carry body/exit lookahead, the repeated production's
  recovery call, and the progress-check contract into the structured loop plan.

### ParserPlan -> EmitParserProgram
- `EmitParserProgramBuilder` converts plan structures to neutral emit sections.
- `EmitProgramContractValidator` enforces emit-table and instruction reference integrity before returning `EmitParserProgram`.

### EmitParserProgram -> ParserDslProgram -> C# Text
- `ParserDslProgram.Build` produces the view.
- `ParserDslRenderer` owns parser control-flow shaping (including Pratt algorithm structure).
- `CSharpDialect` is responsible for C# syntax and naming, not semantic recomputation.

## Diagnostics Gating
A shared `DiagSink` collects grammar diagnostics from parsing through planning.

Gate in `GrammarBuild`:

- Diagnostics become Roslyn diagnostics located in the grammar file
  (`RDPG001` errors, `RDPG002` warnings).
- Errors from parsing, lowering, analysis, or lexer construction prevent planning and generation.
- Errors from `PlanBuilder` prevent emit program assembly and rendering.

The grammar lexer's errors (`LEX`, reported through the `TokenStream` given
the sink), parser recovery diagnostics (`PARSE`) and planning/validation
diagnostics share this sink.
