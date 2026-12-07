# Contributor Guide

## Prerequisites
- .NET SDK 10.x
- Repository cloned with solution root at `Rdpg.sln`

Check SDK:

```bash
dotnet --info
```

## Build and Test Baseline
From repo root:

```bash
dotnet restore
dotnet build --no-restore
dotnet test Rdpg.sln --nologo
```

## Local Generation Smoke Checks
`examples/tiny-language` gets its lexer and parser from an ordinary build,
with `Rdpg.SourceGenerator` as an analyzer reference. It writes a copy of the
generated source under `obj/`, named `TinyLanguage.Parser.Rdpg.g.cs` and
`TinyLanguage.Lexer.Rdpg.g.cs`.

```bash
dotnet run --project examples/tiny-language -- "let x = 1 + 2 * 3; print -x;"
```

`Rdpg.SourceGenerator.Tests` runs the generator over every fixture grammar
(`FixtureGrammarTests`) and compiles the result with no usings of its own.

## Snapshot Update Workflow
Snapshot mode is controlled by environment variable `RDPG_UPDATE_SNAPSHOTS`.

Update snapshots:

```bash
dotnet test Rdpg.Core.Tests/Rdpg.Core.Tests.csproj -e RDPG_UPDATE_SNAPSHOTS=1 --nologo
```

Then validate in normal mode:

```bash
dotnet test Rdpg.Core.Tests/Rdpg.Core.Tests.csproj --nologo
```

Notes:

- `SnapshotUpdateTests` writes golden snapshots when `RDPG_UPDATE_SNAPSHOTS=1`.
- `SnapshotGuardFact` / `SnapshotGuardTheory` skip regular snapshot checks during update mode.
- Commit only intentional snapshot diffs.

## Golden/Parity Expectations
`Rdpg.Core.Tests` validates:

- Parser DSL snapshots (`Rdpg.Core.Tests/Snapshots/*.dsl*`)
- Dispatch and token-set snapshot fragments
- Generated C# output (`Rdpg.Core.Tests/Snapshots/Generation/*.golden`)
- Freshness of the parsers and lexer checked in under `Rdpg.Runtime.Tests/Generated`
  (`GeneratedFixtureFreshnessTests`)
- The Unicode data Rdpg carries (`Rdpg.Planning/Lexing/*.Data.g.cs`): the general
  category of each code unit for `@unicode` (`UnicodeCategoryDataTests`), and the
  ID_Start and ID_Continue ranges for `@property` (`UnicodePropertyDataTests`), both from
  the running .NET's `CharUnicodeInfo`. A newer .NET whose data differs fails them until
  the update command above rewrites the files (RDPG-LEX-003).

The snapshot and parity tests verify emitted text contracts. `Rdpg.Runtime.Tests`
compiles the checked-in fixture parsers and lexer against `Rdpg.Runtime` and
executes them. After an emitter change, regenerate them with the snapshot update
command above; the freshness tests fail until they are current.

## Architecture Guardrails
`ArchitectureTests` in Rdpg.Core.Tests reads the built assemblies: the
pipeline and the runtime reference no Roslyn assembly (RDPG-SOURCEGEN-008),
and the emitter references only `Rdpg.Core` and never the interner
(RDPG-CONTRACT-001(3)).

## Hosts
The pipeline and the generator run under .NET Framework as well as .NET, and
the runtime has a `netstandard2.0` build. `Rdpg.Framework.Tests` (net48,
Windows) runs the generator on .NET Framework Roslyn over every fixture
grammar, in several cultures, and requires the checked-in fixture parsers; it
then runs those parsers against the runtime's `netstandard2.0` build.
On Windows, also build `examples/tiny-language` with Visual Studio's MSBuild,
as the IDE's Build command does.

## Packages and releases
CI (`.github/workflows/ci.yml`) tests on Linux and Windows, packs
`Rdpg.Runtime` and `Rdpg.SourceGenerator`, and builds the tiny-language
example from the packages alone (`eng/package-smoke.sh`). Every build keeps
its packages as an artifact. Untagged builds use `<VersionPrefix>-ci.<run>`;
a `vX.Y.Z` tag gives the packages version `X.Y.Z`.

To release, raise `VersionPrefix` in `Directory.Build.props` if needed and push
a tag `vX.Y.Z`: CI publishes X.Y.Z to nuget.org from the `nuget` environment
by trusted publishing (a nuget.org policy for this repository and `ci.yml`;
the environment's `NUGET_USER` secret names the nuget.org account).

## Pre-PR Checklist
1. Run restore/build/test baseline.
2. Run target-specific generation smoke check(s) for modified behavior.
3. Update snapshots only when behavior change is intentional.
4. Update docs when changing generator/language/planning/emission behavior.
5. Ensure no stale architecture terminology is introduced.
6. Verify `.github/workflows` assumptions still match local contributor instructions.
