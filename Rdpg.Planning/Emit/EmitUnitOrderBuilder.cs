using Rdpg.Core.Emit;

namespace Rdpg.Planning.Emit;

internal enum EmitUnitKind
{
    Function,
    Pratt
}

internal readonly record struct EmitUnitRef(EmitUnitKind Kind, int Index, int Order);

internal sealed class EmitUnitOrderBuilder
{
    public IReadOnlyList<EmitUnitRef> BuildUnitOrder(
        IReadOnlyList<EmitParserFunction> functions,
        IReadOnlyList<EmitPrattSpec> prattSpecs)
    {
        var units = new List<EmitUnitRef>();
        for (var i = 0; i < functions.Count; i++)
        {
            units.Add(new EmitUnitRef(EmitUnitKind.Function, i, units.Count));
        }

        for (var i = 0; i < prattSpecs.Count; i++)
        {
            units.Add(new EmitUnitRef(EmitUnitKind.Pratt, i, units.Count));
        }

        var ruleToFunction = new Dictionary<int, int>();
        for (var i = 0; i < functions.Count; i++)
        {
            ruleToFunction[functions[i].RuleId] = i;
        }

        var ruleToPratt = new Dictionary<int, int>();
        for (var i = 0; i < prattSpecs.Count; i++)
        {
            ruleToPratt[prattSpecs[i].RuleId] = i;
        }

        var deps = new List<HashSet<int>>(units.Count);
        for (var i = 0; i < units.Count; i++)
        {
            deps.Add([]);
        }

        for (var i = 0; i < units.Count; i++)
        {
            foreach (var dep in CollectUnitDeps(units[i], functions, prattSpecs, ruleToFunction, ruleToPratt))
            {
                deps[i].Add(dep);
            }
        }

        return TopoSortUnits(units, deps);
    }

    private IReadOnlyList<int> CollectUnitDeps(
        EmitUnitRef unit,
        IReadOnlyList<EmitParserFunction> functions,
        IReadOnlyList<EmitPrattSpec> prattSpecs,
        IReadOnlyDictionary<int, int> ruleToFunction,
        IReadOnlyDictionary<int, int> ruleToPratt)
    {
        var deps = new HashSet<int>();
        if (unit.Kind == EmitUnitKind.Function)
        {
            var function = functions[unit.Index];
            foreach (var op in function.Instructions)
            {
                switch (op)
                {
                    case EmitCallRule call:
                        TryAddUnitDep(call.Call.RuleId, ruleToFunction, EmitUnitKind.Function, deps, functions.Count);
                        break;
                    case EmitOptionalExpr optional:
                        TryAddUnitDep(optional.Call.RuleId, ruleToFunction, EmitUnitKind.Function, deps, functions.Count);
                        TryAddUnitDep(optional.Call.RuleId, ruleToPratt, EmitUnitKind.Pratt, deps, functions.Count);
                        break;
                    case EmitOptionalExprList optionalList:
                        TryAddUnitDep(optionalList.Call.RuleId, ruleToFunction, EmitUnitKind.Function, deps, functions.Count);
                        TryAddUnitDep(optionalList.Call.RuleId, ruleToPratt, EmitUnitKind.Pratt, deps, functions.Count);
                        break;
                    case EmitPrattParse pratt:
                        TryAddUnitDep(pratt.ExprRuleId, ruleToPratt, EmitUnitKind.Pratt, deps, functions.Count);
                        break;
                }
            }
        }
        else
        {
            var pratt = prattSpecs[unit.Index];
            TryAddUnitDep(pratt.AtomCall.RuleId, ruleToFunction, EmitUnitKind.Function, deps, functions.Count);
            foreach (var suffix in pratt.TokenSuffixes)
            {
                TryAddUnitDep(suffix.Call.RuleId, ruleToFunction, EmitUnitKind.Function, deps, functions.Count);
            }
            foreach (var suffix in pratt.VirtualSuffixes)
            {
                TryAddUnitDep(suffix.Call.RuleId, ruleToFunction, EmitUnitKind.Function, deps, functions.Count);
            }
        }

        return [.. deps];
    }

    private void TryAddUnitDep(int ruleId, IReadOnlyDictionary<int, int> map, EmitUnitKind kind, HashSet<int> deps, int functionCount)
    {
        if (!map.TryGetValue(ruleId, out var index))
        {
            return;
        }

        var offset = kind == EmitUnitKind.Function ? 0 : functionCount;
        deps.Add(offset + index);
    }

