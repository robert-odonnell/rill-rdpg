using System.Runtime.InteropServices;

namespace Rdpg.Runtime;

// The base class of every generated lexer (RDPG-LEX-017). It interprets the
// tables its subclass carries: a trivia phase, then a token phase, each the
// longest match over one mode's DFA, then the winning alternative's actions.
public abstract class Lexer
{
    private readonly ReadOnlyMemory<char> text;
    private readonly LexerTables tables;
    private readonly List<LexError> errors = [];
    private Frame[] frames = new Frame[8];
    private int frameCount = 1;
    private int position;
    private int validationEnd = -1;
    private int previous = -1;
    private bool ended;

    protected Lexer(ReadOnlyMemory<char> text, LexerTables tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        this.text = text;
        this.tables = tables;
    }

    // Every error found so far, in the order found.
    public IReadOnlyList<LexError> Errors => errors;

    public int Position => position;

    protected int SourceLength => text.Length;

    // @validate runs only for the winning token, before advancing or changing
    // modes. Without a host override the token is diagnosed as for @error,
    // preserving the total scanner contract (RDPG-LEX-017(2)).
#pragma implements RDPG-LEX-018(3)
    protected virtual void Validate(ushort code, ReadOnlySpan<char> token, int start) =>
        errors.Add(new LexError(code, start, token.Length) { RequiresValidator = true });

    // A validator may report absolute subspans, including insertion points.

    protected void ReportError(ushort code, int start, int length)
    {
        if (validationEnd < 0)
            throw new InvalidOperationException("Only a token validator can report an error.");
        if (code == 0)
            throw new ArgumentOutOfRangeException(nameof(code));
        if (start < position || start > validationEnd)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > validationEnd - start)
            throw new ArgumentOutOfRangeException(nameof(length));

        errors.Add(new LexError(code, start, length));
    }

    // Start a fresh scanner at a language-selected lexical goal. Mode ids
    // are the zero-based indices of the grammar's @mode declarations.
