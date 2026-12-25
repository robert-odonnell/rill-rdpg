using Rdpg.Emit.CSharp;
using Rdpg.SourceGenerator.Model;

namespace Rdpg.SourceGenerator.Pipeline;

// Renders the requested classes from a grammar's build, one source per target
// (RDPG-SOURCEGEN-004).
internal static class Renderer
{
    public static RenderResult Render(GrammarBuild? build, GenerationRequest? request)
    {
#pragma implements RDPG-SOURCEGEN-004(2)
        if (build?.Program is not { } program || request is null)
        {
            return RenderResult.Nothing;
        }

#pragma implements RDPG-SOURCEGEN-003(2)
        if (request.Lexer is { } lexerTarget && !build.HasLexer)
        {
            return new RenderResult(
                EquatableArray<GeneratedSource>.Empty,
                new EquatableArray<PendingDiagnostic>([new PendingDiagnostic(Descriptors.NoLexerBlock, lexerTarget.TypeKey, new([lexerTarget.TypeKey, build.FileName]))]),
                EquatableArray<LocatedDiagnostic>.Empty);
        }

        try
        {
            var files = CSharpCodeGenerator.Render(program, new CSharpEmitOptions
            {
                Parser = Partial(request.Parser),
                Lexer = Partial(request.Lexer),
                GrammarName = build.FileName
            });

#pragma implements RDPG-SOURCEGEN-004(1)
            var sources = new List<GeneratedSource>();
            if (request.Parser is { } parser && files.Parser is { } parserText)
            {
                sources.Add(new GeneratedSource(HintName(parser), parserText));
            }

            if (request.Lexer is { } lexer && files.Lexer is { } lexerText)
            {
                sources.Add(new GeneratedSource(HintName(lexer), lexerText));
            }

            return new RenderResult(new EquatableArray<GeneratedSource>(sources), EquatableArray<PendingDiagnostic>.Empty, EquatableArray<LocatedDiagnostic>.Empty);
        }
#pragma implements RDPG-SOURCEGEN-005(2)
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new RenderResult(
                EquatableArray<GeneratedSource>.Empty,
                EquatableArray<PendingDiagnostic>.Empty,
                new EquatableArray<LocatedDiagnostic>([GrammarBuild.Failure(build.Grammar, exception)]));
        }
    }

    // The target's full name, so a parser and a lexer that share a name in
    // two namespaces still get two files.
#pragma implements RDPG-SOURCEGEN-004(1)
    public static string HintName(Target target) =>
        (target.Namespace is { } ns ? $"{ns}.{target.Name}" : target.Name) + ".Rdpg.g.cs";

#pragma implements RDPG-SOURCEGEN-002(3)
    private static CSharpPartialType? Partial(Target? target) =>
        target is null ? null : new CSharpPartialType(target.Namespace, target.Name, target.IsPublic);
}
