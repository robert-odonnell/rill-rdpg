# GrammarGraph Projection

`GrammarModel` remains the execution model for planning and emission.

`GrammarGraph` is a read-only projection of that model for analysis/navigation scenarios.

## Implementation relationship
- Planning and emission model: `GrammarModel`
- Read-only navigation projection: `GrammarGraph`
- Direction: one-way (`GrammarModel -> GrammarGraph`)
- Mutability: projection is immutable once built
- Planner/emitter usage: planning and backend generation continue to consume `GrammarModel` directly

## Materialization and Caching
Use `GrammarGraphView.GetOrBuild(grammarModel, interner)`.

Behavior:

- First call for a specific `GrammarModel` instance builds the graph.
- Subsequent calls for that same instance return cached projection.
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
- Emission and backend generation inputs
