namespace Rdpg.Runtime;

// Optional evidence from an inspection-enabled generated parser. Trial decisions
// are speculative and must never be counted as committed production coverage.
public readonly record struct ParseObservation(
    string Kind, int Rule, int Alternative, int Guard, bool Result,
    bool Speculative, TokenEvent At);

public interface IParseObserver
{
    void Observe(in ParseObservation observation);
}
