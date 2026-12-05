using Rdpg.Core.Text;

namespace Rdpg.Core.Parsing; 

//public enum TokenKind
//{
//    EndOfFile,
//    Identifier,
//    Number,
//    String
//}

public abstract record Token(SourceSpan Span, int TextId);
public record EndOfFileToken(SourceSpan Span) : Token(Span, 0);
public record NumberToken(SourceSpan Span, int TextId, int Value) : Token(Span, TextId);
public record StringToken(SourceSpan Span, int TextId) : Token(Span, TextId);
public record IdentifierToken(SourceSpan Span, int TextId) : Token(Span, TextId);
public record SymbolToken(SourceSpan Span, int TextId) : Token(Span, TextId);
