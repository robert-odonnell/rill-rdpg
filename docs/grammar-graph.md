# GrammarGraph Projection

`GrammarModel` holds the facts used to build a `ParserPlan`.

`GrammarGraph` is a read-only projection of that model for analysis/navigation scenarios.

## Implementation relationship
- Planning input: `GrammarModel` and `AnalysisResult`
- Read-only navigation projection: `GrammarGraph`
- Direction: one-way (`GrammarModel -> GrammarGraph`)
- The projection exposes its collections through read-only interfaces.
- The emit program builder reads the parser plan, and the C# backend reads the resulting emit sections.

## Materialization and Caching
Use `GrammarGraphView.GetOrBuild(grammarModel, interner)`.

Behavior:

- First call for a specific `GrammarModel` instance builds the graph.
- Subsequent calls with that model and the same interner return the cached projection. Supplying a different interner for the same model throws `InvalidOperationException`.
- Caching is instance-scoped using `ConditionalWeakTable` (no global retention of model lifetime).

## Projection Scope
Current projected structures include:

- Symbols (tokens, rules, patterns, OP specs)
- BNF rules, productions, and symbols
- Rule policies (`@start`, `@ll`, `@first`, `@recover`)
- Pratt plans/operators/suffixes
- Guard plans and guard expression/atom payloads
- Recovery token/rule sets

## Non-Goals
- `GrammarGraph` is not a replacement IR for planning.
- No reverse synchronization (`GrammarGraph -> GrammarModel`) is supported.
- Backend codegen is not expected to depend on `GrammarGraph`.

## Usage Guidance
Use `GrammarGraph` when you need:

- Analysis-oriented traversal ergonomics
- Debug tooling views
- Structural inspection without mutating planner state

Use `GrammarModel` when you need:

- Any production lowering/planning behavior
- Runtime table computation
- Building the parser plan that feeds emission
