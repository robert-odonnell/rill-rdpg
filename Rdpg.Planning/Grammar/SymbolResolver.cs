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

        // A rule declared inside an @op block is reachable by name from anywhere
        // else, so long as only one @op block declares that name.
        var opLocal = sym.OPLocalRuleByName
            .Where(entry => entry.Key.Item2 == strippedTextId)
            .Select(entry => entry.Value)
            .ToList();
        if (opLocal.Count == 1)
        {
            return opLocal[0];
        }

        if (opLocal.Count > 1)
        {
            diags.Error(span, "REF_AMBIG_RULE", $"Rule '#{strippedText}' is declared in more than one @op block; name it from inside the block that owns it.");
            return default;
        }

        diags.Error(span, "REF_UNK_RULE", $"Unknown rule '#{strippedText}'.");
        return default;
    }

    public RuleId ResolveRuleInOPScope(OPSpecId spec, int nameTextId, SourceSpan span)
    {
        // `#Name` and a bare `Name` are the same reference (RDPG-GRAMMAR-005(1)).
        var strippedText = StripPrefix(interner.Get(nameTextId));
        var strippedTextId = interner.Intern(strippedText);

        if (sym.OPLocalRuleByName.TryGetValue((spec, strippedTextId), out var local))
        {
            return local;
        }

        if (sym.GlobalRuleByName.TryGetValue(strippedTextId, out var global))
        {
            return global;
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

        diags.Error(span, "REF_UNK_PAT", $"Unknown pattern '%{strippedText}' in this @op block.");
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
