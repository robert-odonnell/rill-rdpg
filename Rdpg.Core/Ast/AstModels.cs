using Rdpg.Core.Text;

namespace Rdpg.Core.Ast;

public abstract record AstNode(int NodeId, SourceSpan Span);

public sealed record AstGrammar(int NodeId, SourceSpan Span, IReadOnlyList<AstBlock> Blocks) : AstNode(NodeId, Span);

public enum AstBlockKind : byte { Tokens, Split, Rule, Operators, Nodes, Lexer }

public abstract record AstBlock(int NodeId, SourceSpan Span) : AstNode(NodeId, Span)
{
    public abstract AstBlockKind Kind { get; }
}

public sealed record AstTokensBlock(int NodeId, SourceSpan Span, IReadOnlyList<AstTokenGroup> Groups) : AstBlock(NodeId, Span)
{
    public override AstBlockKind Kind => AstBlockKind.Tokens;
}

public sealed record AstSplitBlock(int NodeId, SourceSpan Span, IReadOnlyList<AstSplitDecl> Decls) : AstBlock(NodeId, Span)
{
    public override AstBlockKind Kind => AstBlockKind.Split;
}

// The node kinds the grammar's host builds itself (RDPG-GRAMMAR-011).
public sealed record AstNodesBlock(int NodeId, SourceSpan Span, IReadOnlyList<AstIdentifier> Names) : AstBlock(NodeId, Span)
{
    public override AstBlockKind Kind => AstBlockKind.Nodes;
}

// `@operators Name [@leveled] { @level name { ... } ... }`: an operator table whose
// binding powers follow the order of its levels, loosest first (RDPG-GRAMMAR-007).
public sealed record AstOperatorsBlock(int NodeId, SourceSpan Span, AstIdentifier Name, bool Leveled, IReadOnlyList<AstLevel> Levels) : AstBlock(NodeId, Span)
{
    public override AstBlockKind Kind => AstBlockKind.Operators;
}

// One `@level name { ... }` block: its declarations tie.
public sealed record AstLevel(int NodeId, SourceSpan Span, AstIdentifier Name, IReadOnlyList<AstOPPrecDecl> Decls) : AstNode(NodeId, Span);

// SoftOf names the token a `@soft(...)` group's words stand in for wherever the
// grammar expects that token.
public sealed record AstTokenGroup(int NodeId, SourceSpan Span, AstIdentifier Name, IReadOnlyList<AstTokenDef> Defs, AstRef? SoftOf = null) : AstNode(NodeId, Span);

public enum AstTokenKeyKind : byte { Ident, String }

public abstract record AstTokenKey(int NodeId, SourceSpan Span) : AstNode(NodeId, Span)
{
    public abstract AstTokenKeyKind Kind { get; }
}

public sealed record AstTokenIdentKey(int NodeId, SourceSpan Span, AstIdentifier Identifier) : AstTokenKey(NodeId, Span)
{
    public override AstTokenKeyKind Kind => AstTokenKeyKind.Ident;
}

public sealed record AstTokenStringKey(int NodeId, SourceSpan Span, AstStringLiteral Literal) : AstTokenKey(NodeId, Span)
{
    public override AstTokenKeyKind Kind => AstTokenKeyKind.String;
}

public sealed record AstTokenDef(int NodeId, SourceSpan Span, AstTokenKey Key, AstIdentifier KindName) : AstNode(NodeId, Span);
public sealed record AstSplitDecl(int NodeId, SourceSpan Span, AstIdentifier Mode, AstRef Composite, IReadOnlyList<AstRef> Parts) : AstNode(NodeId, Span);

// A production, declared at the top level of the grammar.
public sealed record AstRuleDecl(int NodeId, SourceSpan Span, AstIdentifier Name, IReadOnlyList<AstAttr> Attrs, AstLLExpr? RhsExpr, AstGuard? Guard = null) : AstBlock(NodeId, Span)
{
    public override AstBlockKind Kind => AstBlockKind.Rule;
}

