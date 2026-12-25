using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rdpg.SourceGenerator.Model;
using Rdpg.SourceGenerator.Pipeline;

namespace Rdpg.SourceGenerator;

// Completes a project's [RdpgParser] and [RdpgLexer] partial classes from its
// .ebnf grammar (RDPG-SOURCEGEN).
//
// Stages, each comparing by value so an unrelated edit stops early
// (RDPG-SOURCEGEN-006):
//   1. the grammar files, as path and text;
//   2. the targets, one value record per attributed class;
//   3. the association of the two: the grammar to build, the classes to
//      complete, and the bootstrap diagnostics;
//   4. the build: the whole rdpg pipeline, rerun only when the chosen
//      grammar's text changes;
//   5. the render: the build and the classes, to source text.
// Declaration locations are collected apart and join only the diagnostics.
#pragma proposes RDPG-CONFORM-009(3): integration evidence covers the TypeScript front end: its whole grammar, contextual keywords, split angle brackets and recovery at delimiters
[Generator(LanguageNames.CSharp)]
public sealed class RdpgSourceGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var grammars = context.AdditionalTextsProvider
            .Where(static text => text.Path.EndsWith(".ebnf", StringComparison.OrdinalIgnoreCase))
            .Select(static (text, cancellationToken) => new GrammarText(text.Path, text.GetText(cancellationToken)?.ToString()))
            .WithTrackingName(TrackingNames.Grammars);

        var parsers = context.SyntaxProvider
            .ForAttributeWithMetadataName(AttributeNames.Parser, Targets.IsTypeDeclaration, static (syntax, cancellationToken) => Targets.Extract(syntax, TargetKind.Parser, cancellationToken));
        var lexers = context.SyntaxProvider
            .ForAttributeWithMetadataName(AttributeNames.Lexer, Targets.IsTypeDeclaration, static (syntax, cancellationToken) => Targets.Extract(syntax, TargetKind.Lexer, cancellationToken));

        var languageVersion = context.ParseOptionsProvider
            .Select(static (options, _) => ((CSharpParseOptions)options).LanguageVersion);

        var association = parsers.Collect()
            .Combine(lexers.Collect())
            .Combine(grammars.Collect())
            .Combine(languageVersion)
            .Select(static (all, _) => Associator.Associate(all.Left.Left.Left, all.Left.Left.Right, all.Left.Right, all.Right))
            .WithTrackingName(TrackingNames.Association);

#pragma implements RDPG-SOURCEGEN-006(1)
        var build = association
            .Select(static (association, _) => association.Grammar)
            .Select(static (grammar, cancellationToken) => grammar is null ? null : GrammarBuild.Run(grammar, cancellationToken))
            .WithTrackingName(TrackingNames.Build);

        var render = build
            .Combine(association.Select(static (association, _) => association.Request))
            .Select(static (pair, _) => Renderer.Render(pair.Left, pair.Right))
            .WithTrackingName(TrackingNames.Render);

#pragma implements RDPG-SOURCEGEN-006(2)
        var locations = context.SyntaxProvider
            .ForAttributeWithMetadataName(AttributeNames.Parser, Targets.IsTypeDeclaration, Targets.Locate)
            .Collect()
            .Combine(context.SyntaxProvider.ForAttributeWithMetadataName(AttributeNames.Lexer, Targets.IsTypeDeclaration, Targets.Locate).Collect());

        var diagnostics = association
            .Select(static (association, _) => association.Diagnostics)
            .Combine(build.Select(static (build, _) => build?.Diagnostics ?? EquatableArray<LocatedDiagnostic>.Empty))
            .Combine(render)
            .Combine(locations)
            .Select(static (all, _) => Locate(all.Left.Left.Left, all.Left.Left.Right, all.Left.Right, all.Right.Left.AddRange(all.Right.Right)));

        context.RegisterSourceOutput(diagnostics, static (production, located) =>
        {
            foreach (var diagnostic in located)
            {
                production.ReportDiagnostic(diagnostic.ToDiagnostic());
            }
        });

        context.RegisterSourceOutput(
            render.SelectMany(static (render, _) => render.Sources.AsImmutableArray()),
            static (production, source) => production.AddSource(source.HintName, source.Text));
    }

    // Each bootstrap diagnostic at its target's declaration; the grammar's
    // and rdpg's own at the places they already carry.
    private static EquatableArray<LocatedDiagnostic> Locate(
        EquatableArray<PendingDiagnostic> bootstrap,
        EquatableArray<LocatedDiagnostic> grammar,
        RenderResult render,
        ImmutableArray<TargetLocation?> declarations)
    {
        var at = new Dictionary<string, LocationInfo>(StringComparer.Ordinal);
        foreach (var declaration in declarations)
        {
            if (declaration is not null && !at.ContainsKey(declaration.TypeKey))
            {
                at[declaration.TypeKey] = declaration.Location;
            }
        }

        var located = new List<LocatedDiagnostic>();
        located.AddRange(bootstrap.Concat(render.Diagnostics).Select(pending =>
            new LocatedDiagnostic(pending.Descriptor, at.TryGetValue(pending.TypeKey, out var location) ? location : null, pending.MessageArgs)));
        located.AddRange(grammar);
        located.AddRange(render.Failures);
        return new EquatableArray<LocatedDiagnostic>(located);
    }
}

// The stage names tests read from the driver's run result.
internal static class TrackingNames
{
    public const string Grammars = nameof(Grammars);

    public const string Association = nameof(Association);

    public const string Build = nameof(Build);

    public const string Render = nameof(Render);
}
