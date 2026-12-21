using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO.Enumeration;
using RdpgParserInspector;

// One grammar is analysed, emitted and compiled once; files then stream to JSONL.
var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
json.Converters.Add(new JsonStringEnumConverter());
string? grammarPath = null, lexerPartial = null, output = null, corpusRoot = null;
var summary = false;
var patterns = new List<string>();
var paths = new List<string>();
var traceLimit = 20000;
var observe = true;
// 0 keeps the runtime's default work limit; a negative number removes the limit.
var workLimit = 0L;
var guardMemo = true;
try
{
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--grammar": grammarPath = args[++i]; break;
            case "--lexer-partial": lexerPartial = args[++i]; break;
            case "--out": output = args[++i]; break;
            case "--root": corpusRoot = Path.GetFullPath(args[++i]); break;
            case "--summary": summary = true; break;
            case "--pattern": patterns.Add(args[++i]); break;
            case "--trace-limit": traceLimit = int.Parse(args[++i]); break;
            case "--no-observer": observe = false; break;
            case "--work-limit": workLimit = long.Parse(args[++i]); break;
            case "--no-guard-memo": guardMemo = false; break;
            case "--help":
                Console.WriteLine("RdpgParserInspector --grammar grammar.ebnf [--lexer-partial host.cs] --out run.jsonl [--pattern '*.ts'] [--root root] [--summary] [--trace-limit 20000] [--work-limit N] [--no-guard-memo] file-or-directory...");
                Console.WriteLine("--lexer-partial compiles and executes trusted C# in the inspector process. Supply only a trusted lexer partial class implementing @validate.");
                return 0;
            default: if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Unknown option {args[i]}"); paths.Add(args[i]); break;
        }
    }
    if (grammarPath is null || paths.Count == 0 || traceLimit < 0) { Console.Error.WriteLine("Supply --grammar, at least one source path, and a nonnegative trace limit. Use --help."); return 2; }
    var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (var path in paths)
    {
        var full = Path.GetFullPath(path);
        if (File.Exists(full)) files.TryAdd(full, Path.GetFileName(full));
        else if (Directory.Exists(full))
        {
            foreach (var file in EnumerateSources(full))
            {
                var rel = Path.GetRelativePath(full, file).Replace('\\', '/');
                if (rel.Split('/').Any(p => p is ".git" or "node_modules" or "bin" or "obj" or "dist" or "build" or "generated" or "__generated__")) continue;
                if (patterns.Count == 0 || patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, Path.GetFileName(file)))) files.TryAdd(file, Path.GetFileName(full) + "/" + rel);
            }
        }
        else throw new FileNotFoundException("Corpus path not found", full);
    }
    if (files.Count == 0) throw new InvalidOperationException("No source files match.");
    if (corpusRoot is not null) foreach (var file in files.Keys.ToArray()) files[file] = Path.GetRelativePath(corpusRoot, file).Replace('\\', '/');
    if (output is not null && files.ContainsKey(Path.GetFullPath(output))) throw new InvalidOperationException("Output must not overwrite a corpus input.");
    var duplicates = files.Values.GroupBy(p => p).Where(g => g.Count() > 1).ToArray();
    if (duplicates.Length != 0) throw new InvalidOperationException("Duplicate corpus display paths; pass their common parent directory instead: " + string.Join(", ", duplicates.Select(g => g.Key)));
    Console.Error.WriteLine($"Compiling {grammarPath} for {files.Count} sources…");
    using var grammar = GrammarCompiler.Build(grammarPath, observe, lexerPartial);
    using var writer = output is null ? Console.Out : new StreamWriter(Path.GetFullPath(output), false, new UTF8Encoding(false));
    writer.WriteLine(JsonSerializer.Serialize(new
    {
        schema = "rdpg-inspector/v1",
        name = Path.GetFileName(grammarPath) + " corpus",
        parserVersion = "rdpg-inspector/0.1",
        createdAt = DateTimeOffset.UtcNow,
        fileCount = files.Count,
        grammar = grammar.Metadata,
        capabilities = new
        {
            realParser = true,
            grammarAnalysis = true,
            observations = observe,
            traceLimit,
            alternatives = "Observed choices and single-production rule entries; optimized epsilon exits and some inlined expression optionals are not counted.",
            referenceComparison = "Not run",
            elaboration = "Not run"
        }
    }, json));
    var failures = 0;
    foreach (var (path, display) in files)
    {
        var source = File.ReadAllText(path);
        var sink = new InspectionSink(grammar, summary ? 0 : traceLimit);
        var watch = Stopwatch.StartNew();
        var tokens = new List<object>();
        string? crash = null;
        var stats = new long[3];
        var tokenCount = 0;
        // rdpg's existing corpus tool also uses an explicit stack for deep real sources.
        var thread = new Thread(() =>
        {
            try
            {
                var lexer = grammar.CreateLexer(source);
                var buffer = lexer.Tokenize();
                for (var i = 0; i < buffer.Count; i++) tokens.Add(new { index = i, token = buffer[i] });
                foreach (var error in lexer.Errors)
                {
                    sink.Diagnostics.Add(new
                    {
                        severity = "error",
                        code = error.RequiresValidator ? "MissingValidator" : "LexicalError",
                        message = error.RequiresValidator
                            ? $"@validate({grammar.LexerCodes[error.Code - 1]}) requires the language's lexer adapter."
                            : error.ToString(),
                        start = error.Start,
                        length = error.Length
                    });
                }
                tokenCount = buffer.Count;
                grammar.ParseTokens(buffer, sink, observe ? sink : null, [workLimit, guardMemo ? 0 : 1], stats);
            }
            catch (Exception e) { crash = e.GetType().Name + ": " + e.Message; sink.Diagnostics.Add(new { severity = "error", code = "ParserException", message = crash }); }
            finally { sink.CloseIncomplete(source.Length); }
        }, 64 * 1024 * 1024);
        thread.Start(); thread.Join(); watch.Stop();
        var failed = sink.Diagnostics.Count > 0 || sink.MissingCount > 0 || sink.SkippedCount > 0;
        if (failed) failures++;
        writer.WriteLine(JsonSerializer.Serialize(new
        {
            path = display,
            source = summary ? null : source,
            capture = summary ? "summary" : "full",
            parseStatus = failed ? "failed" : "parsed",
            treeHash = TreeHash(sink.Nodes, source, kinds: true),
            shapeHash = TreeHash(sink.Nodes, source, kinds: false),
            durationMs = Math.Round(watch.Elapsed.TotalMilliseconds, 3),
            tokenCount,
            work = stats[0],
            guardMemoEntries = stats[1],
            guardMemoHits = stats[2],
            nodes = summary ? [] : sink.Nodes,
            diagnostics = sink.Diagnostics,
            tokens = summary ? [] : tokens,
            observations = sink.Observations,
            evidence = new
            {
                sink.ObservationCount,
                retainedObservations = sink.Observations.Count,
                traceTruncated = sink.ObservationCount > sink.Observations.Count,
                sink.SkippedCount,
                sink.MissingCount,
                alternativeHits = sink.AlternativeHits,
                guardHits = sink.GuardHits,
                ruleHits = sink.RuleHits,
                nodeCount = sink.Nodes.Count
            },
            crash
        }, json));
        writer.Flush();
        Console.Error.WriteLine($"{(failed ? "FAIL" : "PASS")} {display}: {sink.Nodes.Count} elements, {sink.Diagnostics.Count} diagnostics");
    }
    Console.Error.WriteLine($"{files.Count} files; {files.Count - failures} parsed cleanly; {failures} failures.");
    return failures == 0 ? 0 : 1;
}
catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; }

