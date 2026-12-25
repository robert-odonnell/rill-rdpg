using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Rdpg.SourceGenerator.Model;

namespace Rdpg.SourceGenerator.Pipeline;

// Pairs the targets with the grammar file and decides what is generated
// (RDPG-SOURCEGEN-001 to 003). Every choice is made in ordinal order of type
// key and path, so the order Roslyn collects them in never shows
// (RDPG-SOURCEGEN-004(3)).
internal static class Associator
{
    // The oldest C# the generated text compiles as (RDPG-SOURCEGEN-007).
    public const LanguageVersion RequiredLanguageVersion = LanguageVersion.CSharp12;

    public static Association Associate(ImmutableArray<Target> parsers, ImmutableArray<Target> lexers, ImmutableArray<GrammarText> grammars, LanguageVersion languageVersion)
    {
#pragma implements RDPG-SOURCEGEN-004(3)
        var targets = parsers.Concat(lexers)
            .OrderBy(target => target.TypeKey, StringComparer.Ordinal)
            .ThenBy(target => target.Kind)
            .ToList();
        if (targets.Count == 0)
        {
            return new Association(null, null, EquatableArray<PendingDiagnostic>.Empty);
        }

        var diagnostics = new List<PendingDiagnostic>();
        foreach (var target in targets)
        {
            if (target.Problem is { } problem)
            {
                var detail = problem.Descriptor == Descriptors.NotPartialClass ? target.Name : problem.Detail;
                diagnostics.Add(Pending(problem.Descriptor, target, target.TypeKey, AttributeNames.ShortName(target.Kind), detail));
            }
        }

        var lexerKeys = new HashSet<string>(lexers.Select(lexer => lexer.TypeKey), StringComparer.Ordinal);
#pragma implements RDPG-SOURCEGEN-001(3)
        foreach (var parser in targets.Where(target => target.Kind == TargetKind.Parser && lexerKeys.Contains(target.TypeKey)))
        {
            diagnostics.Add(Pending(Descriptors.ParserAndLexer, parser, parser.TypeKey));
        }

#pragma implements RDPG-SOURCEGEN-001(2)
        foreach (var kind in new[] { TargetKind.Parser, TargetKind.Lexer })
        {
            var ofKind = targets.Where(target => target.Kind == kind).ToList();
            if (ofKind.Count > 1)
            {
                foreach (var target in ofKind)
                {
                    var other = ofKind.First(candidate => candidate != target);
                    diagnostics.Add(Pending(Descriptors.DuplicateTarget, target, target.TypeKey, AttributeNames.ShortName(kind), other.TypeKey));
                }
            }
        }

#pragma implements RDPG-SOURCEGEN-004(3)
        var files = grammars.OrderBy(grammar => grammar.Path, StringComparer.Ordinal).ToList();
#pragma implements RDPG-SOURCEGEN-003(1)
        if (files.Count != 1)
        {
            var names = string.Join(", ", files.Select(grammar => Path.GetFileName(grammar.Path)));
            foreach (var target in targets)
            {
                diagnostics.Add(files.Count == 0
                    ? Pending(Descriptors.NoGrammar, target, target.TypeKey, AttributeNames.ShortName(target.Kind))
                    : Pending(Descriptors.SeveralGrammars, target, target.TypeKey, AttributeNames.ShortName(target.Kind), files.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), names));
            }
        }

#pragma implements RDPG-SOURCEGEN-007
        if (languageVersion < RequiredLanguageVersion)
        {
            foreach (var target in targets)
            {
                diagnostics.Add(Pending(Descriptors.LanguageVersionTooOld, target, target.TypeKey, AttributeNames.ShortName(target.Kind), languageVersion.ToDisplayString(), RequiredLanguageVersion.ToDisplayString()));
            }
        }

        var grammar = files.Count == 1 ? files[0] : null;
#pragma implements RDPG-SOURCEGEN-004(2)
        var request = diagnostics.Count == 0
            ? new GenerationRequest(targets.SingleOrDefault(target => target.Kind == TargetKind.Parser), targets.SingleOrDefault(target => target.Kind == TargetKind.Lexer))
            : null;
        return new Association(grammar, request, new EquatableArray<PendingDiagnostic>(diagnostics));
    }

    private static PendingDiagnostic Pending(Microsoft.CodeAnalysis.DiagnosticDescriptor descriptor, Target target, params string[] args) =>
        new(descriptor, target.TypeKey, new EquatableArray<string>(args));
}
