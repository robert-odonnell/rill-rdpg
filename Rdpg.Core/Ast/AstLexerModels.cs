using Rdpg.Core.Text;

namespace Rdpg.Core.Ast;

// The `@lexer` block: how text becomes the tokens `@tokens` declares
// (RDPG-LEX-001).
public sealed record AstLexerBlock(int NodeId, SourceSpan Span, IReadOnlyList<AstLexDecl> Decls) : AstBlock(NodeId, Span)
{
    public override AstBlockKind Kind => AstBlockKind.Lexer;
}

public abstract record AstLexDecl(int NodeId, SourceSpan Span) : AstNode(NodeId, Span);

// `@class Name = expr;` (a set of single code units) or `@fragment Name = expr;`.
public sealed record AstLexClassDecl(int NodeId, SourceSpan Span, AstIdentifier Name, AstLexExpr Expr, bool IsFragment) : AstLexDecl(NodeId, Span);

// `@tokenset Name = ref, ...;`
public sealed record AstLexTokenSetDecl(int NodeId, SourceSpan Span, AstIdentifier Name, IReadOnlyList<AstLexTokenSetItem> Items) : AstLexDecl(NodeId, Span);

// One member of a token set: a token or spelling, or with Soft set every soft
// token of it.
public sealed record AstLexTokenSetItem(int NodeId, SourceSpan Span, AstRef Token, bool Soft) : AstNode(NodeId, Span);

// `@newline expr;`
public sealed record AstLexNewlineDecl(int NodeId, SourceSpan Span, AstLexExpr Expr) : AstLexDecl(NodeId, Span);

// `@mode Name [: Parent] [@eof(Code)] { ... }`
public sealed record AstLexModeDecl(
    int NodeId,
    SourceSpan Span,
    AstIdentifier Name,
    AstIdentifier? Parent,
    AstIdentifier? EofCode,
    IReadOnlyList<AstLexModeItem> Items) : AstLexDecl(NodeId, Span);

public abstract record AstLexModeItem(int NodeId, SourceSpan Span) : AstNode(NodeId, Span);

public sealed record AstLexTriviaBlock(int NodeId, SourceSpan Span, IReadOnlyList<AstLexTriviaRule> Rules) : AstLexModeItem(NodeId, Span);

public sealed record AstLexTriviaRule(int NodeId, SourceSpan Span, AstIdentifier Name, IReadOnlyList<AstLexAlternative> Alternatives) : AstNode(NodeId, Span);

// `Target { annotation } = alternative { | alternative } ;`, where Target is a
// token reference or a spelling.
public sealed record AstLexTokenRule(
    int NodeId,
    SourceSpan Span,
    AstRef Target,
    IReadOnlyList<AstLexAnnotation> Annotations,
    IReadOnlyList<AstLexAlternative> Alternatives) : AstLexModeItem(NodeId, Span);

// `@spellings Group, ...;`
public sealed record AstLexSpellingsDecl(int NodeId, SourceSpan Span, IReadOnlyList<AstIdentifier> Groups) : AstLexModeItem(NodeId, Span);

// `"s" { annotation } ;`
public sealed record AstLexSpellingAnnotation(
    int NodeId,
    SourceSpan Span,
    AstStringLiteral Spelling,
    IReadOnlyList<AstLexAnnotation> Annotations) : AstLexModeItem(NodeId, Span);

public sealed record AstLexAlternative(int NodeId, SourceSpan Span, AstLexExpr Expr, IReadOnlyList<AstLexAnnotation> Annotations) : AstNode(NodeId, Span);

public enum AstLexAnnotationKind : byte
{
    Keywords,
    Error,
    Push,
    Pop,
    Open,
    Close,
    Ahead,
    After,
    Depth,
    Bof,
    Validate,
}

// Names holds @keywords' groups, @error's or @validate's code, @push's mode, or @after's
// token set; Class holds @ahead's code units; Number holds @depth's argument.
public sealed record AstLexAnnotation(
    int NodeId,
    SourceSpan Span,
    AstLexAnnotationKind Kind,
    IReadOnlyList<AstIdentifier> Names,
    bool Negated = false,
    AstLexExpr? Class = null,
    int Number = 0) : AstNode(NodeId, Span);

// Lexical expressions over UTF-16 code units (RDPG-LEX-002).
public abstract record AstLexExpr(int NodeId, SourceSpan Span) : AstNode(NodeId, Span);

public sealed record AstLexAltExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstLexExpr> Alternatives) : AstLexExpr(NodeId, Span);

public sealed record AstLexSeqExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstLexExpr> Items) : AstLexExpr(NodeId, Span);

public sealed record AstLexDiffExpr(int NodeId, SourceSpan Span, AstLexExpr Left, AstLexExpr Right) : AstLexExpr(NodeId, Span);

public sealed record AstLexNotExpr(int NodeId, SourceSpan Span, AstLexExpr Operand) : AstLexExpr(NodeId, Span);

public sealed record AstLexOptionalExpr(int NodeId, SourceSpan Span, AstLexExpr Inner) : AstLexExpr(NodeId, Span);

public sealed record AstLexRepeatExpr(int NodeId, SourceSpan Span, AstLexExpr Inner) : AstLexExpr(NodeId, Span);

public sealed record AstLexStringExpr(int NodeId, SourceSpan Span, AstStringLiteral Literal) : AstLexExpr(NodeId, Span);

public sealed record AstLexRangeExpr(int NodeId, SourceSpan Span, AstStringLiteral From, AstStringLiteral To) : AstLexExpr(NodeId, Span);

public sealed record AstLexAnyExpr(int NodeId, SourceSpan Span) : AstLexExpr(NodeId, Span);

public sealed record AstLexUnicodeExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstIdentifier> Categories) : AstLexExpr(NodeId, Span);

// `@property(Name, ...)`: one code point that has any of the named Unicode
// properties, as one code unit or a surrogate pair (RDPG-LEX-003(4)).
public sealed record AstLexPropertyExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstIdentifier> Properties) : AstLexExpr(NodeId, Span);

public sealed record AstLexUptoExpr(int NodeId, SourceSpan Span, AstStringLiteral Terminator) : AstLexExpr(NodeId, Span);

public sealed record AstLexNameExpr(int NodeId, SourceSpan Span, AstIdentifier Name) : AstLexExpr(NodeId, Span);
