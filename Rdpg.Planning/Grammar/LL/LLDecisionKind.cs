namespace Rdpg.Planning.Grammar.LL;

public enum LLDecisionKind : byte
{
    Switch, 
    PeekK, 
    GuardedOptional, 
    Guarded, 
    Fallback, 
    Error
}
