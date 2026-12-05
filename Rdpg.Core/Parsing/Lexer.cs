using Rdpg.Core.Diag;
using Rdpg.Core.Text;
using System.Globalization;

namespace Rdpg.Core.Parsing;

public interface ILexer
{
    Token Next();
}

public interface ITokenStream
{
    Token Peek(int k = 0);
    Token Next();
    IMark Mark();
}

public interface IMark : IDisposable
{
    void Commit();
}

public sealed class Lexer(ReadOnlyMemory<char> source, IInterner interner) : ILexer
{
    private int position;
    private int tokenStart;

    // A lexical error is a DiagRecoveryException carrying the span of the
    // text it rejects; the text is consumed, so the next call goes on after
    // it (RDPG-GRAMMAR-002(5)).
    public Token Next()
    {
        tokenStart = position;
        try
        {
            return NextToken();
        }
        catch (DiagRecoveryException ex) when (ex.Span is null)
        {
            throw new DiagRecoveryException(ex.Code, ex.Message) { Span = new(tokenStart, position - tokenStart) };
        }
    }

    private Token NextToken()
    {
        var span = source.Span;
        SkipTrivia();
        tokenStart = position;

        if (position >= span.Length)
        {
            return new EndOfFileToken(new(position, 0));
        }

        var start = position;
        var c = span[position++];

        return c switch
        {
            '-' => Peek(0) == '>' ? Create(start, 2) : Create(start, 1),
            '.' => Peek(0) == '.' ? Create(start, 2) : throw new DiagRecoveryException("LEX", $"Unexpected character '{c}'"),
            '~' => Create(start, 1),
            '&' => Peek(0) == '&' ? Create(start, 2) : throw new DiagRecoveryException("LEX", $"Unexpected character '{c}'"),
            '|' => Peek(0) == '|' ? Create(start, 2) : Create(start, 1),
            '=' or '!' or ',' or ':' or ';' or '(' or ')' or '[' or ']' or '{' or '}' => Create(start, 1),
            '$' or '#' or '%' or '@' => ReadIdentifier(start, requireSuffix: true),
            '"' or '\'' => ReadString(c, start),
            _ => IsIdentifierStart(c) ? ReadIdentifier(start)
               : char.IsDigit(c) ? ReadNumber(start)
               : throw new DiagRecoveryException("LEX", $"Unexpected character '{c}'"),
        };

        Token Create(int s, int len)
        {
            position += len - 1;
            string t = source.Span.Slice(s, len).ToString();
            return new SymbolToken(new(s, len), interner.Intern(t));
        }
    }

    private Token ReadIdentifier(int start, bool requireSuffix = false)
    {
        var span = source.Span;
        var identStart = position;

        while (position < span.Length && IsIdentifierPart(span[position]))
        {
            position++;
        }

        if (requireSuffix && position == identStart)
        {
            var prefix = source.Span[start];
            throw new DiagRecoveryException("LEX", $"Expected identifier after '{prefix}'");
        }

        return CreateIdentifierToken(start, position - start);
    }

    private Token ReadNumber(int start)
    {
        var span = source.Span;
        while (position < span.Length && char.IsDigit(span[position]))
        {
            position++;
        }

        return CreateNumberToken(start, position - start);
    }

    // A string denotes its decoded text (RDPG-GRAMMAR-002(4)). Its token's text
    // is that text between double quotes, whichever quote the source used, so
    // 'a' and "a" are one string.
    private Token ReadString(char quote, int start)
    {
        var span = source.Span;
        var text = new StringBuilder();

        while (position < span.Length)
        {
            var c = span[position++];
            if (c == quote)
            {
                return new StringToken(new(start, position - start), interner.Intern("\"" + text + "\""));
            }

            if (c != '\\')
            {
                text.Append(c);
                continue;
            }

            if (position >= span.Length)
            {
                throw new DiagRecoveryException("LEX", "Unterminated escape");
            }

            var escape = span[position++];
            switch (escape)
            {
                case '\\' or '\'' or '"': text.Append(escape); break;
                case 'n': text.Append('\n'); break;
                case 'r': text.Append('\r'); break;
                case 't': text.Append('\t'); break;
                case 'f': text.Append('\f'); break;
                case 'v': text.Append('\v'); break;
                case '0': text.Append('\0'); break;
                case 'u': ReadCodePointEscape(text); break;
                default: throw new DiagRecoveryException("LEX", $"Unknown escape '\\{escape}'");
            }
        }

        throw new DiagRecoveryException("LEX", "Unterminated string literal");
    }