public enum AstAttrName : byte { Start, OP, First, Recover, Pattern, LL, Split, Virtual, Sealed, Expected, Reject, Attach, Below, Except, Suffix }

public sealed record AstAttr(int NodeId, SourceSpan Span, AstAttrName Name, IReadOnlyList<AstAttrArg> Args) : AstNode(NodeId, Span);

public enum AstAttrArgKind : byte { String, Int, Ref, SuffixMap }

public abstract record AstAttrArg(int NodeId, SourceSpan Span) : AstNode(NodeId, Span)
{
    public abstract AstAttrArgKind Kind { get; }
}

public sealed record AstStringAttrArg(int NodeId, SourceSpan Span, AstStringLiteral Value) : AstAttrArg(NodeId, Span)
{
    public override AstAttrArgKind Kind => AstAttrArgKind.String;
}

public sealed record AstIntAttrArg(int NodeId, SourceSpan Span, int Value) : AstAttrArg(NodeId, Span)
{
    public override AstAttrArgKind Kind => AstAttrArgKind.Int;
}

public sealed record AstRefAttrArg(int NodeId, SourceSpan Span, AstRef Ref) : AstAttrArg(NodeId, Span)
{
    public override AstAttrArgKind Kind => AstAttrArgKind.Ref;
}

// `"?" -> Rule` in an entry's `@suffix(...)`: the entry's own production for a token suffix.
public sealed record AstSuffixMapAttrArg(int NodeId, SourceSpan Span, AstRef Token, AstRef Rule) : AstAttrArg(NodeId, Span)
{
    public override AstAttrArgKind Kind => AstAttrArgKind.SuffixMap;
}

public sealed record AstLLExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstLLSeq> Alts) : AstNode(NodeId, Span);

public sealed record AstLLSeq(int NodeId, SourceSpan Span, IReadOnlyList<AstLLPrimary> Items) : AstNode(NodeId, Span);

public enum AstLLPrimaryKind : byte { Ref, Group, Optional, Repeat, Split, When }

public abstract record AstLLPrimary(int NodeId, SourceSpan Span) : AstNode(NodeId, Span)
{
    public abstract AstLLPrimaryKind Kind { get; }
}

public sealed record AstRefPrimary(int NodeId, SourceSpan Span, AstRef Ref) : AstLLPrimary(NodeId, Span)
{
    public override AstLLPrimaryKind Kind => AstLLPrimaryKind.Ref;
}

public sealed record AstGroupPrimary(int NodeId, SourceSpan Span, AstLLExpr Expr) : AstLLPrimary(NodeId, Span)
{
    public override AstLLPrimaryKind Kind => AstLLPrimaryKind.Group;
}

public sealed record AstOptionalPrimary(int NodeId, SourceSpan Span, AstLLExpr Expr, bool Guarded) : AstLLPrimary(NodeId, Span)
{
    public override AstLLPrimaryKind Kind => AstLLPrimaryKind.Optional;
}

public sealed record AstRepeatPrimary(int NodeId, SourceSpan Span, AstLLExpr Expr, bool LoopHint) : AstLLPrimary(NodeId, Span)
{
    public override AstLLPrimaryKind Kind => AstLLPrimaryKind.Repeat;
}

public sealed record AstSplitPrimary(int NodeId, SourceSpan Span, AstIdentifier Mode, AstLLExpr Expr) : AstLLPrimary(NodeId, Span)
{
    public override AstLLPrimaryKind Kind => AstLLPrimaryKind.Split;
}

// `@when({ guard }, expr)`: `expr`, taken only where the guard holds
// (RDPG-GRAMMAR-013). It makes no node of its own.
public sealed record AstWhenPrimary(int NodeId, SourceSpan Span, AstGuard Guard, AstLLExpr Expr) : AstLLPrimary(NodeId, Span)
{
    public override AstLLPrimaryKind Kind => AstLLPrimaryKind.When;
}

public enum AstOPFixity : byte { Prefix, Left, Right, Postfix, Suffix }

