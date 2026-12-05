using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Index;

/// <summary>
/// The single source of qualified names for every grammar symbol kind.
///
/// Both <see cref="GrammarSymbolExtractor"/> and <see cref="GrammarEdgeExtractor"/> need these:
/// the first to name the symbols it emits, the second to build the source/target keys of its
/// edges. If the two ever disagree by so much as a separator, edges silently point at keys no
/// symbol has - so the construction lives here once rather than being spelled out in both.
/// </summary>
internal static class GrammarNames
{
    public static string Rule(string grammarStem, string name) => $"{grammarStem}.{name}";

    public static string TokenGroup(string grammarStem, string groupName) =>
        $"{grammarStem}.@tokens.{groupName}";

    public static string Token(string grammarStem, string groupName, string kindName) =>
        $"{grammarStem}.@tokens.{groupName}.{kindName}";

    /// <summary>
    /// A split declaration is identified by (mode, composite token) - NOT by mode alone. The real
    /// Rill.ebnf declares mode `angle` three times, once per composite it splits
    /// (<c>"&gt;&gt;"</c>, <c>"&gt;="</c>, <c>"&gt;&gt;="</c>), so mode alone collapses all three
    /// onto one symbol key.
    ///
    /// The composite is used as the discriminator rather than a source-order ordinal (the scheme
    /// <see cref="PrecLevel"/> uses) because it is stable: inserting a new `angle:` line above an
    /// existing one would renumber ordinals and rekey the later declarations, dropping their edges
    /// and staling their rule links - exactly the churn that hashing the qualified name rather
    /// than the content exists to avoid.
    /// </summary>
    public static string Split(string grammarStem, string mode, AstRef composite, IInterner interner) =>
        $"{grammarStem}.@split.{mode}.{RefDiscriminator(composite, interner)}";

    /// <summary>
    /// A precedence level is identified by (target rule, fixity, precedence). The real Rill.ebnf
    /// declares `@suffix 120:` twice, so a repeated triple takes a source-order ordinal; the first
    /// occurrence keeps the bare name. Unlike a split declaration there is no natural
    /// discriminator available - the operator list is the only difference, and keying on it would
    /// be keying on content.
    ///
    /// <paramref name="seen"/> carries the per-@op-block occurrence counts, so callers must walk a
    /// block's items in source order.
    /// </summary>
    public static string PrecLevel(
        string grammarStem, string targetRule, AstOPPrecDecl decl, Dictionary<string, int> seen)
    {
        var fixity = Fixity(decl);
        var baseQualified = $"{grammarStem}.@op.{targetRule}.{fixity}.{decl.Precedence.Value}";

        seen.TryGetValue(baseQualified, out var count);
        seen[baseQualified] = count + 1;
        return count == 0 ? baseQualified : $"{baseQualified}.{count + 1}";
    }

    public static string Fixity(AstOPPrecDecl decl) => decl.Fixity.ToString().ToLowerInvariant();

    /// <summary>
    /// Display text for a reference, with a string literal's surrounding quotes removed so it
    /// reads as a name component rather than as a nested literal.
    /// </summary>
    private static string RefDiscriminator(AstRef reference, IInterner interner) => reference switch
    {
        AstStringRef s => interner.Get(s.Literal.TextId)[1..^1],
        AstTokenRef t => interner.Get(t.Identifier.TextId),
        AstRuleRef r => interner.Get(r.Identifier.TextId),
        AstPatternRef p => interner.Get(p.Identifier.TextId),
        _ => "?",
    };
}
