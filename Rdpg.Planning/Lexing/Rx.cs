namespace Rdpg.Planning.Lexing;

// A resolved lexical expression: names, strings, ranges, `~`, `Any`,
// `@unicode`, and `@upto` are gone, leaving sets of code units and the regular
// operators (RDPG-LEX-002).
public abstract record Rx
{
    public static Rx Empty { get; } = new RxSeq([]);

    // Whether the expression matches the empty string.
    public abstract bool Nullable { get; }

    // The code units the expression matches when it matches only single code
    // units; otherwise null.
    public abstract CodeUnitSet? AsSet();

    public static Rx Text(string text) =>
        text.Length == 1 ? new RxSet(CodeUnitSet.Of(text[0])) : new RxSeq([.. text.Select(unit => (Rx)new RxSet(CodeUnitSet.Of(unit)))]);
}

public sealed record RxSet(CodeUnitSet Set) : Rx
{
    public override bool Nullable => false;

    public override CodeUnitSet AsSet() => Set;
}

public sealed record RxSeq(IReadOnlyList<Rx> Items) : Rx
{
    public override bool Nullable => Items.All(item => item.Nullable);

    public override CodeUnitSet? AsSet() => Items.Count == 1 ? Items[0].AsSet() : null;
}

public sealed record RxAlt(IReadOnlyList<Rx> Items) : Rx
{
    public override bool Nullable => Items.Any(item => item.Nullable);

    public override CodeUnitSet? AsSet()
    {
        var union = CodeUnitSet.Empty;
        foreach (var item in Items)
        {
            if (item.AsSet() is not { } set)
            {
                return null;
            }

            union = union.Union(set);
        }

        return union;
    }
}

public sealed record RxOptional(Rx Inner) : Rx
{
    public override bool Nullable => true;

    public override CodeUnitSet? AsSet() => null;
}

public sealed record RxRepeat(Rx Inner) : Rx
{
    public override bool Nullable => true;

    public override CodeUnitSet? AsSet() => null;
}

public sealed record RxDiff(Rx Left, Rx Right) : Rx
{
    public override bool Nullable => Left.Nullable && !Right.Nullable;

    public override CodeUnitSet? AsSet() =>
        Left.AsSet() is { } left && Right.AsSet() is { } right ? left.Except(right) : null;
}

public static class RxWalker
{
    // Every code-unit set the expression mentions.
    public static void CollectSets(Rx rx, List<CodeUnitSet> sets)
    {
        switch (rx)
        {
            case RxSet set:
                sets.Add(set.Set);
                break;
            case RxSeq seq:
                foreach (var item in seq.Items)
                {
                    CollectSets(item, sets);
                }

                break;
            case RxAlt alt:
                foreach (var item in alt.Items)
                {
                    CollectSets(item, sets);
                }

                break;
            case RxOptional optional:
                CollectSets(optional.Inner, sets);
                break;
            case RxRepeat repeat:
                CollectSets(repeat.Inner, sets);
                break;
            case RxDiff diff:
                CollectSets(diff.Left, sets);
                CollectSets(diff.Right, sets);
                break;
        }
    }
}
