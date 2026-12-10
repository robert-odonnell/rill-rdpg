using System.Globalization;
using Rdpg.Core.Emit;

namespace Rdpg.Emit.CSharp;

// A consumer-owned partial class that generated code completes: its
// namespace (null for the global namespace), its name, and whether it is
// public. The generated part declares neither accessibility nor `sealed`;
// the consumer's own declaration does (RDPG-CONTRACT-010).
public sealed record CSharpPartialType(string? Namespace, string Name, bool IsPublic);

// What to generate, and the provenance the headers record (RDPG-CONTRACT-010).
public sealed record CSharpEmitOptions
{
    // Opt-in callbacks for corpus inspection. Off preserves ordinary output.
    public bool EmitInspection { get; init; }

    // The parser class; null generates no parser.
    public CSharpPartialType? Parser { get; init; }

    // The lexer class, which the grammar's @lexer block describes; null
    // generates no lexer (RDPG-LEX-016(1)).
    public CSharpPartialType? Lexer { get; init; }

    // The grammar file name the headers record.
    public string? GrammarName { get; init; }
}

// The generated source: one file for the parser's part and one for the
// lexer's, each null when it was not asked for. Each ends in one newline.
public sealed record CSharpGeneratedFiles(string? Parser, string? Lexer);

public static class CSharpCodeGenerator
{
    // The files' text. The renderer formats numbers by interpolation, so it
    // runs under the invariant culture: the host's culture must not change
    // the text (RDPG-CONTRACT-014; ICU's sv-SE, for one, writes a negative
    // number with U+2212).
    public static CSharpGeneratedFiles Render(IEnumerable<EmitSection> program, CSharpEmitOptions options)
    {
        if (options.Parser is null && options.Lexer is null)
        {
            throw new ArgumentException("Nothing to generate: the options name neither a parser nor a lexer.", nameof(options));
        }

        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return new ParserDslRenderer().Render(ParserDslProgram.Build(program), new CSharpDialect(options), options);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
