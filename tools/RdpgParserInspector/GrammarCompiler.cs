using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Rdpg.Core.Diag;
using Rdpg.Core.Emit;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Emit.CSharp;
using Rdpg.Planning.Emit;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.Graph;
using Rdpg.Planning.Helpers;
using Rdpg.Planning.Lexing;
using Rdpg.Planning.Plan;
using Rdpg.Runtime;

namespace RdpgParserInspector;

public sealed class GrammarCompiler : IDisposable
{
    readonly AssemblyLoadContext context = new("rdpg-inspected-grammar", isCollectible: true);
    public required object Metadata { get; init; }
    public required Dictionary<int, string> Rules { get; init; }
    public required Dictionary<int, string> Tokens { get; init; }
    public IReadOnlyList<string> LexerCodes { get; init; } = [];
    public required Dictionary<int, int> ProductionCounts { get; init; }
    public void Dispose() => context.Unload();

    // This file is trusted host code, supplied explicitly by the caller. The
    // grammar never chooses a source file or a path from which to load one.
    private static CSharpPartialType LexerTarget(SyntaxTree tree)
    {
        var classes = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                c.Parent is BaseNamespaceDeclarationSyntax or CompilationUnitSyntax).ToArray();
        if (classes is not [{ TypeParameterList: null } lexer])
            throw new ArgumentException("The lexer adapter must declare one top-level, non-generic partial class.");
        var ns = string.Join(".", lexer.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
        return new CSharpPartialType(ns.Length == 0 ? null : ns, lexer.Identifier.Text, lexer.Modifiers.Any(SyntaxKind.PublicKeyword));
    }