#pragma implements RDPG-LEX-019(1), RDPG-LEX-019(3)
    public void StartInMode(ushort mode, int start)
    {
        if (mode >= tables.Modes.Length)
            throw new ArgumentOutOfRangeException(nameof(mode));
        if (start < 0 || start > text.Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (previous >= 0 || position != 0 || ended)
            throw new InvalidOperationException("Only a fresh lexer can select its starting mode.");
        frames[0] = new Frame(mode, 0);
        position = start;
    }

    // A language adapter can finish a token under a different lexical goal
    // (e.g. rescan a slash as a regular expression). Keep the enclosing mode
    // and brace depth, and make @after see the resulting token. The adapter
    // owns diagnostics and trivia in the range it consumes.
#pragma implements RDPG-LEX-019(2), RDPG-LEX-019(3)
    public void ResumeAfter(int end, ushort kind)
    {
        if (end < position || end > text.Length)
            throw new ArgumentOutOfRangeException(nameof(end));
        if (kind >= tables.TokenCount || kind == tables.EndOfInput)
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (ended)
            throw new InvalidOperationException("Cannot resume a lexer after end of input.");
        position = end;
        previous = kind;
    }

    // The next token. At the end of the text this is EndOfInput, every time.
    public LexToken Next()
    {
        var span = text.Span;
        var newline = SkipTrivia(span);
        if (position >= span.Length)
            return End(span.Length, newline);

        var start = position;
        var length = Scan(span, tables.Modes[frames[frameCount - 1].Mode].Tokens, out var winner);
        if (length == 0)
        {
            // RDPG-LEX-012(3): one code point, a surrogate pair counting as one.
            length = char.IsHighSurrogate(span[start]) && start + 1 < span.Length && char.IsLowSurrogate(span[start + 1]) ? 2 : 1;
            position += length;
            errors.Add(new LexError(LexerTables.InvalidCharacter, start, length));
            previous = tables.Error;
            return new LexToken(tables.Error, start, length, newline, LexerTables.InvalidCharacter);
        }

        ref readonly var alternative = ref tables.Alternatives[winner];
        var kind = alternative.Kind;
        if (alternative.Keywords >= 0)
        {
            var keyword = Keyword(alternative.Keywords, span.Slice(start, length));
            if (keyword >= 0)
                kind = (ushort)keyword;
        }

        var before = errors.Count;
#pragma implements RDPG-LEX-018(1)
        if (alternative.Validation != 0)
        {
            validationEnd = start + length;
            try
            {
                Validate(alternative.Validation, span.Slice(start, length), start);
            }
            finally
            {
                validationEnd = -1;
            }
        }
        if (alternative.Error != 0)
            errors.Add(new LexError(alternative.Error, start, length));

        position += length;
        if (alternative.Actions is { } actions)
            Run(actions);

        previous = kind;
        return new LexToken(kind, start, length, newline, errors.Count > before ? errors[before].Code : (ushort)0);
    }

    // Lexes the rest of the text, through EndOfInput.
    public TokenBuffer Tokenize()
    {
        var tokens = new List<LexToken>();
        LexToken token;
        do
        {
            token = Next();
            tokens.Add(token);
        }
        while (token.Kind != tables.EndOfInput);

        return new TokenBuffer(CollectionsMarshal.AsSpan(tokens), tables.EndOfInput);
    }

    // The kind a keyword set gives `text`, or -1 when it is none of its words.
    // A generated lexer overrides this with a switch over the spellings.
    protected virtual int Keyword(int keywordSet, ReadOnlySpan<char> text) => -1;

    // RDPG-LEX-010(1), RDPG-LEX-015: skips trivia, reporting whether it held a
    // line break.
    private bool SkipTrivia(ReadOnlySpan<char> span)
    {
        var newline = false;
        while (position < span.Length)
        {
            var start = tables.Modes[frames[frameCount - 1].Mode].Trivia;
            if (start == 0)
                break;

            var length = Scan(span, start, out var winner);
            if (length == 0)
                break;

            var error = tables.Alternatives[winner].Error;
            if (error != 0)
                errors.Add(new LexError(error, position, length));
            if (!newline && tables.HasNewline)
            {
                foreach (var unit in span.Slice(position, length))
                {
                    if (tables.IsNewline(unit))
                    {
                        newline = true;
                        break;
                    }
                }
            }

            position += length;
        }

        return newline;
    }

    // RDPG-LEX-010(4): each open frame whose mode declares @eof reports its
    // error once, innermost first.
    private LexToken End(int end, bool newline)
    {
        if (!ended)
        {
            ended = true;
            for (var frame = frameCount - 1; frame >= 0; frame--)
            {
                var code = tables.Modes[frames[frame].Mode].EofError;
                if (code != 0)
                    errors.Add(new LexError(code, end, 0));
            }
        }

        return new LexToken(tables.EndOfInput, end, 0, newline);
    }

    // RDPG-LEX-012(1): the longest length at which an accepted alternative's
    // conditions hold; that state's first such alternative wins.
    private int Scan(ReadOnlySpan<char> span, int state, out int winner)
    {
        winner = -1;
        var best = 0;
        var classCount = tables.ClassCount;
        var transitions = tables.Transitions;
        var winners = tables.StateWinners;
        var ascii = tables.AsciiClasses;
        for (var index = position; index < span.Length;)
        {
            var unit = span[index];
            state = transitions[state * classCount + (unit < 128 ? ascii[unit] : tables.ClassAbove(unit))];
            if (state == 0)
                break;

            index++;
            var stateWinner = winners[state];
            if (stateWinner >= 0)
            {
                best = index - position;
                winner = stateWinner;
            }
            else if (stateWinner == LexerTables.Conditional)
            {
                var accepted = FirstHolding(state, span, index);
                if (accepted >= 0)
                {
                    best = index - position;
                    winner = accepted;
                }
            }
        }

        return best;
    }

    // The first alternative the state accepts whose conditions hold, or -1.
    private int FirstHolding(int state, ReadOnlySpan<char> span, int end)
    {
        var offsets = tables.AcceptOffsets;
        var accepts = tables.Accepts;
        for (var entry = offsets[state]; entry < offsets[state + 1]; entry++)
        {
            if (Holds(in tables.Alternatives[accepts[entry]], span, end))
                return accepts[entry];
        }

        return -1;
    }

    // RDPG-LEX-011.
    private bool Holds(in LexAlternative alternative, ReadOnlySpan<char> span, int end)
    {
        if (alternative.Ahead >= 0)
        {
            var inSet = end < span.Length && tables.InAhead(alternative.Ahead, span[end]);
            if (inSet == ((alternative.Conditions & LexConditions.NotAhead) != 0))
                return false;
        }

        if (alternative.After >= 0)
        {
            var inSet = previous >= 0 && tables.InAfter(alternative.After, previous);
            if (inSet == ((alternative.Conditions & LexConditions.NotAfter) != 0))
                return false;
        }

        if ((alternative.Conditions & LexConditions.DepthZero) != 0 && frames[frameCount - 1].Depth != 0)
            return false;

        return (alternative.Conditions & LexConditions.Bof) == 0 || position == 0;
    }

    // RDPG-LEX-009(2).
    private void Run(ushort[] actions)
    {
        foreach (var action in actions)
        {
            switch (action)
            {
                case LexActions.Pop:
                    if (frameCount > 1)
                        frameCount--;
                    break;
                case LexActions.Open:
                    frames[frameCount - 1].Depth++;
                    break;
                case LexActions.Close:
                    if (frames[frameCount - 1].Depth > 0)
                        frames[frameCount - 1].Depth--;
                    break;
                default:
                    if (frameCount == frames.Length)
                        Array.Resize(ref frames, frames.Length * 2);
                    frames[frameCount++] = new Frame(action, 0);
                    break;
            }
        }
    }

    private record struct Frame(ushort Mode, int Depth);
}
