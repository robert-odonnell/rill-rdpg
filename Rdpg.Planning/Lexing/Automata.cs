using System.Text;

namespace Rdpg.Planning.Lexing;

// A partition of the code units into classes such that every set the lexer
// mentions is a union of classes. Automata move over class ids.
public sealed class CodeUnitAlphabet
{
    private readonly Dictionary<CodeUnitSet, int[]> classesOfSet = [];

    public CodeUnitAlphabet(IEnumerable<CodeUnitSet> sets)
    {
        var distinct = sets.Distinct().ToList();
        var points = new SortedSet<int> { 0, CodeUnitSet.MaxCodeUnit + 1 };
        foreach (var set in distinct)
        {
            foreach (var (low, high) in set.Ranges)
            {
                points.Add(low);
                points.Add(high + 1);
            }
        }

        // Elementary intervals between consecutive points; intervals every set
        // treats alike share a class, numbered in order of first appearance.
        var bounds = points.ToArray();
        var classBySignature = new Dictionary<string, int>();
        var intervals = new List<(int Low, int High, int Class)>();
        for (var index = 0; index + 1 < bounds.Length; index++)
        {
            var low = bounds[index];
            var signature = new StringBuilder(distinct.Count);
            foreach (var set in distinct)
            {
                signature.Append(set.Contains(low) ? '1' : '0');
            }

            var key = signature.ToString();
            if (!classBySignature.TryGetValue(key, out var id))
            {
                id = classBySignature.Count;
                classBySignature.Add(key, id);
            }

            if (intervals.Count > 0 && intervals[^1].Class == id && intervals[^1].High + 1 == low)
            {
                intervals[^1] = (intervals[^1].Low, bounds[index + 1] - 1, id);
            }
            else
            {
                intervals.Add((low, bounds[index + 1] - 1, id));
            }
        }

        ClassCount = classBySignature.Count;
        Intervals = intervals;
        foreach (var set in distinct)
        {
            classesOfSet[set] = [.. intervals.Where(interval => set.Contains(interval.Low)).Select(interval => interval.Class).Distinct().Order()];
        }
    }

    public int ClassCount { get; }

    // Maximal runs of code units in one class, in code-unit order.
    public IReadOnlyList<(int Low, int High, int Class)> Intervals { get; }

    public int[] ClassesOf(CodeUnitSet set) =>
        classesOfSet.TryGetValue(set, out var classes)
            ? classes
            : throw new InvalidOperationException("A code-unit set the alphabet was not built from.");

    public int ClassOf(char codeUnit)
    {
        foreach (var interval in Intervals)
        {
            if (codeUnit <= interval.High)
            {
                return interval.Class;
            }
        }

        throw new InvalidOperationException("The alphabet does not cover every code unit.");
    }
}

// A nondeterministic automaton with epsilon moves; a state's label, when not
// -1, is the alternative it accepts.
public sealed class Nfa(CodeUnitAlphabet alphabet)
{
    private readonly List<int> labels = [];
    private readonly List<List<int>> epsilon = [];
    private readonly List<List<(int[] Classes, int To)>> edges = [];

    public int StateCount => labels.Count;

    public int AddState(int label = -1)
    {
        labels.Add(label);
        epsilon.Add([]);
        edges.Add([]);
        return labels.Count - 1;
    }

    public void SetLabel(int state, int label) => labels[state] = label;

    public int Label(int state) => labels[state];

    public void AddEpsilon(int from, int to) => epsilon[from].Add(to);

    public void AddEdge(int from, int[] classes, int to)
    {
        if (classes.Length > 0)
        {
            edges[from].Add((classes, to));
        }
    }

    public IReadOnlyList<int> Epsilon(int state) => epsilon[state];

    public IReadOnlyList<(int[] Classes, int To)> Edges(int state) => edges[state];

    // Thompson construction of one expression, as a fragment from Start to End.
    public (int Start, int End) Build(Rx rx)
    {
        switch (rx)
        {
            case RxSet set:
            {
                var start = AddState();
                var end = AddState();
                AddEdge(start, alphabet.ClassesOf(set.Set), end);
                return (start, end);
            }
            case RxSeq seq:
            {
                var start = AddState();
                var end = start;
                foreach (var item in seq.Items)
                {
                    var fragment = Build(item);
                    AddEpsilon(end, fragment.Start);
                    end = fragment.End;
                }

                return (start, end);
            }
            case RxAlt alt:
            {
                var start = AddState();
                var end = AddState();
                foreach (var item in alt.Items)
                {
                    var fragment = Build(item);
                    AddEpsilon(start, fragment.Start);
                    AddEpsilon(fragment.End, end);
                }

                return (start, end);
            }
            case RxOptional optional:
            {
                var start = AddState();
                var end = AddState();
                var fragment = Build(optional.Inner);
                AddEpsilon(start, fragment.Start);
                AddEpsilon(fragment.End, end);
                AddEpsilon(start, end);
                return (start, end);
            }
            case RxRepeat repeat:
            {
                var start = AddState();
                var end = AddState();
                var fragment = Build(repeat.Inner);
                AddEpsilon(start, fragment.Start);
                AddEpsilon(fragment.End, fragment.Start);
                AddEpsilon(fragment.End, end);
                AddEpsilon(start, end);
                return (start, end);
            }
            case RxDiff diff:
                return Embed(Dfa.Difference(Dfa.Of(diff.Left, alphabet), Dfa.Of(diff.Right, alphabet)));
            default:
                throw new InvalidOperationException($"Unknown lexical expression {rx.GetType().Name}.");
        }
    }

