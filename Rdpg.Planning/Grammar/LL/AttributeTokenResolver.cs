using Rdpg.Core.Ast;
using Rdpg.Core.Diag;

namespace Rdpg.Planning.Grammar.LL;

public sealed class AttributeTokenResolver(SymbolResolver resolver, DiagSink diags)
{
    public bool TryResolveAttrToken(AstAttrArg arg, string attrName, string errorCode, out TokenId tok)
    {
        tok = default;

        switch (arg)
        {
            case AstStringAttrArg stringArg:
                tok = resolver.ResolveTokenByLiteral(stringArg.Value.TextId, arg.Span);
                return tok.Value != 0;

            case AstRefAttrArg refArg:
                switch (refArg.Ref)
                {
                    case AstTokenRef tokenRef:
                        tok = resolver.ResolveTokenByName(tokenRef.Identifier.TextId, tokenRef.Span);
                        return tok.Value != 0;

                    case AstStringRef stringRef:
                        tok = resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span);
                        return tok.Value != 0;

                    default:
                        diags.Error(arg.Span, errorCode, $"{attrName} expects token reference or string literal.");
                        return false;
                }

            default:
                diags.Error(arg.Span, errorCode, $"{attrName} expects token reference or string literal.");
                return false;
        }
    }
}
