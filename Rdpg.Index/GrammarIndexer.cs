using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;

namespace Rdpg.Index;

/// <summary>
/// Thrown when a grammar produces error-severity diagnostics. Indexing refuses to continue rather
/// than degrading: ingest treats a file that is absent from a dump - or present with zero symbols -
/// as deleted, moving every rule link pinned to it to `stale`, a state only a manual
/// review_rule_link clears. Degrading on a broken grammar would therefore permanently stale every
/// curated grammar link over a transient syntax error.
/// </summary>
public sealed class GrammarParseException(string message) : Exception(message);

public static class GrammarIndexer
{
    /// <summary>
    /// The emitted <c>Root</c> is the absolute path with forward slashes, matching what the Roslyn
    /// and libclang indexers emit (<c>Path.GetFullPath(root).Replace('\\', '/')</c>). This is part
    /// of the dump contract, not cosmetics: a repository running several indexers has their dumps
    /// merged, and the merge refuses to proceed when they disagree on the root - so a differently
    /// normalized root here would fail every multi-indexer refresh.
    /// </summary>
    public static IndexDump IndexRepository(string repository, string root)
    {
        var fullRoot = Path.GetFullPath(root);
        var files = new List<FileDump>();
        foreach (var path in FindGrammars(fullRoot))
            files.Add(IndexFile(repository, fullRoot, path));

        return new IndexDump(
            repository, fullRoot.Replace('\\', '/'), GitCommit.Resolve(fullRoot), files, []);
    }

    public static FileDump IndexFile(string repository, string root, string path)
    {
        var fullRoot = Path.GetFullPath(root);
        var source = File.ReadAllText(path);
        var memory = source.AsMemory();
        var text = new SourceText(source);
        var stem = Path.GetFileNameWithoutExtension(path);

        var interner = new StringInterner();
        var diags = new DiagSink();
        var lexer = new Lexer(memory, interner);
        var tokenStream = new TokenStream(lexer);
        // Not every malformed grammar becomes a diagnostic: some shapes (an unknown top-level
        // block, a sigil with no identifier after it) escape Parse as an unrecovered
        // DiagRecoveryException, and hitting the sink's error limit throws DiagException. Both
        // mean the same thing as an error diagnostic - the grammar cannot be read - so they are
        // normalized to the one exception type this indexer documents.
        AstGrammar grammar;
        try
        {
            grammar = new Parser(tokenStream, memory, diags, interner).Parse();
        }
        catch (Exception ex) when (ex is DiagRecoveryException or DiagException)
        {
            throw new GrammarParseException(
                $"{Path.GetFileName(path)} could not be parsed: {ex.Message}");
        }

        var errors = diags.Items.Where(d => d.Severity == DiagSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            var detail = string.Join(
                "; ",
                errors.Take(10).Select(d => $"{d.Code} at line {text.LineOf(d.Span.Start)}: {d.Message}"));
            throw new GrammarParseException(
                $"{Path.GetFileName(path)} has {errors.Count} error diagnostic(s): {detail}");
        }

        var symbols = GrammarSymbolExtractor.Extract(repository, stem, grammar, text, interner);
        var edges = GrammarEdgeExtractor.Extract(repository, stem, grammar, interner, out var edgeWarnings);

        return new FileDump(
            Path.GetRelativePath(fullRoot, Path.GetFullPath(path)).Replace('\\', '/'),
            ContentHasher.Hash(source),
            symbols,
            edges,
            [
                .. diags.Items
                    .Where(d => d.Severity != DiagSeverity.Error)
                    .Select(d => $"{d.Code} at line {text.LineOf(d.Span.Start)}: {d.Message}"),
                .. edgeWarnings,
            ]);
    }

    internal static IEnumerable<string> FindGrammars(string root) =>
        Directory.Exists(root)
            ? Directory.EnumerateFiles(root, "*.ebnf", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.Ordinal)
            : [];
}
