using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Core.Parsing;

// The `@lexer` block (RDPG-LEX-001 to RDPG-LEX-008).
public sealed partial class Parser
{
    private static readonly string[] LexAnnotationKeywords =
        ["@keywords", "@error", "@validate", "@push", "@pop", "@open", "@close", "@ahead", "@after", "@depth", "@bof"];

    private AstLexerBlock ParseLexerBlock(int start)
    {
        Expect("{");
        var decls = new List<AstLexDecl>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                decls.Add(ParseLexDecl());
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex, SyncToLexDeclBoundary);
            }
        }

        Expect("}");
        return new AstLexerBlock(NextNodeId(), SpanFrom(start), [.. decls]);
    }

    private AstLexDecl ParseLexDecl()
    {
        var start = current.Span.Start;
        if (Match("@class"))
        {
            return ParseLexClassDecl(start, isFragment: false);
        }

        if (Match("@fragment"))
        {
            return ParseLexClassDecl(start, isFragment: true);
        }

        if (Match("@tokenset"))
        {
            var name = AddIdentifier(ExpectPlainIdentifier());
            Expect("=");
            var items = new List<AstLexTokenSetItem> { ParseLexTokenSetItem() };
            while (Match(","))
            {
                items.Add(ParseLexTokenSetItem());
            }

            Expect(";");
            return new AstLexTokenSetDecl(NextNodeId(), SpanFrom(start), name, [.. items]);
        }

        if (Match("@newline"))
        {
            var expr = ParseLexExpression();
            Expect(";");
            return new AstLexNewlineDecl(NextNodeId(), SpanFrom(start), expr);
        }

        if (Match("@mode"))
        {
            return ParseLexModeDecl(start);
        }

        throw new DiagRecoveryException("PARSE", "Expected @class, @fragment, @tokenset, @newline, or @mode");
    }

    private AstLexClassDecl ParseLexClassDecl(int start, bool isFragment)
    {
        var name = AddIdentifier(ExpectPlainIdentifier());
        Expect("=");
        var expr = ParseLexExpression();
        Expect(";");
        return new AstLexClassDecl(NextNodeId(), SpanFrom(start), name, expr, isFragment);
    }

    private AstLexTokenSetItem ParseLexTokenSetItem()
    {
        var start = current.Span.Start;
        if (Match("@soft"))
        {
            Expect("(");
            var token = ParseLexTokenRef();
            Expect(")");
            return new AstLexTokenSetItem(NextNodeId(), SpanFrom(start), token, Soft: true);
        }

        return new AstLexTokenSetItem(NextNodeId(), SpanFrom(start), ParseLexTokenRef(), Soft: false);
    }

    private AstRef ParseLexTokenRef()
    {
        var start = current.Span.Start;
        if (MatchTokenIdentifier(out var tokenRef))
        {
            return new AstTokenRef(NextNodeId(), SpanFrom(start), AddIdentifier(tokenRef!));
        }

        if (Match<StringToken>(out var literal))
        {
            return new AstStringRef(NextNodeId(), SpanFrom(start), AddStringLiteral(literal!));
        }

        throw new DiagRecoveryException("PARSE", "Expected a token reference ($Name or \"spelling\")");
    }

    private AstLexModeDecl ParseLexModeDecl(int start)
    {
        var name = AddIdentifier(ExpectPlainIdentifier());
        AstIdentifier? parent = null;
        if (Match(":"))
        {
            parent = AddIdentifier(ExpectPlainIdentifier());
        }

        AstIdentifier? eof = null;
        if (Match("@eof"))
        {
            Expect("(");
            eof = AddIdentifier(ExpectPlainIdentifier());
            Expect(")");
        }

        Expect("{");
        var items = new List<AstLexModeItem>();
        while (!Check("}") && !EndOfFile())
        {
            try
            {
                items.Add(ParseLexModeItem());
            }
            catch (DiagRecoveryException ex)
            {
                Recover(ex, SyncToRuleBoundary);
            }
        }

        Expect("}");
        return new AstLexModeDecl(NextNodeId(), SpanFrom(start), name, parent, eof, [.. items]);
    }

    private AstLexModeItem ParseLexModeItem()
    {
        var start = current.Span.Start;
        if (Match("@trivia"))
        {
            Expect("{");
            var rules = new List<AstLexTriviaRule>();
            while (!Check("}") && !EndOfFile())
            {
                try
                {
                    var ruleStart = current.Span.Start;
                    var name = AddIdentifier(ExpectPlainIdentifier());
                    Expect("=");
                    var alternatives = ParseLexAlternatives();
                    Expect(";");
                    rules.Add(new AstLexTriviaRule(NextNodeId(), SpanFrom(ruleStart), name, alternatives));
                }
                catch (DiagRecoveryException ex)
                {
                    Recover(ex, SyncToRuleBoundary);
                }
            }

            Expect("}");
            return new AstLexTriviaBlock(NextNodeId(), SpanFrom(start), [.. rules]);
        }

        if (Match("@spellings"))
        {
            var groups = new List<AstIdentifier> { AddIdentifier(ExpectPlainIdentifier()) };
            while (Match(","))
            {
                groups.Add(AddIdentifier(ExpectPlainIdentifier()));
            }

            Expect(";");
            return new AstLexSpellingsDecl(NextNodeId(), SpanFrom(start), [.. groups]);
        }

        var target = ParseLexTokenRef();
        var annotations = ParseLexAnnotations();
        if (target is AstStringRef spelling && Match(";"))
        {
            return new AstLexSpellingAnnotation(NextNodeId(), SpanFrom(start), spelling.Literal, annotations);
        }

        Expect("=");
        var body = ParseLexAlternatives();
        Expect(";");
        return new AstLexTokenRule(NextNodeId(), SpanFrom(start), target, annotations, body);
    }

    // alternative { | alternative }, each an expression below `|` followed by
    // its annotations.
    private AstLexAlternative[] ParseLexAlternatives()
    {
        var alternatives = new List<AstLexAlternative>();
        do
        {
            var start = current.Span.Start;
            var expr = ParseLexDifference();
            var annotations = ParseLexAnnotations();
            alternatives.Add(new AstLexAlternative(NextNodeId(), SpanFrom(start), expr, annotations));
        }
        while (Match("|"));

        return [.. alternatives];
    }

    private AstLexAnnotation[] ParseLexAnnotations()
    {
        var annotations = new List<AstLexAnnotation>();
        while (Check(LexAnnotationKeywords))
        {
            annotations.Add(ParseLexAnnotation());
        }

        return [.. annotations];
    }

    private AstLexAnnotation ParseLexAnnotation()
    {
        var start = current.Span.Start;
        var keyword = interner.Get(current.TextId);
        current = tokenStream.Next();
        switch (keyword)
        {
            case "@keywords":
            {
                var groups = new List<AstIdentifier>();
                if (Match("("))
                {
                    groups.Add(AddIdentifier(ExpectPlainIdentifier()));
                    while (Match(","))
                    {
                        groups.Add(AddIdentifier(ExpectPlainIdentifier()));
                    }

                    Expect(")");
                }

                return new AstLexAnnotation(NextNodeId(), SpanFrom(start), AstLexAnnotationKind.Keywords, [.. groups]);
            }
            case "@error":
            case "@validate":
            case "@push":
            {
                Expect("(");
                var name = AddIdentifier(ExpectPlainIdentifier());
                Expect(")");
                var kind = keyword switch
                {
                    "@error" => AstLexAnnotationKind.Error,
                    "@validate" => AstLexAnnotationKind.Validate,
                    _ => AstLexAnnotationKind.Push,
                };
                return new AstLexAnnotation(NextNodeId(), SpanFrom(start), kind, [name]);
            }
            case "@ahead":
            {
                Expect("(");
                var negated = Match("!");
                var set = ParseLexExpression();
                Expect(")");
                return new AstLexAnnotation(NextNodeId(), SpanFrom(start), AstLexAnnotationKind.Ahead, [], negated, set);
            }
            case "@after":
            {
                Expect("(");
                var negated = Match("!");
                var name = AddIdentifier(ExpectPlainIdentifier());
                Expect(")");
                return new AstLexAnnotation(NextNodeId(), SpanFrom(start), AstLexAnnotationKind.After, [name], negated);
            }
            case "@depth":
            {
                Expect("(");
                var depth = Expect<NumberToken>().Value;
                Expect(")");
                return new AstLexAnnotation(NextNodeId(), SpanFrom(start), AstLexAnnotationKind.Depth, [], Number: depth);
            }
            default:
            {
                var kind = keyword switch
                {
                    "@pop" => AstLexAnnotationKind.Pop,
                    "@open" => AstLexAnnotationKind.Open,
                    "@close" => AstLexAnnotationKind.Close,
                    _ => AstLexAnnotationKind.Bof,
                };
                return new AstLexAnnotation(NextNodeId(), SpanFrom(start), kind, []);
            }
        }
    }

    // `|` binds loosest, then `-` (left-associative), then `,`; `~` binds
    // tightest (RDPG-LEX-002(2)).
    private AstLexExpr ParseLexExpression()
    {
        var start = current.Span.Start;
        var first = ParseLexDifference();
        if (!Check("|"))
        {
            return first;
        }

        var alternatives = new List<AstLexExpr> { first };
        while (Match("|"))
        {
            alternatives.Add(ParseLexDifference());
        }

        return new AstLexAltExpr(NextNodeId(), SpanFrom(start), [.. alternatives]);
    }

    private AstLexExpr ParseLexDifference()
    {
        var start = current.Span.Start;
        var left = ParseLexSequence();
        while (Match("-"))
        {
            var right = ParseLexSequence();
            left = new AstLexDiffExpr(NextNodeId(), SpanFrom(start), left, right);
        }

        return left;
    }

    private AstLexExpr ParseLexSequence()
    {
        var start = current.Span.Start;
        var first = ParseLexUnary();
        if (!Check(","))
        {
            return first;
        }

        var items = new List<AstLexExpr> { first };
        while (Match(","))
        {
            items.Add(ParseLexUnary());
        }

        return new AstLexSeqExpr(NextNodeId(), SpanFrom(start), [.. items]);
    }

    private AstLexExpr ParseLexUnary()
    {
        var start = current.Span.Start;
        if (Match("~"))
        {
            var operand = ParseLexUnary();
            return new AstLexNotExpr(NextNodeId(), SpanFrom(start), operand);
        }

        return ParseLexPrimary();
    }

    private AstLexExpr ParseLexPrimary()
    {
        var start = current.Span.Start;
        if (Match<StringToken>(out var literalToken))
        {
            var literal = AddStringLiteral(literalToken!);
            if (Match(".."))
            {
                var to = AddStringLiteral(Expect<StringToken>());
                return new AstLexRangeExpr(NextNodeId(), SpanFrom(start), literal, to);
            }

            return new AstLexStringExpr(NextNodeId(), SpanFrom(start), literal);
        }

        if (Match("("))
        {
            var inner = ParseLexExpression();
            Expect(")");
            return inner;
        }

        if (Match("["))
        {
            var inner = ParseLexExpression();
            Expect("]");
            return new AstLexOptionalExpr(NextNodeId(), SpanFrom(start), inner);
        }

        if (Match("{"))
        {
            var inner = ParseLexExpression();
            Expect("}");
            return new AstLexRepeatExpr(NextNodeId(), SpanFrom(start), inner);
        }

        if (Match("@unicode"))
        {
            Expect("(");
            var categories = new List<AstIdentifier> { AddIdentifier(ExpectPlainIdentifier()) };
            while (Match(","))
            {
                categories.Add(AddIdentifier(ExpectPlainIdentifier()));
            }

            Expect(")");
            return new AstLexUnicodeExpr(NextNodeId(), SpanFrom(start), [.. categories]);
        }

        if (Match("@property"))
        {
            Expect("(");
            var properties = new List<AstIdentifier> { AddIdentifier(ExpectPlainIdentifier()) };
            while (Match(","))
            {
                properties.Add(AddIdentifier(ExpectPlainIdentifier()));
            }

            Expect(")");
            return new AstLexPropertyExpr(NextNodeId(), SpanFrom(start), [.. properties]);
        }

        if (Match("@upto"))
        {
            Expect("(");
            var terminator = AddStringLiteral(Expect<StringToken>());
            Expect(")");
            return new AstLexUptoExpr(NextNodeId(), SpanFrom(start), terminator);
        }

        if (MatchPlainIdentifier(out var nameToken))
        {
            return interner.Get(nameToken!.TextId) == "Any"
                ? new AstLexAnyExpr(NextNodeId(), SpanFrom(start))
                : new AstLexNameExpr(NextNodeId(), SpanFrom(start), AddIdentifier(nameToken));
        }

        throw new DiagRecoveryException("PARSE", $"Expected a lexical expression, got '{interner.Get(current.TextId)}'");
    }

    private bool SyncToLexDeclBoundary() =>
        SyncUntil(token => TokenIs(token, "@class", "@fragment", "@tokenset", "@newline", "@mode", "}") || EndOfFile(), consumeSemicolon: true);

    private SourceSpan SpanFrom(int start) => new(start, current.Span.Start - start);
}
