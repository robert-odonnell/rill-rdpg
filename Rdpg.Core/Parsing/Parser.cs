using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Core.Parsing;

public sealed partial class Parser(ITokenStream tokenStream, ReadOnlyMemory<char> source, DiagSink diags, IInterner interner)
{
    private readonly ITokenStream tokenStream = tokenStream;
    private readonly ReadOnlyMemory<char> source = source;
    private readonly DiagSink diags = diags;

    private Token current = null!;
    private int nextNodeId;

    public AstGrammar Parse()
    {
        _ = source;
        current = tokenStream.Next();
        return ParseParserDescription();
    }

    private AstGrammar ParseParserDescription()
    {
        var start = current.Span.Start;
        var blocks = new List<AstBlock>();
        while (!EndOfFile())
        {
            var isRule = IsPlainIdentifier(current);
            var isBlock = IsBlockKeyword(current);
            try
            {
                blocks.Add(ParseBlock());
            }
            catch (DiagRecoveryException ex)
            {
                // A production ends at its `;`, and a block at the next block keyword. Input
                // that begins neither is skipped to the next production or block.
                Recover(ex, () => isRule
                    ? SyncUntil(token => TokenIs(token, ";") || IsBlockKeyword(token) || EndOfFile(), consumeSemicolon: true)
                    : isBlock
                        ? SyncUntil(token => IsBlockKeyword(token) || EndOfFile())
                        : SyncUntil(token => IsBlockKeyword(token) || IsPlainIdentifier(token) || EndOfFile()));
            }
        }

        var span = new SourceSpan(start, current.Span.End - start);
        return new(NextNodeId(), span, [.. blocks]);
    }

    private AstBlock ParseBlock()
    {
        var start = current.Span.Start;
        if (Match("@tokens"))
        {
            return ParseTokensBlock(start);
        }

        if (Match("@split"))
        {
            return ParseSplitBlock(start);
        }

        if (Match("@operators"))
        {
            return ParseOperatorsBlock(start);
        }

        if (Match("@nodes"))
        {
            return ParseNodesBlock(start);
        }

        if (Match("@lexer"))
        {
            return ParseLexerBlock(start);
        }

        if (IsPlainIdentifier(current))
        {
            return ParseRuleDecl();
        }

        throw new DiagRecoveryException("PARSE", "Expected a production, @tokens, @split, @operators, @nodes, or @lexer");
    }

    private bool IsBlockKeyword(Token token) => TokenIs(token, "@tokens", "@split", "@operators", "@nodes", "@lexer");

