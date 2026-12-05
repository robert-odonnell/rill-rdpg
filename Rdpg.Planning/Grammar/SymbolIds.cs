using Rdpg.Core.Ast;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public readonly record struct TokenId(int Value);
public readonly record struct RuleId(int Value);
public readonly record struct PatternId(int Value);
public readonly record struct OPSpecId(int Value);
public readonly record struct SplitModeId(int Value);
public enum RuleScope : byte { GlobalLL, OPLocal }
public readonly record struct TokenSymbol(TokenId Id, int GroupNameTextId, AstTokenKey Key, int KindNameTextId, SourceSpan Span);
// `Synthetic` marks a rule rdpg made for a group, option or repetition, as
// against one the grammar declares.
public readonly record struct RuleSymbol(RuleId Id, int NameTextId, RuleScope Scope, OPSpecId OPScope, SourceSpan Span, bool Synthetic = false);
public readonly record struct PatternSymbol(PatternId Id, int NameTextId, OPSpecId OPScope, RuleId BackingRule, SourceSpan Span);
public readonly record struct OPSpecSymbol(OPSpecId Id, int TargetRuleNameTextId, SourceSpan Span);
public readonly record struct SplitModeSymbol(SplitModeId Id, int NameTextId, SourceSpan Span);