// Over names the level `@over(name)` holds a left operand to (RDPG-ANALYSIS-020(5)).
public sealed record AstOPPrecDecl(int NodeId, SourceSpan Span, AstOPFixity Fixity, IReadOnlyList<AstOPOperator> Operators, AstIdentifier? Over = null)
    : AstNode(NodeId, Span);

public sealed record AstOPOperator(int NodeId, SourceSpan Span, AstRef Ref, AstRef? SuffixRuleRef, bool IsVirtual, AstGuard? Guard)
    : AstNode(NodeId, Span);

public sealed record AstGuard(int NodeId, SourceSpan Span, int? Limit, AstGuardExpr Expr) : AstNode(NodeId, Span);

public enum AstGuardExprKind : byte { Or, And, Not, Atom, Split }

public abstract record AstGuardExpr(int NodeId, SourceSpan Span) : AstNode(NodeId, Span)
{
    public abstract AstGuardExprKind Kind { get; }
}

public sealed record AstGuardOrExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstGuardExpr> Children) : AstGuardExpr(NodeId, Span)
{
    public override AstGuardExprKind Kind => AstGuardExprKind.Or;
}

public sealed record AstGuardAndExpr(int NodeId, SourceSpan Span, IReadOnlyList<AstGuardExpr> Children) : AstGuardExpr(NodeId, Span)
{
    public override AstGuardExprKind Kind => AstGuardExprKind.And;
}

public sealed record AstGuardNotExpr(int NodeId, SourceSpan Span, AstGuardExpr Child) : AstGuardExpr(NodeId, Span)
{
    public override AstGuardExprKind Kind => AstGuardExprKind.Not;
}

public sealed record AstGuardAtomExpr(int NodeId, SourceSpan Span, AstGuardAtom Atom) : AstGuardExpr(NodeId, Span)
{
    public override AstGuardExprKind Kind => AstGuardExprKind.Atom;
}

public sealed record AstGuardSplitExpr(int NodeId, SourceSpan Span, AstIdentifier Mode, AstGuardExpr Child) : AstGuardExpr(NodeId, Span)
{
    public override AstGuardExprKind Kind => AstGuardExprKind.Split;
}

// Level is never written in a guard: rdpg makes it for a rule's `@attach` (RDPG-GRAMMAR-015).
public enum AstGuardAtomKind : byte { Any, Sequence, Try, Newline, Level }

public sealed record AstGuardAtom(int NodeId, SourceSpan Span, AstGuardAtomKind Kind, IReadOnlyList<AstRef> Args) : AstNode(NodeId, Span);

public enum AstRefKind : byte { Token, Rule, Pattern, String, Group }

public abstract record AstRef(int NodeId, SourceSpan Span) : AstNode(NodeId, Span)
{
    public abstract AstRefKind Kind { get; }
}

public sealed record AstTokenRef(int NodeId, SourceSpan Span, AstIdentifier Identifier) : AstRef(NodeId, Span)
{
    public override AstRefKind Kind => AstRefKind.Token;
}

public sealed record AstRuleRef(int NodeId, SourceSpan Span, AstIdentifier Identifier) : AstRef(NodeId, Span)
{
    public override AstRefKind Kind => AstRefKind.Rule;
}

public sealed record AstPatternRef(int NodeId, SourceSpan Span, AstIdentifier Identifier) : AstRef(NodeId, Span)
{
    public override AstRefKind Kind => AstRefKind.Pattern;
}

public sealed record AstStringRef(int NodeId, SourceSpan Span, AstStringLiteral Literal) : AstRef(NodeId, Span)
{
    public override AstRefKind Kind => AstRefKind.String;
}

// A parenthesised LL expression standing as one argument of a guard's @try.
public sealed record AstGroupRef(int NodeId, SourceSpan Span, AstLLExpr Expr) : AstRef(NodeId, Span)
{
    public override AstRefKind Kind => AstRefKind.Group;
}

public sealed record AstIdentifier(int NodeId, SourceSpan Span, int TextId) : AstNode(NodeId, Span);

public sealed record AstStringLiteral(int NodeId, SourceSpan Span, int TextId) : AstNode(NodeId, Span);

