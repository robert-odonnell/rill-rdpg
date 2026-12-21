using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public sealed class SymbolResolver(SymbolContext sym, IInterner interner, DiagSink diags)
{
    private static string StripPrefix(string text)
    {
        return text.Length > 0 && (text[0] == '$' || text[0] == '#' || text[0] == '%') ? text[1..] : text;
    }

    public TokenId ResolveTokenByName(int nameTextId, SourceSpan span)
    {
        var text = interner.Get(nameTextId);
        var strippedText = StripPrefix(text);
        var strippedTextId = interner.Intern(strippedText);
        
        if (sym.TokenByName.TryGetValue(strippedTextId, out var tok))
        {
            return tok;
        }
        
        diags.Error(span, "REF_UNK_TOKEN", $"Unknown token '{strippedText}'.");
        return default;
    }
    
    public TokenId ResolveTokenByLiteral(int litTextId, SourceSpan span)
    {
        if (sym.TokenByLiteral.TryGetValue(litTextId, out var tok))
        {
            return tok;
        }
        
        diags.Error(span, "REF_UNK_LIT", $"Unknown token literal \"{interner.Get(litTextId)}\".");
        return default;
    }

    public RuleId ResolveRuleGlobal(int nameTextId, SourceSpan span)
    {
        var text = interner.Get(nameTextId);
        var strippedText = StripPrefix(text);
        var strippedTextId = interner.Intern(strippedText);
        
        if (sym.GlobalRuleByName.TryGetValue(strippedTextId, out var rule))
        {
            return rule;
        }

        diags.Error(span, "REF_UNK_RULE", $"Unknown rule '#{strippedText}'.");
        return default;
    }

    public PatternId ResolvePattern(OPSpecId spec, int nameTextId, SourceSpan span)
    {
        var text = interner.Get(nameTextId);
        var strippedText = StripPrefix(text);
        var strippedTextId = interner.Intern(strippedText);
        
        if (sym.PatternByName.TryGetValue((spec, strippedTextId), out var pid))
        {
            return pid;
        }

        diags.Error(span, "REF_UNK_PAT", spec.Value < 0
            ? $"Unknown pattern '%{strippedText}': a guard outside an operator entry has no patterns."
            : $"Unknown pattern '%{strippedText}': no @pattern rule or virtual suffix of this entry's table has that name.");
        return default;
    }

    public SplitModeId ResolveSplitMode(int nameTextId, SourceSpan span)
    {
        var text = interner.Get(nameTextId);
        var strippedText = StripPrefix(text);
        var strippedTextId = interner.Intern(strippedText);

        if (sym.SplitModeByName.TryGetValue(strippedTextId, out var splitMode))
        {
            return splitMode;
        }

        diags.Error(span, "SPLIT_MODE_UNK", $"Unknown split mode '{strippedText}'.");
        return new SplitModeId(-1);
    }
}
