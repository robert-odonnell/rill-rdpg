# Rdpg documentation maintenance

Each specification chapter declares its authority (DRAFT, APPROVED or
NORMATIVE) and conformance in its front matter. The Rdpg grammar language and
generated-parser semantics are being consolidated under
[`spec/30-parser-generation`](../spec/30-parser-generation/README.md).

Files under `docs/` are operational and contributor documentation. They
describe commands, repository layout, and current implementation details; they
do not independently establish parser-language semantics.

## Required updates

Update operational documentation in the same change when modifying:

- the source generator's bootstrap, diagnostics, or generated file names;
- pipeline stage order or component ownership;
- generation and snapshot workflows;
- contributor build and test commands; or
- checked-in generated-artifact procedures.

Semantic changes to the Rdpg grammar language, analysis, recovery, or generated
parser contract begin as revisions in `spec/30-parser-generation` and follow
the central authority lifecycle.

## Operational verification

Before merging an Rdpg documentation change:

1. run the Rdpg build and test suites;
2. verify examples by building and running them;
3. validate documented generated filenames;
4. confirm links resolve; and
5. confirm every named command and repository path exists.

Use the product name `Rdpg`. Use cross-platform commands and relative paths.
