# Rdpg

[NuGet: Rdpg.SourceGenerator](https://www.nuget.org/packages/Rdpg.SourceGenerator) · [NuGet: Rdpg.Runtime](https://www.nuget.org/packages/Rdpg.Runtime) · [Release notes](https://github.com/robert-odonnell/rill-rdpg/releases) · [License: MIT](LICENSE)

Rdpg is a deterministic lexer and parser generator for C#, run as a Roslyn
incremental source generator. It supports LL parsing, Pratt expressions,
contextual tokens, bounded speculation, recovery and token splitting.

## Using it

Declare the classes you want, mark them, and add your grammar to the project:

```csharp
using Rdpg.Runtime;

namespace Acme.Compiler;

[RdpgLexer]
public sealed partial class Lexer
{
}

[RdpgParser]
public sealed partial class Parser
{
}
```

```xml
<ItemGroup>
  <PackageReference Include="Rdpg.SourceGenerator" Version="2.0.1" />
  <AdditionalFiles Include="Grammar.ebnf" />
</ItemGroup>
```

`Rdpg.SourceGenerator` brings `Rdpg.Runtime`, which the generated code compiles
against. From source, reference the two projects instead:

```xml
<ItemGroup>
  <ProjectReference Include="..\rdpg\Rdpg.Runtime\Rdpg.Runtime.csproj" />
  <ProjectReference Include="..\rdpg\Rdpg.SourceGenerator\Rdpg.SourceGenerator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <AdditionalFiles Include="Grammar.ebnf" />
</ItemGroup>
```

A normal build adds one `{Namespace}.{Name}.Rdpg.g.cs` file to the
compilation for each marked class, with the namespace omitted for a class in
the global namespace. It generates the lexer from the grammar's `@lexer` block,
the parser from its rules, and the `TokenKind` and `NodeKind` enums beside the
parser. The enums use the accessibility of their declaring class. Because the
lexer comes from the grammar's own token declarations and
every generated lexer and parser shares `Rdpg.Runtime`, a token's spelling and
each parser primitive exist in one place, and a fix to either reaches every
language at once. Then:

```csharp
var lexer = new Lexer(source.AsMemory());
var parser = new Parser(lexer.Tokenize(), sink);
parser.Parse();          // parses the grammar's @start rule
```

`Parse_Program()` and its siblings parse individual reachable productions,
including operator entries. Rules Rdpg synthesizes are private. `Parse()` is emitted
when the grammar declares a `@start` rule.

The generated code is C# 12, so a project on an older `LangVersion` (.NET
Framework projects default to 7.3) gets `RDPG107` until it sets one.
`Rdpg.Runtime` builds for `net10.0` and `netstandard2.0`.

The parser reports what it recognises to your `IParseSink` as events (nodes
opening and closing, tokens, skipped and missing input, problems); you build
whatever tree you want from them. Recovery is the parser's: the sink only
listens.

A mistake in the grammar is a build error located in the `.ebnf` file
(`RDPG001`). A mistake in the setup (no grammar, two grammars, a class that
is not `partial`, too old a `LangVersion`) is an error on the class
(`RDPG100` to `RDPG107`). Grammar warnings use `RDPG002`. Set
`EmitCompilerGeneratedFiles` to keep a copy of the generated C# under `obj/`.

`examples/tiny-language` is the smallest complete use:

```bash
dotnet run --project examples/tiny-language -- "let x = 1 + 2 * 3; print -x;"
```

## Repository layout

- `Rdpg.Core/`: the grammar language's AST, parser and diagnostics, and the
  neutral emit model.
- `Rdpg.Planning/`: lowering, analysis (FIRST/FOLLOW, LL(k), Pratt, guards,
  splits), planning, lexer construction, and the emit program.
- `Rdpg.Emit.CSharp/`: renders the emit program as C# partial classes.
- `Rdpg.SourceGenerator/`: the Roslyn incremental generator, an adapter from
  attributed classes and `.ebnf` files to the three projects above.
- `Rdpg.Runtime/`: the library every generated lexer and parser compiles
  against: the token buffer, split views, guard cursors, recovery, the parse
  events a host receives through `IParseSink`, and the table-driven `Lexer`.
- `examples/tiny-language/`: a whole project built with the generator.
- `Rdpg.Core.Tests/`, `Rdpg.Runtime.Tests/`, `Rdpg.SourceGenerator.Tests/`:
  pipeline and snapshot tests, parsers generated from the fixture grammars
  and executed against the runtime, and the generator driven through Roslyn.
- `Rdpg.Framework.Tests/`: the generator and the generated parsers on .NET
  Framework 4.8 (Windows only).
- `Rdpg.Index/`: writes a JSON index of a repository's grammars (rules, tokens, splits, references);
  `Rdpg.Index.Tests/` tests it.
- `tools/RdpgParserInspector/`: runs a grammar over sources and records how it parsed them;
  `tools/RdpgParserInspector.Tests/` tests it.
  The compiler's checks of its TypeScript grammar use it (the compiler's
  `TypeScriptGrammarCheck` and `TsParse` tools).
- `docs/`: operational and contributor documentation.

The pipeline projects target `netstandard2.0`, because some Roslyn hosts run
on .NET Framework; `Shared/Polyfills.cs` supplies the newer .NET members they
use. `Rdpg.Runtime` targets `net10.0` and `netstandard2.0`, and takes the same
polyfills in its `netstandard2.0` build. `Rdpg.Framework.Tests` targets
`net48`; everything else targets `net10.0`.

Rdpg runs inside whichever Roslyn host builds the project, on .NET Framework or
a current .NET. Generated source depends on the grammar text, its file name,
and the target names and accessibility. Rdpg carries its own Unicode character
data and writes numbers in the invariant culture.

## Documentation map

- `docs/index.html`: operational documentation hub.
- `docs/architecture.html`: stage boundaries and pass ordering.
- `docs/grammar-graph.html`: the GrammarGraph projection used by tooling.
- `docs/contributor-guide.html`: build, test and snapshot workflows.
- `docs/documentation-policy.html`: documentation maintenance policy.
- `spec/30-parser-generation/README.html`: the governing specification. The
  source generator is `07-source-generator.html` (RDPG-SOURCEGEN).

## Development workflow

```bash
dotnet test Rdpg.sln --nologo
```

Snapshot update mode rewrites the golden files and the generated parsers and
lexer checked in under `Rdpg.Runtime.Tests/Generated`:

```bash
dotnet test Rdpg.Core.Tests/Rdpg.Core.Tests.csproj -e RDPG_UPDATE_SNAPSHOTS=1 --nologo
```

`Rdpg.Framework.Tests` targets .NET Framework 4.8 and runs on Windows only:
it runs the generator on .NET Framework Roslyn and the generated parsers on
the runtime's `netstandard2.0` build.

## License

MIT. See [LICENSE](LICENSE).
