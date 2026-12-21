namespace Rdpg.Core.Emit;

// The tables of a generated lexer (RDPG-LEX-016), ready to render. State 0 of
// Transitions is the dead state; state s's row starts at s * ClassCount.
public sealed record EmitLexer(
    int ErrorTokenId,
    IReadOnlyList<string> ErrorCodes,
    IReadOnlyList<int> AsciiClasses,
    IReadOnlyList<EmitLexClassRange> Ranges,
    int ClassCount,
    IReadOnlyList<int> Transitions,
    IReadOnlyList<int> AcceptOffsets,
    IReadOnlyList<int> Accepts,
    IReadOnlyList<EmitLexAlternative> Alternatives,
    IReadOnlyList<EmitLexMode> Modes,
    IReadOnlyList<IReadOnlyList<int>> AheadSets,
    IReadOnlyList<IReadOnlyList<int>> AfterSets,
    IReadOnlyList<int>? NewlineClasses,
    IReadOnlyList<IReadOnlyList<EmitLexKeyword>> KeywordSets,
    int? UnicodeDataVersion) : EmitSection;

// Code units Low..High (above ASCII) are in class Class.
public sealed record EmitLexClassRange(int Low, int High, int Class);

// One alternative as the runtime sees it. TokenId is -1 for trivia; Error is
// an index into the error enum (0 for none); KeywordSet, Ahead, and After are
// -1 when absent. Actions are encoded as the runtime's LexActions.
public sealed record EmitLexAlternative(
    int TokenId,
    int Error,
    int KeywordSet,
    int Ahead,
    bool AheadNegated,
    int After,
    bool AfterNegated,
    bool DepthZero,
    bool Bof,
    IReadOnlyList<EmitLexAction> Actions)
{
    public int Validation { get; init; }
}

public enum EmitLexActionKind : byte { Push, Pop, Open, Close }

public sealed record EmitLexAction(EmitLexActionKind Kind, int Mode = -1);

// A mode's trivia and token start states (0 when it has none) and its @eof
// error (0 for none).
public sealed record EmitLexMode(string Name, int TriviaStart, int TokenStart, int EofError);

public sealed record EmitLexKeyword(string Spelling, int TokenId);