    private IReadOnlyList<EmitUnitRef> TopoSortUnits(IReadOnlyList<EmitUnitRef> units, IReadOnlyList<HashSet<int>> deps)
    {
        var scc = new TarjanScc(deps);
        var components = scc.BuildComponents();
        if (components.Count == 1)
        {
            return units;
        }

        var compGraph = BuildComponentGraph(components, deps, out var compOrder);
        var sortedComponents = TopoSortComponents(components, compGraph, compOrder);

        var ordered = new List<EmitUnitRef>(units.Count);
        foreach (var comp in sortedComponents)
        {
            foreach (var index in comp)
            {
                ordered.Add(units[index]);
            }
        }

        return ordered;
    }

    private sealed class TarjanScc(IReadOnlyList<HashSet<int>> deps)
    {
        private readonly int[] index = [.. Enumerable.Repeat(-1, deps.Count)];
        private readonly int[] lowlink = new int[deps.Count];
        private readonly bool[] onStack = new bool[deps.Count];
        private readonly Stack<int> stack = new();
        private int nextIndex;
        private readonly List<List<int>> components = [];

        public IReadOnlyList<List<int>> BuildComponents()
        {
            for (var v = 0; v < deps.Count; v++)
            {
                if (index[v] == -1)
                {
                    StrongConnect(v);
                }
            }

            for (var i = 0; i < components.Count; i++)
            {
                components[i].Sort();
            }

            return components;
        }

        private void StrongConnect(int v)
        {
            index[v] = nextIndex;
            lowlink[v] = nextIndex;
            nextIndex++;
            stack.Push(v);
            onStack[v] = true;

            foreach (var w in deps[v])
            {
                if (index[w] == -1)
                {
                    StrongConnect(w);
                    lowlink[v] = Math.Min(lowlink[v], lowlink[w]);
                }
                else if (onStack[w])
                {
                    lowlink[v] = Math.Min(lowlink[v], index[w]);
                }
            }

            if (lowlink[v] == index[v])
            {
                var component = new List<int>();
                int w;
                do
                {
                    w = stack.Pop();
                    onStack[w] = false;
                    component.Add(w);
                } while (w != v);

                components.Add(component);
            }
        }
    }

    private static IReadOnlyList<HashSet<int>> BuildComponentGraph(
        IReadOnlyList<List<int>> components,
        IReadOnlyList<HashSet<int>> deps,
        out IReadOnlyList<int> compOrder)
    {
        var compIndex = new int[deps.Count];
        for (var i = 0; i < components.Count; i++)
        {
            foreach (var node in components[i])
            {
                compIndex[node] = i;
            }
        }

        var graph = new List<HashSet<int>>(components.Count);
        var order = new int[components.Count];
        for (var i = 0; i < components.Count; i++)
        {
            graph.Add([]);
            order[i] = components[i].Min();
        }

        for (var fromNode = 0; fromNode < deps.Count; fromNode++)
        {
            var fromComp = compIndex[fromNode];
            foreach (var toNode in deps[fromNode])
            {
                var toComp = compIndex[toNode];
                if (fromComp == toComp)
                {
                    continue;
                }

                graph[fromComp].Add(toComp);
            }
        }

        compOrder = order;
        return graph;
    }

    private static IReadOnlyList<List<int>> TopoSortComponents(
        IReadOnlyList<List<int>> components,
        IReadOnlyList<HashSet<int>> graph,
        IReadOnlyList<int> compOrder)
    {
        var inDegree = new int[components.Count];
        for (var i = 0; i < graph.Count; i++)
        {
            foreach (var to in graph[i])
            {
                inDegree[to]++;
            }
        }

        // Ordered by each component's smallest node, which is unique.
        var queue = new SortedSet<(int Order, int Component)>();
        for (var i = 0; i < inDegree.Length; i++)
        {
            if (inDegree[i] == 0)
            {
                queue.Add((compOrder[i], i));
            }
        }

        var order = new List<List<int>>(components.Count);
        while (queue.Count > 0)
        {
            var (_, comp) = queue.Min;
            queue.Remove(queue.Min);
            order.Add(components[comp]);
            foreach (var to in graph[comp])
            {
                inDegree[to]--;
                if (inDegree[to] == 0)
                {
                    queue.Add((compOrder[to], to));
                }
            }
        }

        return order.Count == components.Count ? order : [.. components];
    }
}
