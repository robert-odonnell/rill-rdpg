using Rdpg.Core.Text;

namespace Rdpg.Core.Diag;

public sealed class DiagSink(int errorLimit = 255, int warningLimit = 255, bool throwOnLimit = true)
{
    private int errors;
    private int warnings;

    public readonly List<Diag> Items = [];

    public bool Error(SourceSpan span, string code, string message)
    {
        if (errors >= errorLimit)
        {
            if (throwOnLimit)
            {
                throw new DiagException("Too many errors", Items);
            }

            return false;
        }

        Items.Add(new(span, DiagSeverity.Error, code, message));
        errors++;
        return true;

    }

    public bool Warn(SourceSpan span, string code, string message)
    {
        if (warnings >= warningLimit)
        {
            if (throwOnLimit)
            {
                throw new DiagException("Too many warnings", Items);
            }

            return false;
        }

        Items.Add(new(span, DiagSeverity.Warn, code, message));
        warnings++;
        return true;
    }
}

public enum DiagSeverity : byte { Info, Warn, Error }

public readonly record struct Diag(SourceSpan Span, DiagSeverity Severity, string Code, string Message);

public sealed class DiagRecoveryException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;

    // The text the error is about, when the thrower knows it; the grammar
    // lexer always does.
    public SourceSpan? Span { get; init; }
}

public sealed class DiagException(string message, IEnumerable<Diag> items) : Exception(message)
{
    public Diag[] Items { get; } = [..items];

    public override string Message => $"{base.Message}\n{string.Join("\n", Items.Select(x => x.Message))}";
}