    public static GrammarCompiler Build(string path, bool inspection = true, string? lexerPartial = null)
    {
        var source = File.ReadAllText(path);
        var interner = new StringInterner();
        var diags = new DiagSink(throwOnLimit: false);
        var memory = source.AsMemory();
        var ast = new Rdpg.Core.Parsing.Parser(new TokenStream(new Rdpg.Core.Parsing.Lexer(memory, interner), diags), memory, diags, interner).Parse();
        var model = new GrammarPipeline(interner, diags).Lower(ast);
        var analysis = new AnalysisPipeline(interner, diags).Analyze(model);
        var lexer = new LexerBuilder(interner, diags).Build(ast, model);
        Check();
        if (lexer is null) throw new InvalidOperationException("The first inspector requires a grammar with an @lexer block.");
        var plan = new PlanBuilder(model, analysis, interner, diags).Build();
        Check();
        var program = new EmitParserProgramBuilder(plan, interner, lexer).Build();
        // Read metadata AFTER planning and guard compaction, from the same model
        // and emit program that produce the compiled parser below.
        var graph = GrammarGraphBuilder.Build(model, interner);
        var names = program.OfType<EmitNameTable>().Single();
        var duplicateNames = names.Rules.GroupBy(x => x.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var rules = names.Rules.ToDictionary(x => x.Id, x => duplicateNames.Contains(x.Name) ? $"{x.Name}#{x.Id}" : x.Name);
        var tokens = graph.Tokens.ToDictionary(x => x.TokenId.Value, x => x.KindName);
        var bnf = model.BnfRules.ToDictionary(x => x.Rule.Value);
        var policy = model.RulePolicies.ToDictionary(x => x.Rule.Value);
        var decisions = program.OfType<EmitDecisionsTable>().Single();
        var guards = program.OfType<EmitGuardsTable>().Single();
        int[] Set(BitSet set, int count) => Enumerable.Range(0, count).Where(i => i / 64 < set.Words.Length && set.Contains(i)).ToArray();
        object Span(Rdpg.Core.Text.SourceSpan span) => new { start = span.Start, end = span.Start + span.Length };
        var metadata = new
        {
            name = Path.GetFileName(path),
            source,
            offsetEncoding = "utf-16",
            identityScope = "capture",
            tokens = graph.Tokens.Select(t => new { id = t.TokenId.Value, name = t.KindName, spelling = t.KeyText, span = Span(t.Span) }),
            rules = graph.Rules.Select(r =>
            {
                var id = r.RuleId.Value;
                policy.TryGetValue(id, out var p);
                bnf.TryGetValue(id, out var b);
                return new
                {
                    id,
                    name = rules[id],
                    span = Span(r.Span),
                    synthetic = names.Rules.Single(x => x.Id == id).Synthetic,
                    nullable = model.Nullable.Contains(id),
                    reachable = model.ReachableRules.Contains(id),
                    first = Set(model.First[id], tokens.Count),
                    follow = Set(model.Follow[id], tokens.Count),
                    follow2 = model.Follow2[id].ToDictionary(x => x.Key, x => Set(x.Value, tokens.Count)),
                    llk = p?.LLk ?? 1,
                    isStart = p?.IsStart ?? false,
                    firstHints = p?.FirstTokens.Select(t => t.Token.Value).ToArray() ?? [],
                    guardedOptional = model.GuardedOptionalRules.Contains(id),
                    prattRule = model.PrattPlans.Any(p => p.TargetRule.Value == id),
                    guard = model.RuleGuardPlans.TryGetValue(id, out var g) ? g : -1,
                    virtualRule = model.VirtualRules.Contains(id),
                    productions = b?.Productions.Select((a, i) => new
                    {
                        id = $"r{id}:a{i}",
                        index = i,
                        span = Span(a.Span),
                        symbols = a.Symbols.Select(s => new { kind = s.Kind.ToString(), id = s.Id, span = Span(s.Span) })
                    }).ToArray()
                };
            }).ToArray(),
            decisions,
            guards,
            guardSpans = model.GuardPlans.Select((g, i) => new { id = i, span = Span(g.Span) }),
            pratt = program.OfType<EmitPrattTable>().Single(),
            splits = program.OfType<EmitSplitPoliciesTable>().Single(),
            softTokens = program.OfType<EmitTokensTable>().Single().SoftTokens,
            recovery = program.OfType<EmitRecoveryTable>().Single(),
            tokenSets = program.OfType<EmitTokenSetsTable>().Single(),
            diagnostics = diags.Items
        };
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var adapter = lexerPartial is null ? null : CSharpSyntaxTree.ParseText(File.ReadAllText(lexerPartial), options, lexerPartial);
        var target = adapter is null ? new CSharpPartialType("Inspector.Generated", "BoundLexer", true) : LexerTarget(adapter);
        var generated = CSharpCodeGenerator.Render(program, new CSharpEmitOptions
        {
            Parser = new(target.Namespace, "BoundParser", true),
            Lexer = target,
            GrammarName = Path.GetFileName(path),
            EmitInspection = inspection
        });
        var host = $$"""
            #nullable enable
            global using System;
            {{(target.Namespace is null ? "" : $"namespace {target.Namespace};")}}
            public sealed partial class BoundParser { }
            {{(adapter is null ? "public sealed partial class BoundLexer { }" : "")}}
            public static class Factory
            {
                public static Rdpg.Runtime.Lexer Lex(System.ReadOnlyMemory<char> text) => new {{target.Name}}(text);
                // `limits` is { work limit (0 keeps the runtime's default, negative is none),
                // 1 to turn the guard memo off }; `stats` receives { the work the parse did,
                // guard answers kept, guards answered from the memo }, also when the parse throws.
                public static void Parse(Rdpg.Runtime.TokenBuffer tokens, Rdpg.Runtime.IParseSink sink, Rdpg.Runtime.IParseObserver? observer, long[] limits, long[] stats)
                {
                    var parser = limits[0] == 0
                        ? new BoundParser(tokens, sink) { Observer = observer, MemoizeGuards = limits[1] == 0 }
                        : new BoundParser(tokens, sink) { Observer = observer, MemoizeGuards = limits[1] == 0, WorkLimit = limits[0] };
                    try { parser.Parse(); }
                    finally { stats[0] = parser.Work; stats[1] = parser.GuardMemoEntries; stats[2] = parser.GuardMemoHits; }
                    if (parser.Position < tokens.Count - 1)
                    {
                        var token = tokens[parser.Position];
                        sink.Problem(new Rdpg.Runtime.ParseProblem(Rdpg.Runtime.ProblemKind.NoAlternative, [tokens.EndOfInput],
                            new Rdpg.Runtime.TokenEvent(parser.Position, -1, token.Kind, token.Kind, token.Start, token.Length, token.NewlineBefore)));
                    }
                }
            }
            """;
        // RDPG_INSPECTOR_DUMP names a directory to keep the generated parser and lexer in.
        if (Environment.GetEnvironmentVariable("RDPG_INSPECTOR_DUMP") is { Length: > 0 } dump)
        {
            Directory.CreateDirectory(dump);
            File.WriteAllText(Path.Combine(dump, "Parser.g.cs"), generated.Parser!);
            File.WriteAllText(Path.Combine(dump, "Lexer.g.cs"), generated.Lexer!);
        }
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(TokenBuffer).Assembly.Location).Distinct().Select(p => MetadataReference.CreateFromFile(p));
        var sources = new[] { generated.Parser!, generated.Lexer!, host }.Select(s => CSharpSyntaxTree.ParseText(s, options));
        if (adapter is not null) sources = sources.Append(adapter);
        var compilation = CSharpCompilation.Create("RdpgInspected_" + Guid.NewGuid().ToString("N"),
            sources, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var dll = new MemoryStream();
        var emitted = compilation.Emit(dll);
        if (!emitted.Success) throw new InvalidOperationException(string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        dll.Position = 0;
        var result = new GrammarCompiler
        {
            Metadata = metadata,
            Rules = rules,
            Tokens = tokens,
            LexerCodes = lexer.ErrorCodes,
            ProductionCounts = bnf.Where(x => !model.PrattPlans.Any(p => p.TargetRule.Value == x.Key)).ToDictionary(x => x.Key, x => x.Value.Productions.Count)
        };
        var factoryName = target.Namespace is null ? "Factory" : $"{target.Namespace}.Factory";
        var factory = result.context.LoadFromStream(dll).GetType(factoryName, throwOnError: true)!;
        result.lex = factory.GetMethod("Lex")!.CreateDelegate<Func<ReadOnlyMemory<char>, Rdpg.Runtime.Lexer>>();
        result.parse = factory.GetMethod("Parse")!.CreateDelegate<Action<TokenBuffer, IParseSink, IParseObserver?, long[], long[]>>();
        return result;
        void Check() { if (diags.Items.Any(d => d.Severity == DiagSeverity.Error)) throw new InvalidOperationException(string.Join("\n", diags.Items.Select(d => $"{d.Code}: {d.Message}"))); }
    }
    Func<ReadOnlyMemory<char>, Rdpg.Runtime.Lexer>? lex;
    Action<TokenBuffer, IParseSink, IParseObserver?, long[], long[]>? parse;
    public Rdpg.Runtime.Lexer CreateLexer(string source) => lex!(source.AsMemory());
    public void ParseTokens(TokenBuffer tokens, IParseSink sink, IParseObserver? observer, long[] limits, long[] stats) => parse!(tokens, sink, observer, limits, stats);
}