    private AstNodesBlock ParseNodesBlock(int start)
    {
        Expect("{");
        var names = new List<AstIdentifier>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                names.Add(AddIdentifier(ExpectPlainIdentifier()));
                Expect(";");
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex);
            }
        }

        Expect("}");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new AstNodesBlock(NextNodeId(), span, [.. names]);
    }

    private AstTokensBlock ParseTokensBlock(int start)
    {
        Expect("{");
        var groups = new List<AstTokenGroup>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                groups.Add(ParseTokenGroup());
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex, SyncToTokenGroupBoundary);
            }
        }

        Expect("}");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, [.. groups]);
    }

    private AstTokenGroup ParseTokenGroup()
    {
        var start = current.Span.Start;
        var nameToken = ExpectPlainIdentifier();
        var name = AddIdentifier(nameToken);
        AstRef? softOf = null;
        if (Match("@soft"))
        {
            Expect("(");
            softOf = ParseRef();
            Expect(")");
        }

        Expect("{");
        var defs = new List<AstTokenDef>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                defs.Add(ParseTokenDef());
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex);
            }
        }

        Expect("}");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, name, [.. defs], softOf);
    }

    private AstTokenDef ParseTokenDef()
    {
        var start = current.Span.Start;
        AstTokenKey key;
        if (MatchPlainIdentifier(out var identToken))
        {
            var identifier = AddIdentifier(identToken!);
            key = new AstTokenIdentKey(NextNodeId(), identToken!.Span, identifier);
        }
        else if (Match<StringToken>(out var strToken))
        {
            var literal = AddStringLiteral(strToken!);
            key = new AstTokenStringKey(NextNodeId(), strToken!.Span, literal);
        }
        else
        {
            throw new DiagRecoveryException("PARSE", "Expected identifier or string literal");
        }

        Expect(":");
        var kindNameToken = ExpectPlainIdentifier();
        var kindName = AddIdentifier(kindNameToken);
        Expect(";");

        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, key, kindName);
    }

    private AstSplitBlock ParseSplitBlock(int start)
    {
        Expect("{");
        var decls = new List<AstSplitDecl>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                decls.Add(ParseSplitDecl());
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex, SyncToSplitDeclBoundary);
            }
        }

        Expect("}");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new AstSplitBlock(NextNodeId(), span, [.. decls]);
    }

    private AstSplitDecl ParseSplitDecl()
    {
        var start = current.Span.Start;
        var modeToken = ExpectPlainIdentifier();
        var mode = AddIdentifier(modeToken);
        Expect(":");

        var composite = ParseSplitDeclRef();

        Expect("->");
        var parts = new List<AstRef> { ParseSplitDeclRef() };
        while (Match(","))
        {
            parts.Add(ParseSplitDeclRef());
        }

        Expect(";");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new AstSplitDecl(NextNodeId(), span, mode, composite, [.. parts]);
    }

    private AstRef ParseSplitDeclRef()
    {
        if (MatchTokenIdentifier(out var tokenRef))
        {
            return new AstTokenRef(NextNodeId(), tokenRef!.Span, AddIdentifier(tokenRef));
        }

        if (Match<StringToken>(out var literalRef))
        {
            return new AstStringRef(NextNodeId(), literalRef!.Span, AddStringLiteral(literalRef!));
        }

        throw new DiagRecoveryException("PARSE", "Expected split token reference ($name or \"literal\")");
    }

    // `@operators Name [@leveled] { @level name { decl... } ... }` (RDPG-GRAMMAR-007).
    private AstOperatorsBlock ParseOperatorsBlock(int start)
    {
        var name = AddIdentifier(ExpectPlainIdentifier());
        var leveled = false;
        while (Check("@leveled"))
        {
            if (leveled)
                throw new DiagRecoveryException("PARSE", "@leveled is given once");
            Match("@leveled");
            if (Check("("))
                throw new DiagRecoveryException("LEVELED_ARG_COUNT", "@leveled takes no argument.");
            leveled = true;
        }

        Expect("{");
        var levels = new List<AstLevel>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                levels.Add(ParseLevel());
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex, SyncToLevelBoundary);
            }
        }

        Expect("}");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, name, leveled, [.. levels]);
    }

    private AstLevel ParseLevel()
    {
        var start = current.Span.Start;
        Expect("@level");
        var name = AddIdentifier(ExpectPlainIdentifier());
        Expect("{");
        var decls = new List<AstOPPrecDecl>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                decls.Add(ParseOPPrecDecl(current.Span.Start));
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex, SyncToOpItemBoundary);
            }
        }

        Expect("}");
        if (decls.Count == 0)
            diags.Error(name.Span, "LEVEL_EMPTY", "A level declares at least one operator.");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, name, [.. decls]);
    }

    private AstOPPrecDecl ParseOPPrecDecl(int start)
    {
        var fixity = interner.Get(current.TextId) switch
        {
            "@prefix" => AstOPFixity.Prefix,
            "@left" => AstOPFixity.Left,
            "@right" => AstOPFixity.Right,
            "@postfix" => AstOPFixity.Postfix,
            "@suffix" => AstOPFixity.Suffix,
            _ => throw new DiagRecoveryException("PARSE", "Expected @prefix, @left, @right, @postfix or @suffix")
        };

        current = tokenStream.Next();

        // `@over(name)`: in a leveled table, an infix operator that does not take a
        // left operand bound tighter than itself and looser than the named level
        // (RDPG-ANALYSIS-020(5)).
        AstIdentifier? over = null;
        if (Match("@over"))
        {
            if (fixity is not (AstOPFixity.Left or AstOPFixity.Right))
                throw new DiagRecoveryException("PARSE", "@over applies to @left and @right operators");
            Expect("(");
            over = AddIdentifier(ExpectPlainIdentifier());
            Expect(")");
            if (Check("@over"))
                throw new DiagRecoveryException("PARSE", "@over is given once");
        }

        Expect(":");
        var operators = new List<AstOPOperator> { ParseOPOperator(fixity) };
        while (Match(","))
        {
            operators.Add(ParseOPOperator(fixity));
        }

        Expect(";");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, fixity, [.. operators], over);
    }

    private AstOPOperator ParseOPOperator(AstOPFixity fixity)
    {
        var start = current.Span.Start;
        var opRef = ParseRef();
        AstRef? suffixRuleRef = null;

        if (fixity == AstOPFixity.Suffix && Match("->"))
        {
            suffixRuleRef = ParseRef();
        }
        else if (fixity != AstOPFixity.Suffix && Check("->"))
        {
            throw new DiagRecoveryException("PARSE", "Suffix mapping '->' is only valid for @suffix entries.");
        }

        var isVirtual = Match("@virtual");
        AstGuard? guard = null;
        if (Check("@guard"))
        {
            guard = ParseGuard();
        }

        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, opRef, suffixRuleRef, isVirtual, guard);
    }

    private AstGuard ParseGuard()
    {
        var start = current.Span.Start;
        Expect("@guard");
        return ParseGuardBody(start);
    }

    // `@limit(N) { expr }`, after `@guard` or inside `@when(`.
    private AstGuard ParseGuardBody(int start)
    {
        int? limit = null;
        if (Match("@limit"))
        {
            Expect("(");
            limit = Expect<NumberToken>().Value;
            Expect(")");
        }

        Expect("{");
        AstGuardExpr expr;
        try
        {
            expr = ParseGuardExpression();
        }
        catch (DiagRecoveryException ex)
        {
            Recover(ex, SyncToGuardExpressionBoundary);
            expr = CreateFallbackGuardExpr(start);
        }

        Expect("}");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, limit, expr);
    }

    private AstGuardAtomExpr CreateFallbackGuardExpr(int start)
    {
        var span = new SourceSpan(start, Math.Max(0, current.Span.Start - start));
        var atom = new AstGuardAtom(NextNodeId(), span, AstGuardAtomKind.Any, []);
        return new AstGuardAtomExpr(NextNodeId(), span, atom);
    }

    private AstGuardExpr ParseGuardExpression() => ParseGuardOr();

    private AstGuardExpr ParseGuardOr()
    {
        var start = current.Span.Start;
        var left = ParseGuardAnd();
        if (!Check("||"))
        {
            return left;
        }

        List<AstGuardExpr> exprs = [left];
        while (Match("||"))
        {
            exprs.Add(ParseGuardAnd());
        }

        var span = new SourceSpan(start, current.Span.Start - start);
        return new AstGuardOrExpr(NextNodeId(), span, [.. exprs]);
    }

    private AstGuardExpr ParseGuardAnd()
    {
        var start = current.Span.Start;
        var left = ParseGuardNot();
        if (!Check("&&"))
        {
            return left;
        }

        var exprs = new List<AstGuardExpr> { left };
        while (Match("&&"))
        {
            exprs.Add(ParseGuardNot());
        }

        var span = new SourceSpan(start, current.Span.Start - start);
        return new AstGuardAndExpr(NextNodeId(), span, [.. exprs]);
    }

    private AstGuardExpr ParseGuardNot()
    {
        var start = current.Span.Start;
        var notCount = 0;
        while (Match("!"))
        {
            notCount++;
        }

        var atom = ParseGuardAtomExpr();
        var result = atom;

        for (var i = 0; i < notCount; i++)
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            result = new AstGuardNotExpr(NextNodeId(), span, result);
        }

        return result;
    }

    private AstGuardExpr ParseGuardAtomExpr()
    {
        if (Match("("))
        {
            var expr = ParseGuardExpression();
            Expect(")");
            return expr;
        }

        if (Match("@split", out var splitToken))
        {
            var start = splitToken!.Span.Start;
            Expect("(");
            var modeToken = ExpectPlainIdentifier();
            var mode = AddIdentifier(modeToken);
            Expect(",");
            var child = ParseGuardExpression();
            Expect(")");
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstGuardSplitExpr(NextNodeId(), span, mode, child);
        }

        var atom = ParseGuardAtom();
        return new AstGuardAtomExpr(NextNodeId(), atom.Span, atom);
    }

    private AstGuardAtom ParseGuardAtom()
    {
        var start = current.Span.Start;
        if (Match("@newline"))
        {
            return new(NextNodeId(), new SourceSpan(start, current.Span.Start - start), AstGuardAtomKind.Newline, []);
        }

        AstGuardAtomKind kind;
        if (Match("@any"))
        {
            kind = AstGuardAtomKind.Any;
        }
        else if (Match("@sequence"))
        {
            kind = AstGuardAtomKind.Sequence;
        }
        else if (Match("@try"))
        {
            kind = AstGuardAtomKind.Try;
        }
        else
        {
            throw new DiagRecoveryException("PARSE", "Expected @any, @sequence, @try, or @newline");
        }

        Expect("(");
        var refs = new List<AstRef> { ParseGuardArg() };
        while (Match(","))
        {
            refs.Add(ParseGuardArg());
        }

        Expect(")");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, kind, [.. refs]);
    }

    private AstRef ParseGuardArg()
    {
        var start = current.Span.Start;
        if (!Match("("))
        {
            return ParseRef();
        }

        var expr = ParseLLExpression();
        Expect(")");
        return new AstGroupRef(NextNodeId(), new SourceSpan(start, current.Span.Start - start), expr);
    }

    private AstRuleDecl ParseRuleDecl()
    {
        var start = current.Span.Start;
        var nameToken = ExpectPlainIdentifier();
        var name = AddIdentifier(nameToken);

        var attrs = new List<AstAttr>();
        AstGuard? guard = null;
        while (Check("@start", "@op", "@first", "@recover", "@pattern", "@ll", "@split", "@virtual", "@sealed", "@expected", "@reject", "@attach", "@below", "@except", "@suffix", "@guard"))
        {
            if (Check("@guard"))
            {
                if (guard is not null)
                {
                    throw new DiagRecoveryException("PARSE", "A rule declares at most one @guard clause.");
                }

                guard = ParseGuard();
                continue;
            }

            attrs.Add(ParseAttr());
        }

        Expect("=");
        AstLLExpr? rhsExpr = null;
        if (!Check(";"))
        {
            rhsExpr = ParseLLExpression();
        }

        Expect(";");
        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, name, [.. attrs], rhsExpr, guard);
    }

    private AstAttr ParseAttr()
    {
        var start = current.Span.Start;
        var name = interner.Get(current.TextId) switch
        {
            "@start" => AstAttrName.Start,
            "@op" => AstAttrName.OP,
            "@first" => AstAttrName.First,
            "@recover" => AstAttrName.Recover,
            "@pattern" => AstAttrName.Pattern,
            "@ll" => AstAttrName.LL,
            "@split" => AstAttrName.Split,
            "@virtual" => AstAttrName.Virtual,
            "@sealed" => AstAttrName.Sealed,
            "@expected" => AstAttrName.Expected,
            "@reject" => AstAttrName.Reject,
            "@attach" => AstAttrName.Attach,
            "@below" => AstAttrName.Below,
            "@except" => AstAttrName.Except,
            "@suffix" => AstAttrName.Suffix,
            _ => throw new DiagRecoveryException("PARSE", "Expected attribute keyword")
        };

        current = tokenStream.Next();
        var args = new List<AstAttrArg>();
        if (Match("("))
        {
            if (!Check(")"))
            {
                args.Add(ParseAttrArg(name));
                while (Match(","))
                {
                    args.Add(ParseAttrArg(name));
                }
            }

            Expect(")");
        }

        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, name, [.. args]);
    }

    private AstAttrArg ParseAttrArg(AstAttrName attr)
    {
        var start = current.Span.Start;
        // An entry's `@suffix("?" -> Rule)` names its own production for a token suffix.
        if (attr == AstAttrName.Suffix)
        {
            var token = ParseRef();
            Expect("->");
            var rule = ParseRef();
            var mapSpan = new SourceSpan(start, current.Span.Start - start);
            return new AstSuffixMapAttrArg(NextNodeId(), mapSpan, token, rule);
        }

        if (Match<StringToken>(out var strToken))
        {
            var literal = AddStringLiteral(strToken!);
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstStringAttrArg(NextNodeId(), span, literal);
        }

        if (Match<NumberToken>(out var numToken))
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstIntAttrArg(NextNodeId(), span, numToken!.Value);
        }

        var reference = ParseRef();
        if (Check("->"))
            throw new DiagRecoveryException("PARSE", "A '->' mapping is written only in an entry's @suffix(...).");
        return new AstRefAttrArg(NextNodeId(), reference.Span, reference);
    }

    private AstLLExpr ParseLLExpression() => ParseAlternative();

    private AstLLExpr ParseAlternative()
    {
        var start = current.Span.Start;
        List<AstLLSeq> alts = [ParseSequence()];
        while (Match("|"))
        {
            alts.Add(ParseSequence());
        }

        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, [.. alts]);
    }

    private AstLLSeq ParseSequence()
    {
        var start = current.Span.Start;
        List<AstLLPrimary> items = [];

        if (IsPrimaryStart(current))
        {
            items.Add(ParsePrimary());
            while (Match(","))
            {
                items.Add(ParsePrimary());
            }
        }

        var span = new SourceSpan(start, current.Span.Start - start);
        return new(NextNodeId(), span, [.. items]);
    }

    private bool IsPrimaryStart(Token token)
        => token is IdentifierToken or StringToken || TokenIs(token, "(", "[", "{", "@split", "@when");

    private AstLLPrimary ParsePrimary()
    {
        var start = current.Span.Start;
        if (Match("@split"))
        {
            Expect("(");
            var modeToken = ExpectPlainIdentifier();
            var mode = AddIdentifier(modeToken);
            Expect(",");
            var expr = ParseLLExpression();
            Expect(")");
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstSplitPrimary(NextNodeId(), span, mode, expr);
        }

        if (Match("@when"))
        {
            Expect("(");
            var guard = ParseGuardBody(current.Span.Start);
            Expect(",");
            var expr = ParseLLExpression();
            Expect(")");
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstWhenPrimary(NextNodeId(), span, guard, expr);
        }

        if (Match("("))
        {
            var expr = ParseLLExpression();
            Expect(")");
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstGroupPrimary(NextNodeId(), span, expr);
        }

        if (Match("["))
        {
            var expr = ParseLLExpression();
            Expect("]");
            var guarded = Match("@guarded");
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstOptionalPrimary(NextNodeId(), span, expr, guarded);
        }

        if (Match("{"))
        {
            var expr = ParseLLExpression();
            Expect("}");
            var loopHint = Match("@loop");
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstRepeatPrimary(NextNodeId(), span, expr, loopHint);
        }

        var reference = ParseRef();
        return new AstRefPrimary(NextNodeId(), reference.Span, reference);
    }

    private AstRef ParseRef()
    {
        var start = current.Span.Start;
        if (MatchTokenIdentifier(out var tokToken))
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstTokenRef(NextNodeId(), span, AddIdentifier(tokToken!));
        }

        if (MatchRuleIdentifier(out var ruleToken))
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstRuleRef(NextNodeId(), span, AddIdentifier(ruleToken!));
        }

        if (MatchPlainIdentifier(out var idToken))
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstRuleRef(NextNodeId(), span, AddIdentifier(idToken!));
        }

        if (MatchPatternIdentifier(out var patToken))
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstPatternRef(NextNodeId(), span, AddIdentifier(patToken!));
        }

        if (Match<StringToken>(out var strToken))
        {
            var span = new SourceSpan(start, current.Span.Start - start);
            return new AstStringRef(NextNodeId(), span, AddStringLiteral(strToken!));
        }

        throw new DiagRecoveryException("PARSE", "Expected reference (token, rule, pattern, or string)");
    }

    private bool EndOfFile()
    {
        return current is EndOfFileToken;  
    }

    private bool Match<T>(out T? t)
    {
        if (current is T st)
        {
            t = st;
            current = tokenStream.Next();
            return true;
        }

        t = default;
        return false;
    }

    private bool Match(string text)
    {
        if (!Check(text))
        {
            return false;
        }

        current = tokenStream.Next();
        return true;
    }

    private bool Match(string text, out Token? t)
    {
        if (!Check(text))
        {
            t = default;
            return false;
        }

        t = current;
        current = tokenStream.Next();
        return true;
    }

    private bool MatchPlainIdentifier(out Token? t)
    {
        if (!IsPlainIdentifier(current))
        {
            t = default;
            return false;
        }

        t = current;
        current = tokenStream.Next();
        return true;
    }

    private bool MatchTokenIdentifier(out Token? t)
    {
        if (!IsPrefixedIdentifier(current, '$'))
        {
            t = default;
            return false;
        }

        t = current;
        current = tokenStream.Next();
        return true;
    }

    private bool MatchRuleIdentifier(out Token? t)
    {
        if (!IsPrefixedIdentifier(current, '#'))
        {
            t = default;
            return false;
        }

        t = current;
        current = tokenStream.Next();
        return true;
    }

    private bool MatchPatternIdentifier(out Token? t)
    {
        if (!IsPrefixedIdentifier(current, '%'))
        {
            t = default;
            return false;
        }

        t = current;
        current = tokenStream.Next();
        return true;
    }

    private T Expect<T>()
    {
        if (current is T t)
        {
            current = tokenStream.Next();
            return t;
        }

        var message = $"Expected {typeof(T).Name.Replace("Token", "Token").ToLowerInvariant()}, got '{interner.Get(current.TextId)}'";
        throw new DiagRecoveryException("PARSE", message);
    }

    private Token Expect(string text)
    {
        if (!Check(text))
        {
            var message = $"Expected '{text}', got '{interner.Get(current.TextId)}'";
            throw new DiagRecoveryException("PARSE", message);
        }

        var t = current;
        current = tokenStream.Next();
        return t;
    }

    private Token ExpectPlainIdentifier()
    {
        if (!IsPlainIdentifier(current))
        {
            throw new DiagRecoveryException("PARSE", $"Expected identifier, got '{interner.Get(current.TextId)}'");
        }

        var t = current;
        current = tokenStream.Next();
        return t;
    }

    public bool TokenIs(Token token, params string[] text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (interner.Intern(text[i]) == token.TextId)
            {
                return true;
            }
        }
        return false;
    }

    private bool Check(string text) => TokenIs(current, text);

    private bool Check(params string[] text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (Check(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsPlainIdentifier(Token token)
    {
        var text = interner.Get(token.TextId);
        return token is IdentifierToken 
                && text.Length > 0
                && text[0] is not ('$' or '#' or '%');
    }

    private bool IsPrefixedIdentifier(Token token, char prefix)
    {
        var text = interner.Get(token.TextId);
        return token is IdentifierToken
                && text.Length > 1
                && text[0] == prefix;
    }

    private AstIdentifier AddIdentifier(Token token)
    {
        return new AstIdentifier(NextNodeId(), token.Span, token.TextId);
    }

    private AstStringLiteral AddStringLiteral(Token token)
    {
        return new AstStringLiteral(NextNodeId(), token.Span, token.TextId);
    }

    private int NextNodeId() => nextNodeId++;

    private void Recover(DiagRecoveryException ex)
    {
        if (!diags.Error(current.Span, ex.Code, ex.Message))
        {
            SkipToEnd();
            return;
        }

        Sync();
    }

    private void Recover(DiagRecoveryException ex, Func<bool> sync)
    {
        if (!diags.Error(current.Span, ex.Code, ex.Message))
        {
            SkipToEnd();
            return;
        }

        if (!sync())
        {
            Sync();
        }
    }

    // Past the error cap nothing more is recorded or repaired. The caller's loop
    // must still end, so the rest of the file is passed over (RDPG-GRAMMAR-009(5)).
    private void SkipToEnd() => SyncUntil(_ => false);

    private bool SyncToTokenGroupBoundary()
    {
        return SyncUntil(token => IsPlainIdentifier(token) || TokenIs(token, "}") || EndOfFile());
    }

    private bool SyncToRuleBoundary()
    {
        return SyncUntil(token => TokenIs(token, ";", "}") || EndOfFile(), consumeSemicolon: true);
    }

    private bool SyncToSplitDeclBoundary()
    {
        return SyncUntil(token => TokenIs(token, ";", "}") || EndOfFile(), consumeSemicolon: true);
    }

    private bool SyncToOpItemBoundary()
    {
        return SyncUntil(token => TokenIs(token, "@prefix", "@left", "@right", "@postfix", "@suffix", "}") || EndOfFile(), consumeSemicolon: true);
    }

    private bool SyncToLevelBoundary()
    {
        return SyncUntil(token => TokenIs(token, "@level", "}") || EndOfFile());
    }

    private bool SyncToGuardExpressionBoundary()
    {
        return SyncUntil(token => TokenIs(token, "}") || EndOfFile());
    }

    private bool SyncUntil(Func<Token, bool> isBoundary, bool consumeSemicolon = false)
    {
        var advanced = false;
        while (!isBoundary(current) && !EndOfFile())
        {
            current = tokenStream.Next();
            advanced = true;
        }

        if (consumeSemicolon && TokenIs(current, ";"))
        {
            current = tokenStream.Next();
            advanced = true;
        }

        return advanced;
    }

    private void Sync()
    {
        while (!TokenIs(current, ";") && !TokenIs(current, "}") && !EndOfFile())
        {
            current = tokenStream.Next();
        }

        if (TokenIs(current, ";"))
        {
            current = tokenStream.Next();
        }
    }
}