    // `\u{H...}`: one to six hex digits naming a code point up to 10FFFF. A
    // surrogate code point stands for that one code unit.
    private void ReadCodePointEscape(StringBuilder text)
    {
        var span = source.Span;
        if (position >= span.Length || span[position] != '{')
        {
            throw new DiagRecoveryException("LEX", "Expected '{' after '\\u'");
        }

        var digitsStart = ++position;
        while (position < span.Length && char.IsAsciiHexDigit(span[position]))
        {
            position++;
        }

        var digits = span[digitsStart..position];
        if (digits.Length is 0 or > 6 || position >= span.Length || span[position] != '}')
        {
            throw new DiagRecoveryException("LEX", "A '\\u{...}' escape takes one to six hex digits and a closing '}'");
        }

        position++;
        var codePoint = int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        if (codePoint > 0x10FFFF)
        {
            throw new DiagRecoveryException("LEX", "A '\\u{...}' escape names a code point above 10FFFF");
        }

        if (codePoint is >= 0xD800 and <= 0xDFFF)
        {
            text.Append((char)codePoint);
        }
        else
        {
            text.Append(char.ConvertFromUtf32(codePoint));
        }
    }

    private void SkipTrivia()
    {
        var span = source.Span;

        while (position < span.Length)
        {
            var c = span[position];

            if (char.IsWhiteSpace(c))
            {
                position++;
                continue;
            }

            if (c == '/' && Peek(1) == '/')
            {
                position += 2;
                while (position < span.Length && span[position] != '\n')
                {
                    position++;
                }

                continue;
            }

            if (c == '/' && Peek(1) == '*')
            {
                position += 2;
                while (position < span.Length)
                {
                    if (span[position] == '*' && Peek(1) == '/')
                    {
                        position += 2;
                        break;
                    }
                    position++;
                }

                continue;
            }

            break;
        }
    }

    private Token CreateNumberToken(int start, int length)
    {
        var text = source.Span.Slice(start, length);
        if (!int.TryParse(text.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            throw new DiagRecoveryException("LEX", $"The number {text.ToString()} is larger than {int.MaxValue}");
        }

        return new NumberToken(new(start, length), interner.Intern(text), value);
    }

    private Token CreateIdentifierToken(int start, int length)
    {
        return new IdentifierToken(new(start, length), interner.Intern(source.Span.Slice(start, length)));
    }
    
    private Token CreateSymbolToken(int start, int length)
    {
        return new SymbolToken(new(start, length), interner.Intern(source.Span.Slice(start, length)));
    }

    private char Peek(int offset)
    {
        var span = source.Span;
        var index = position + offset;
        return index >= 0 && index < span.Length ? span[index] : '\0';
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';
    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
}

// Buffers the lexer's tokens for lookahead and marks. Given a sink, it
// reports each lexical error there and keeps lexing, so a grammar parse
// always runs to the end of the text (RDPG-GRAMMAR-002(5)); without one, the
// error propagates to the caller.
public sealed class TokenStream(ILexer lexer, DiagSink? diags = null) : ITokenStream
{
    private readonly List<Token> buffer = [];
    private readonly Stack<int> marks = [];

    private int position;

    public Token Peek(int k = 0)
    {
        EnsureBuffered(position + k);
        return buffer[position + k];
    }

    public Token Next()
    {
        EnsureBuffered(position);
        return buffer[position++];
    }

    public IMark Mark()
    {
        marks.Push(position);
        return new DisposableMark(this, position);
    }

    private void EnsureBuffered(int index)
    {
        while (buffer.Count <= index)
        {
            Token token;
            try
            {
                token = lexer.Next();
            }
            catch (DiagRecoveryException ex) when (diags is not null)
            {
                diags.Error(ex.Span ?? default, ex.Code, ex.Message);
                continue;
            }

            buffer.Add(token);
            if (token is EndOfFileToken)
            {
                break;
            }
        }
    }

    private void RewindTo(int mark)
    {
        position = mark;
    }

    private void Commit(int mark)
    {
        if (marks.Count == 0 || marks.Peek() != mark)
        {
            throw new InvalidOperationException("Commit order violation.");
        }

        marks.Pop();
        if (marks.Count == 0 && position > 0)
        {
            buffer.RemoveRange(0, position);
            position = 0;
        }
    }

    private sealed class DisposableMark(TokenStream stream, int start) : IMark
    {
        private bool committed;
        private bool disposed;

        public void Commit()
        {
            ObjectDisposedException.ThrowIf(disposed, typeof(DisposableMark));
            if (committed)
            {
                throw new InvalidOperationException("Mark already committed.");
            }

            stream.Commit(start);
            committed = true;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (!committed)
            {
                stream.RewindTo(start);
                if (stream.marks.Count == 0 || stream.marks.Peek() != start)
                {
                    throw new InvalidOperationException("Dispose order violation.");
                }

                stream.marks.Pop();
            }
        }
    }
}
