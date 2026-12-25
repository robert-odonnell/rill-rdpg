using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Rdpg.Core.Diag;
using Rdpg.Core.Emit;
using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Rdpg.Planning.Emit;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Lexing;
using Rdpg.Planning.Plan;
using Rdpg.SourceGenerator.Model;

namespace Rdpg.SourceGenerator.Pipeline;

// The whole rdpg pipeline run over one grammar: parse, lower, analyse, plan,
// the lexer tables, and the neutral emit model (RDPG-SOURCEGEN-006(1)).
//
// It compares equal to another build of the same grammar file with the same
// text, which is all its result depends on, so Roslyn keeps it until the
// grammar changes. It is never compared by what it holds.
internal sealed class GrammarBuild : IEquatable<GrammarBuild>
{
    private GrammarBuild(GrammarText grammar, EmitParserProgram? program, bool hasLexer, EquatableArray<LocatedDiagnostic> diagnostics)
    {
        Grammar = grammar;
        Program = program;
        HasLexer = hasLexer;
        Diagnostics = diagnostics;
    }

    public GrammarText Grammar { get; }

#pragma implements RDPG-SOURCEGEN-003(3)
    public string FileName => Path.GetFileName(Grammar.Path);

    // The emit model; null when the grammar has an error or rdpg failed.
    public EmitParserProgram? Program { get; }

    public bool HasLexer { get; }

    // RDPG001, RDPG002 and RDPG900, located in the grammar file.
    public EquatableArray<LocatedDiagnostic> Diagnostics { get; }

    public static GrammarBuild Run(GrammarText grammar, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (grammar.Text is not { } source)
        {
            return Failed(grammar, new LocatedDiagnostic(Descriptors.GrammarError, At(grammar, SourceText.From(""), new SourceSpan(0, 0)), new(["READ", "the grammar file cannot be read"])));
        }

        try
        {
            var memory = source.AsMemory();
            var interner = new StringInterner();
            var diags = new DiagSink(throwOnLimit: false);
            var ast = new Parser(new TokenStream(new Lexer(memory, interner), diags), memory, diags, interner).Parse();
            var model = new GrammarPipeline(interner, diags).Lower(ast);
            var analysis = new AnalysisPipeline(interner, diags).Analyze(model);
            var lexer = new LexerBuilder(interner, diags).Build(ast, model);

            EmitParserProgram? program = null;
            if (!HasErrors(diags))
            {
                var plan = new PlanBuilder(model, analysis, interner, diags).Build();
                if (!HasErrors(diags))
                {
                    program = new EmitParserProgramBuilder(plan, interner, lexer).Build();
                }
            }

            var text = SourceText.From(source);
#pragma implements RDPG-SOURCEGEN-005(1)
            var diagnostics = diags.Items
                .Select(diag => new LocatedDiagnostic(
                    diag.Severity == DiagSeverity.Error ? Descriptors.GrammarError : Descriptors.GrammarWarning,
                    At(grammar, text, diag.Span),
                    new([diag.Code, diag.Message])))
                .ToList();
            return new GrammarBuild(grammar, program, lexer is not null, new EquatableArray<LocatedDiagnostic>(diagnostics));
        }
#pragma implements RDPG-SOURCEGEN-005(2)
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Failed(grammar, Failure(grammar, exception));
        }
    }

    // RDPG900: rdpg threw. The message names the grammar file.
#pragma implements RDPG-SOURCEGEN-005(2)
    public static LocatedDiagnostic Failure(GrammarText grammar, Exception exception) =>
        new(Descriptors.InternalFailure, null, new([Path.GetFileName(grammar.Path), $"{exception.GetType().Name}: {exception.Message}"]));

#pragma implements RDPG-SOURCEGEN-006(1)
    public bool Equals(GrammarBuild? other) => other is not null && Grammar.Equals(other.Grammar);

    public override bool Equals(object? obj) => Equals(obj as GrammarBuild);

    public override int GetHashCode() => Grammar.GetHashCode();

    private static GrammarBuild Failed(GrammarText grammar, LocatedDiagnostic diagnostic) =>
        new(grammar, null, false, new EquatableArray<LocatedDiagnostic>([diagnostic]));

    private static bool HasErrors(DiagSink diags) => diags.Items.Any(diag => diag.Severity == DiagSeverity.Error);

    private static LocationInfo At(GrammarText grammar, SourceText text, SourceSpan span)
    {
        var start = Math.Min(Math.Max(span.Start, 0), text.Length);
        var textSpan = new TextSpan(start, Math.Min(Math.Max(span.Length, 0), text.Length - start));
        return new LocationInfo(grammar.Path, textSpan, text.Lines.GetLinePositionSpan(textSpan));
    }
}
