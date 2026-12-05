namespace Rdpg.Index;

// These records are a deliberate duplicate of Rill.Steward.Api.Features.CodeIndex.Contracts',
// Rill.Steward.CodeIndexer.DumpModels' and Rill.Steward.CppIndexer.DumpModels' dump-side records.
// The JSON shape is the contract between this indexer and the Api's ingest - field order/types
// must stay identical across all four.

public sealed record DeclaredRuleLink(string RuleKey, string Kind);

public sealed record SymbolDump(
    string SymbolKey,
    string Kind,
    string Name,
    string QualifiedName,
    string Signature,
    int StartLine,
    int EndLine,
    string SourceHash,
    string DocSummary,
    bool IsTest,
    IReadOnlyList<DeclaredRuleLink> DeclaredRules);

public sealed record EdgeDump(string SourceKey, string TargetKey, string Kind);

public sealed record FileDump(
    string Path,
    string ContentHash,
    IReadOnlyList<SymbolDump> Symbols,
    IReadOnlyList<EdgeDump> Edges,
    IReadOnlyList<string> Warnings);

public sealed record IndexDump(
    string Repository,
    string Root,
    string Commit,
    IReadOnlyList<FileDump> Files,
    IReadOnlyList<string> Warnings);
