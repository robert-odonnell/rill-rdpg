using Microsoft.CodeAnalysis;

namespace Rdpg.SourceGenerator.Pipeline;

// Every diagnostic the generator reports (RDPG-SOURCEGEN-001 to 005, 007).
internal static class Descriptors
{
    private const string Category = "Rdpg";

    // ---- the grammar (RDPG-SOURCEGEN-005(1)) ----

    public static readonly DiagnosticDescriptor GrammarError = new(
        "RDPG001", "The grammar has an error", "{0}: {1}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor GrammarWarning = new(
        "RDPG002", "The grammar has a warning", "{0}: {1}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    // ---- the targets (RDPG-SOURCEGEN-001 to 003) ----

    public static readonly DiagnosticDescriptor NotPartialClass = Error(
        "RDPG100", "An rdpg target must be a partial class",
        "'{0}' carries [{1}] but is not a partial class; declare it 'partial class {2}'");

    public static readonly DiagnosticDescriptor NoGrammar = Error(
        "RDPG101", "The project has no .ebnf grammar",
        "'{0}' carries [{1}], but no .ebnf file is among the project's AdditionalFiles");

    public static readonly DiagnosticDescriptor SeveralGrammars = Error(
        "RDPG102", "The project has more than one .ebnf grammar",
        "'{0}' carries [{1}], but the project's AdditionalFiles hold {2} .ebnf files ({3}); rdpg generates from exactly one");

    public static readonly DiagnosticDescriptor UnsupportedShape = Error(
        "RDPG103", "An rdpg target must be a top-level, non-generic, non-static class",
        "'{0}' carries [{1}] but is {2}; declare it as a top-level, non-generic, non-static partial class");

    public static readonly DiagnosticDescriptor DuplicateTarget = Error(
        "RDPG104", "A project has one class of each kind",
        "'{0}' carries [{1}], and so does '{2}'; a project has at most one");

    public static readonly DiagnosticDescriptor NoLexerBlock = Error(
        "RDPG105", "The grammar has no @lexer block",
        "'{0}' carries [RdpgLexer], but {1} has no @lexer block to generate a lexer from");

    public static readonly DiagnosticDescriptor ParserAndLexer = Error(
        "RDPG106", "One class cannot be both the parser and the lexer",
        "'{0}' carries both [RdpgParser] and [RdpgLexer]; declare the parser and the lexer as two classes");

    public static readonly DiagnosticDescriptor LanguageVersionTooOld = Error(
        "RDPG107", "rdpg's generated code needs a newer C#",
        "'{0}' carries [{1}], but the project compiles C# {2}; rdpg generates C# {3}. Set <LangVersion> to {3} or later.");

    // ---- defects (RDPG-SOURCEGEN-005(2)) ----

    public static readonly DiagnosticDescriptor InternalFailure = Error(
        "RDPG900", "rdpg failed",
        "rdpg failed on {0}: {1}. This is a defect in rdpg.");

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