// A digest of the parse as a host reads it: every rule node, token, skipped and missing
// element in order, each with its parent. Synthetic rules (the `[ ]`, `{ }` and `( )` rdpg
// lowers into rules of their own) are structure rather than vocabulary: they are left out
// and their children belong to the nearest named rule, which is how a host that looks
// through them sees the tree. `kinds` names tokens by kind; otherwise by their text, which
// stays comparable between grammars that classify the same token differently.
static string TreeHash(List<TreeNode> nodes, string source, bool kinds)
{
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    var parents = new Dictionary<string, string?>();
    var synthetic = new HashSet<string>();
    foreach (var node in nodes)
    {
        parents[node.Id] = node.ParentId;
        if (node.Category == "node" && node.Kind.StartsWith("__syn_", StringComparison.Ordinal)) synthetic.Add(node.Id);
    }
    // Elements are numbered as they would be without the synthetic ones.
    var ordinals = new Dictionary<string, int>();
    foreach (var node in nodes)
        if (!synthetic.Contains(node.Id)) ordinals[node.Id] = ordinals.Count;
    foreach (var node in nodes)
    {
        if (synthetic.Contains(node.Id)) continue;
        var ancestor = node.ParentId;
        while (ancestor is not null && synthetic.Contains(ancestor)) ancestor = parents[ancestor];
        var parent = ancestor is null ? -1 : ordinals[ancestor];
        var name = node.Category == "node" || kinds ? node.Kind : source[Math.Min(node.Start, source.Length)..Math.Min(node.End, source.Length)];
        var end = node.Category == "node" ? node.ReportedEnd : node.End;
        hash.AppendData(Encoding.UTF8.GetBytes($"{node.Category}|{name}|{node.Start}|{end}|{parent}\n"));
    }
    return Convert.ToHexString(hash.GetHashAndReset());
}

static IEnumerable<string> EnumerateSources(string root)
{
    var pending = new Stack<string>(); pending.Push(root);
    while (pending.TryPop(out var directory))
    {
        foreach (var file in Directory.EnumerateFiles(directory)) yield return file;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child) is ".git" or "node_modules" or "bin" or "obj" or "dist" or "build" or "generated" or "__generated__") continue;
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
            pending.Push(child);
        }
    }
}
