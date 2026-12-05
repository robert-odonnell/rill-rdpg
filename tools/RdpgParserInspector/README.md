# RDPG parser inspector

Inspect any grammar with an `@lexer` block against a source corpus. The runner
compiles the grammar once, then streams one `rdpg-inspector/v1` JSONL record per
file.

```sh
dotnet run --project tools/RdpgParserInspector -- --grammar my.ebnf --out run.jsonl \
  --pattern '*.src' --root path/to/sources path/to/sources
```

`--pattern` is repeatable; files and directories follow the options. The
inspector exits 0 when every file parsed cleanly, 1 when it recorded findings
(parse failures; findings are data in the output) and 2 when the run failed.
Recovery and trailing unconsumed tokens make a file fail.

`--summary` retains counters and diagnostics without sources or trees, for large
corpora.

The native CLI additionally accepts `--trace-limit N` (default 20,000; zero keeps
only counters) and `--no-observer` for parsing parity. `--work-limit N` replaces the
parser's work limit (RDPG-RECOVERY-020; a negative number removes it) and
`--no-guard-memo` turns the guard memo off (RDPG-RECOVERY-021). Every record carries
`tokenCount`, `work`, `guardMemoEntries` and `guardMemoHits`; a parse the work limit
stopped has a `WorkLimit` diagnostic and a `crash` naming `WorkLimitException`. Directory traversal skips
`.git`, `node_modules`, `bin`, `obj`, `dist`, `build`, generated directories and
symlinked directories. Caller-selected explicit files bypass extension filtering.
`--root` stabilizes identities; duplicate identities and input/output collisions
are rejected.

## Comparing two grammars

Every file record carries `treeHash` and `shapeHash`: digests of the parse as a host reads
it (rule nodes, tokens, skipped and missing elements, each with its parent and span;
synthetic rules left out, their children given to the nearest named rule). `treeHash`
names tokens by kind, `shapeHash` by text. Two grammars parse a source alike when the
hashes agree.

Set `RDPG_INSPECTOR_DUMP` to a directory to keep the generated parser and lexer the
inspector compiled.

## Evidence contract

Metadata comes from the same planned grammar that emits the inspected parser:
grammar/build hashes, tokens, rules, lowered alternatives, source spans,
nullable/FIRST/FOLLOW/FOLLOW₂, hints, decision and guard plans, split and soft-token
policies, recovery sets and Pratt plans. Numeric identities belong to that
grammar hash.

The sink retains token, missing and skipped events, and reparents existing
children for Pratt expressions. Observations record real choices and already
evaluated guards. Trial observations are marked speculative and excluded from
committed alternative counters. Single-production rule entries count as coverage;
optimized epsilon exits and some inlined optionals do not. Pratt placeholder
productions are excluded. Selection may count even when parsing later recovers.

A node's `end` is the end the parser reported or the end of its last child that covers
text, whichever is later. An empty child (an optional that matched nothing, a virtual rule)
and a missing element stand at the token that follows them and do not extend their parent.

Instrumentation is opt-in; ordinary generated text remains byte-identical.
Compaction preserves rule/alternative counts, typed-kind totals, diagnostics,
reference totals and unclassified kinds, while dropping sources and trees.
Typed-node provenance is correlated by source spans only.