    // A deterministic automaton as a fragment: each state becomes a state, and
    // each accepting state moves on epsilon to the fragment's end.
    private (int Start, int End) Embed(Dfa dfa)
    {
        var first = StateCount;
        for (var state = 0; state < dfa.StateCount; state++)
        {
            AddState();
        }

        var end = AddState();
        var start = dfa.StateCount == 0 ? AddState() : first;
        for (var state = 0; state < dfa.StateCount; state++)
        {
            foreach (var (classes, to) in dfa.EdgesOf(state))
            {
                AddEdge(first + state, classes, first + to);
            }

            if (dfa.Accepts(state).Count > 0)
            {
                AddEpsilon(first + state, end);
            }
        }

        return (start, end);
    }
}

// A deterministic automaton over an alphabet's classes. State 0 is the start
// state; -1 is the dead state. Each state's accept list names, in rank order,
// the alternatives it accepts.
public sealed class Dfa
{
    private readonly List<int[]> next = [];
    private readonly List<int[]> accepts = [];

    public Dfa(int classCount) => ClassCount = classCount;

    public int ClassCount { get; }

    public int StateCount => next.Count;

    public int Next(int state, int classId) => next[state][classId];

    public IReadOnlyList<int> Accepts(int state) => accepts[state];

    public int AddState(int[] acceptList)
    {
        var row = new int[ClassCount];
        Array.Fill(row, -1);
        next.Add(row);
        accepts.Add(acceptList);
        return next.Count - 1;
    }

    public void SetNext(int state, int classId, int target) => next[state][classId] = target;

    // The state reached from the start over `text`, or -1.
    public int Run(CodeUnitAlphabet alphabet, string text)
    {
        if (StateCount == 0)
        {
            return -1;
        }

        var state = 0;
        foreach (var unit in text)
        {
            state = next[state][alphabet.ClassOf(unit)];
            if (state < 0)
            {
                return -1;
            }
        }

        return state;
    }

    // Outgoing moves grouped by target, classes ascending.
    public IEnumerable<(int[] Classes, int To)> EdgesOf(int state) =>
        next[state]
            .Select((to, classId) => (to, classId))
            .Where(move => move.to >= 0)
            .GroupBy(move => move.to)
            .Select(group => (group.Select(move => move.classId).ToArray(), group.Key));

    public static Dfa Of(Rx rx, CodeUnitAlphabet alphabet)
    {
        var nfa = new Nfa(alphabet);
        var (start, end) = nfa.Build(rx);
        nfa.SetLabel(end, 0);
        return Minimize(Determinize(nfa, start, alphabet.ClassCount));
    }

    // Subset construction. A DFA state's accept list is the sorted, distinct
    // labels of its NFA states.
    public static Dfa Determinize(Nfa nfa, int start, int classCount)
    {
        var dfa = new Dfa(classCount);
        var ids = new Dictionary<string, int>();
        var pending = new Queue<int[]>();

        int Intern(int[] set)
        {
            var key = string.Join(',', set);
            if (ids.TryGetValue(key, out var id))
            {
                return id;
            }

            var labels = set.Select(nfa.Label).Where(label => label >= 0).Distinct().Order().ToArray();
            id = dfa.AddState(labels);
            ids.Add(key, id);
            pending.Enqueue(set);
            return id;
        }

        Intern(Closure(nfa, [start]));
        var targets = new List<int>?[classCount];
        while (pending.Count > 0)
        {
            var set = pending.Dequeue();
            var from = ids[string.Join(',', set)];
            Array.Clear(targets);
            foreach (var state in set)
            {
                foreach (var (classes, to) in nfa.Edges(state))
                {
                    foreach (var classId in classes)
                    {
                        (targets[classId] ??= []).Add(to);
                    }
                }
            }

            for (var classId = 0; classId < classCount; classId++)
            {
                if (targets[classId] is { } moved)
                {
                    dfa.SetNext(from, classId, Intern(Closure(nfa, moved)));
                }
            }
        }

        return dfa;
    }

    private static int[] Closure(Nfa nfa, IEnumerable<int> states)
    {
        var seen = new HashSet<int>();
        var stack = new Stack<int>(states);
        while (stack.TryPop(out var state))
        {
            if (!seen.Add(state))
            {
                continue;
            }

            foreach (var to in nfa.Epsilon(state))
            {
                stack.Push(to);
            }
        }

        return [.. seen.Order()];
    }

