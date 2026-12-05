# Rdpg operational documentation

This documentation set supports contributors and users of the checked-in Rdpg
implementation. It does not define the Rdpg grammar language or generated
parser semantics.

The sole semantic destination is the
[Parser Generation specification](../spec/30-parser-generation/README.md).
That part is currently `DRAFT`; its absent chapters have no authority.

## Guides

- [`../README.md`](../README.md): project entry point and quick start.
- [`contributor-guide.md`](contributor-guide.md): build, test, snapshot, and
  generated-artifact workflow.
- [`documentation-policy.md`](documentation-policy.md): maintenance rules.

## Implementation notes

- [`architecture.md`](architecture.md): current pipeline components and pass
  ordering.
- [`grammar-graph.md`](grammar-graph.md): the read-only `GrammarGraph`
  projection used by tooling.

Implementation notes describe the repository so it can be maintained. A
semantic change first updates an owning draft chapter under
`spec/30-parser-generation`; implementation and operational documentation then
follow that accepted direction.
