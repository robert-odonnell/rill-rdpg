using Microsoft.CodeAnalysis;

namespace Rdpg.SourceGenerator.Model;

internal enum TargetKind : byte
{
    Parser,
    Lexer,
}

// A class carrying [RdpgParser] or [RdpgLexer], as values. `Problem` is why
// it cannot be completed (RDPG-SOURCEGEN-002), or null.
internal sealed record Target(
    TargetKind Kind,
    string TypeKey,
    string? Namespace,
    string Name,
    bool IsPublic,
    TargetProblem? Problem);

// RDPG100 for NotPartialClass; RDPG103, with Detail saying why, otherwise.
internal sealed record TargetProblem(DiagnosticDescriptor Descriptor, string Detail);

// A grammar file: its path, and its text, or null when it cannot be read.
internal sealed record GrammarText(string Path, string? Text);

// What the generator completes: the parser, the lexer, or both.
internal sealed record GenerationRequest(Target? Parser, Target? Lexer);

// The grammar to build and the classes to complete, as the association of
// targets and grammar files decides them (RDPG-SOURCEGEN-001 to 003).
// Grammar is set whenever the project has a target and one grammar, so a
// misdeclared class still gets its grammar's diagnostics; Request is null
// when any bootstrap diagnostic was reported.
internal sealed record Association(
    GrammarText? Grammar,
    GenerationRequest? Request,
    EquatableArray<PendingDiagnostic> Diagnostics);

// A bootstrap diagnostic before it has a position: the target it is about,
// by key. Positions come from the declaration locations, which only the
// diagnostics output reads (RDPG-SOURCEGEN-006(2)).
internal sealed record PendingDiagnostic(DiagnosticDescriptor Descriptor, string TypeKey, EquatableArray<string> MessageArgs);

internal sealed record LocatedDiagnostic(DiagnosticDescriptor Descriptor, LocationInfo? Location, EquatableArray<string> MessageArgs)
{
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Location?.ToLocation() ?? Microsoft.CodeAnalysis.Location.None, [.. MessageArgs]);
}

internal sealed record TargetLocation(string TypeKey, LocationInfo Location);

internal sealed record GeneratedSource(string HintName, string Text);

// What the render stage produced: the sources, or the diagnostics that
// stopped them.
internal sealed record RenderResult(
    EquatableArray<GeneratedSource> Sources,
    EquatableArray<PendingDiagnostic> Diagnostics,
    EquatableArray<LocatedDiagnostic> Failures)
{
    public static readonly RenderResult Nothing = new(EquatableArray<GeneratedSource>.Empty, EquatableArray<PendingDiagnostic>.Empty, EquatableArray<LocatedDiagnostic>.Empty);
}