    // The strings `left` accepts and `right` does not, as a product automaton.
    public static Dfa Difference(Dfa left, Dfa right)
    {
        var product = new Dfa(left.ClassCount);
        if (left.StateCount == 0)
        {
            return product;
        }

        var ids = new Dictionary<(int, int), int>();
        var pending = new Queue<(int Left, int Right)>();

        int Intern(int l, int r)
        {
            if (ids.TryGetValue((l, r), out var id))
            {
                return id;
            }

            var accepting = left.Accepts(l).Count > 0 && (r < 0 || right.Accepts(r).Count == 0);
            id = product.AddState(accepting ? [0] : []);
            ids.Add((l, r), id);
            pending.Enqueue((l, r));
            return id;
        }

        Intern(0, right.StateCount == 0 ? -1 : 0);
        while (pending.Count > 0)
        {
            var (l, r) = pending.Dequeue();
            var from = ids[(l, r)];
            for (var classId = 0; classId < left.ClassCount; classId++)
            {
                var nextLeft = left.Next(l, classId);
                if (nextLeft < 0)
                {
                    continue;
                }

                var nextRight = r < 0 ? -1 : right.Next(r, classId);
                product.SetNext(from, classId, Intern(nextLeft, nextRight));
            }
        }

        return Minimize(product);
    }

    // Replaces each accept list, then minimizes.
    public Dfa Relabel(Func<IReadOnlyList<int>, int[]> relabel)
    {
        var result = new Dfa(ClassCount);
        for (var state = 0; state < StateCount; state++)
        {
            result.AddState(relabel(accepts[state]));
            Array.Copy(next[state], result.next[state], ClassCount);
        }

        return Minimize(result);
    }

    // RDPG-LEX-016(4): Hopcroft refinement distinguishes
    // states by their ordered accepts and the blocks their transitions reach.
    public static Dfa Minimize(Dfa dfa)
    {
        var result = new Dfa(dfa.ClassCount);
        if (dfa.StateCount == 0)
        {
            return result;
        }

        // Complete the transition table for refinement. The extra state
        // groups missing transitions with states that cannot reach an accept.
        var dead = dfa.StateCount;
        var incoming = new List<(int State, int Class)>[dead + 1];
        var blocks = new List<HashSet<int>>();
        var block = new int[dead + 1];
        var acceptBlocks = new Dictionary<string, int>();
        for (var state = 0; state <= dead; state++)
        {
            incoming[state] = [];
            var accepts = state == dead ? "" : string.Join(',', dfa.accepts[state]);
            if (!acceptBlocks.TryGetValue(accepts, out var id))
            {
                id = blocks.Count;
                acceptBlocks.Add(accepts, id);
                blocks.Add([]);
            }
            blocks[id].Add(state);
            block[state] = id;
        }
        for (var state = 0; state <= dead; state++)
        {
            for (var c = 0; c < dfa.ClassCount; c++)
            {
                var target = state == dead ? dead : dfa.next[state][c];
                incoming[target < 0 ? dead : target].Add((state, c));
            }
        }

        var work = new Queue<int>(Enumerable.Range(0, blocks.Count));
        while (work.TryDequeue(out var splitter))
        {
            // Snapshot the inverse transitions before splitting. This block
            // can itself split while we process one of the input classes.
            var byClass = new Dictionary<int, List<int>>();
            foreach (var target in blocks[splitter])
            {
                foreach (var (state, c) in incoming[target])
                {
                    if (!byClass.TryGetValue(c, out var predecessors))
                    {
                        byClass.Add(c, predecessors = []);
                    }
                    predecessors.Add(state);
                }
            }
            foreach (var predecessors in byClass.Values)
            {
                foreach (var group in predecessors.GroupBy(state => block[state]))
                {
                    var original = blocks[group.Key];
                    if (group.Count() == original.Count)
                    {
                        continue;
                    }
                    var part = group.ToHashSet();
                    original.ExceptWith(part);
                    // Keep the larger half at its old index. If it was queued,
                    // it remains queued. Otherwise only the smaller half needs
                    // a turn as a splitter.
                    if (original.Count < part.Count)
                    {
                        blocks[group.Key] = part;
                        part = original;
                    }
                    var id = blocks.Count;
                    blocks.Add(part);
                    foreach (var state in part)
                    {
                        block[state] = id;
                    }
                    work.Enqueue(id);
                }
            }
        }

        // Canonical numbering uses input-class order, independent of the
        // partition iteration order. Omit the dead block from the partial DFA.
        if (block[0] == block[dead])
        {
            return result;
        }
        var order = new Dictionary<int, int> { [block[0]] = 0 };
        var queue = new Queue<int>();
        queue.Enqueue(0);
        result.AddState(dfa.accepts[0]);
        while (queue.TryDequeue(out var state))
        {
            for (var c = 0; c < dfa.ClassCount; c++)
            {
                var to = dfa.next[state][c];
                if (to < 0 || block[to] == block[dead])
                {
                    continue;
                }
                if (!order.TryGetValue(block[to], out var id))
                {
                    id = result.AddState(dfa.accepts[to]);
                    order.Add(block[to], id);
                    queue.Enqueue(to);
                }
                result.SetNext(order[block[state]], c, id);
            }
        }
        return result;
    }
}
