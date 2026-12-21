namespace Rdpg.Index;

/// <summary>
/// Same `{repository}:{kind}:{qualifiedName}#{hash8}` format the Roslyn and clang indexers use,
/// but the hash covers the QUALIFIED NAME rather than the signature. Those indexers hash the
/// signature because C#/C++ overloads share a qualified name and need a discriminator; grammar
/// declarations do not overload, so the qualified name IS the identity. Hashing the right-hand
/// side instead would rekey a production on every grammar edit, which - because ingest treats a
/// vanished key as a deleted symbol - would drop its edges and mark its rule links stale on every
/// routine tweak. Content change is surfaced through SourceHash instead, which is exactly what
/// RuleLink.SymbolHashAtLink and get_stale_links exist to detect.
/// </summary>
public static class SymbolKey
{
    public static string Build(string repository, string kind, string qualifiedName)
        => $"{repository}:{kind}:{qualifiedName}#{ContentHasher.Hash(qualifiedName)[..8]}";
}

public static class SymbolKinds
{
    public const string GrammarRule = "grammar-rule";
    public const string TokenGroup = "token-group";
    public const string Token = "token";
    public const string SplitDecl = "split-decl";
    public const string PrecLevel = "prec-level";
    public const string OperatorTable = "operator-table";
}
