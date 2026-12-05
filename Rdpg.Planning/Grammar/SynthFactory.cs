using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public enum SynthKind : byte { Group, Optional, Repeat }

public readonly record struct SynthKey(
    RuleId OwnerRule,
    SynthKind Kind,
    int SourceNodeId
);

public sealed class SynthFactory(IInterner interner, GrammarModel lp)
{
    private readonly Dictionary<SynthKey, RuleId> map = [];
    private int counter;

    public RuleId GetOrCreateSynth(
        RuleId owner,
        int ownerNameTextId,
        SynthKind kind,
        int sourceNodeId,
        SourceSpan span,
        RuleScope scope,
        OPSpecId opScope)
    {
        var key = new SynthKey(owner, kind, sourceNodeId);
        if (map.TryGetValue(key, out var existing))
        {
            return existing;
        }

        // RDPG-ANALYSIS-012: reject mutations before allocating or interning a name.
        var builder = lp.CreateBuilder();
        var kindTxt = kind switch
        {
            SynthKind.Group => "grp",
            SynthKind.Optional => "opt",
            SynthKind.Repeat => "rep",
            _ => "syn"
        };

        // Build name text (yes, this creates a string; you can use a stackalloc builder if you care)
        var name = $"__syn_{interner.Get(ownerNameTextId)}_{kindTxt}_{counter++}";
        var nameTextId = interner.Intern(name);

        var id = builder.AddSyntheticRule(nameTextId, scope, opScope, span);

        map[key] = id;
        return id;
    }
}


