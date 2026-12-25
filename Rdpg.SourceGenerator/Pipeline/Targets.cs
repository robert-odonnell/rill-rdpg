using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Rdpg.SourceGenerator.Model;

namespace Rdpg.SourceGenerator.Pipeline;

// The attributes in Rdpg.Runtime/RdpgAttributes.cs, by metadata name. A name
// that no longer matches makes ForAttributeWithMetadataName match nothing.
internal static class AttributeNames
{
    public const string Parser = "Rdpg.Runtime.RdpgParserAttribute";

    public const string Lexer = "Rdpg.Runtime.RdpgLexerAttribute";

    public static string ShortName(TargetKind kind) => kind == TargetKind.Parser ? "RdpgParser" : "RdpgLexer";
}

// Turns an attributed declaration into a Target. Nothing returned holds a
// symbol, a syntax node, or a location.
internal static class Targets
{
    public static bool IsTypeDeclaration(SyntaxNode node, CancellationToken _) => node is TypeDeclarationSyntax;

    public static Target Extract(GeneratorAttributeSyntaxContext context, TargetKind kind, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var ns = type.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() : null;
#pragma implements RDPG-SOURCEGEN-002(3)
        return new Target(kind, TypeKey(type), ns, type.Name, type.DeclaredAccessibility == Accessibility.Public, Problem(type, cancellationToken));
    }

    // Where each target is declared: the side channel that only the
    // diagnostics output reads (RDPG-SOURCEGEN-006(2)).
    public static TargetLocation? Locate(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return context.TargetNode is TypeDeclarationSyntax declaration && LocationInfo.From(declaration.Identifier.GetLocation()) is { } location
            ? new TargetLocation(TypeKey((INamedTypeSymbol)context.TargetSymbol), location)
            : null;
    }

    // The type's full name, containing types included, as diagnostics name it.
    public static string TypeKey(INamedTypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private static TargetProblem? Problem(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
#pragma implements RDPG-SOURCEGEN-002(1)
        if (type.TypeKind != TypeKind.Class || type.IsRecord || !IsPartial(type, cancellationToken))
        {
            return new TargetProblem(Descriptors.NotPartialClass, type.IsRecord ? "a record" : "not partial");
        }

#pragma implements RDPG-SOURCEGEN-002(2)
        var detail = type.ContainingType is not null ? "nested in another type"
            : type.IsGenericType ? "generic"
            : type.IsStatic ? "static"
            : type.IsFileLocal ? "file-local"
            : null;
        return detail is null ? null : new TargetProblem(Descriptors.UnsupportedShape, detail);
    }

    private static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(modifier => modifier.ValueText == "partial"))
            {
                return true;
            }
        }

        return false;
    }
}
