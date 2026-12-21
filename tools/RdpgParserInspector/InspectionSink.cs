using Rdpg.Runtime;

namespace RdpgParserInspector;

public sealed class TreeNode
{
    public required string Id { get; init; }
    public string? ParentId { get; set; }
    public required string Kind { get; init; }
    public int? RuleId { get; init; }
    public string Production { get; init; } = "";
    public string Category { get; init; } = "node";
    public int Start { get; init; }
    public int End { get; set; }
    // The end the parser reported for a rule node (IParseSink.FinishNode): the span a host
    // gives the node. `End` also covers an empty child standing at the next token.
    [System.Text.Json.Serialization.JsonIgnore] public int ReportedEnd { get; set; }
    public TokenEvent? Token { get; init; }
    public object? Recovery { get; init; }
}

// Keeps an element for every counted child, including recovery events. In
// particular, Pratt StartNodeAt must reparent tokens as well as rule nodes.
public sealed class InspectionSink(GrammarCompiler grammar, int traceLimit) : IParseSink, IParseObserver
{
    readonly Stack<(TreeNode Node, List<TreeNode> Children)> open = new();
    readonly List<TreeNode> top = [];
    public List<TreeNode> Nodes { get; } = [];
    public List<object> Diagnostics { get; } = [];
    public List<object> Observations { get; } = [];
    public Dictionary<string, long> RuleHits { get; } = [];
    public Dictionary<string, long> AlternativeHits { get; } = [];
    public Dictionary<string, long> GuardHits { get; } = [];
    public long ObservationCount { get; private set; }
    public int SkippedCount { get; private set; }
    public int MissingCount { get; private set; }
    List<TreeNode> Children => open.Count == 0 ? top : open.Peek().Children;
    string? Parent => open.Count == 0 ? null : open.Peek().Node.Id;
    string TokenName(int kind) => grammar.Tokens.GetValueOrDefault(kind, $"Token#{kind}");
    string Id => Nodes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public void StartNode(ushort kind, int start) => StartNodeAt(Children.Count, kind, start);
    public void StartNodeAt(int firstChild, ushort kind, int start)
    {
        var siblings = Children;
        var name = grammar.Rules.GetValueOrDefault(kind, $"Rule#{kind}");
        var node = new TreeNode { Id = Id, ParentId = Parent, Kind = name, RuleId = kind, Production = name, Start = start, End = start };
        Nodes.Add(node);
        Hit(RuleHits, name);
        var moved = siblings.GetRange(firstChild, siblings.Count - firstChild);
        siblings.RemoveRange(firstChild, siblings.Count - firstChild);
        foreach (var child in moved) child.ParentId = node.Id;
        open.Push((node, moved));
        if (grammar.ProductionCounts.GetValueOrDefault(kind) == 1) Hit(AlternativeHits, $"{kind}:0");
    }
    public void FinishNode(int endOffset)
    {
        var (node, children) = open.Pop();
        // An empty rule node (an optional that matched nothing, a virtual rule) and a missing
        // element stand at the token that follows them, past any trivia. They mark a
        // position, not text, so they do not extend the node that holds them.
        var covered = children.Where(c => c.End > c.Start).Select(c => c.End).DefaultIfEmpty(node.Start).Max();
        node.End = Math.Max(endOffset, covered);
        node.ReportedEnd = endOffset;
        Children.Add(node);
    }
    void Add(TreeNode node) { Nodes.Add(node); Children.Add(node); }
    public void Token(in TokenEvent token) => Add(new TreeNode { Id = Id, ParentId = Parent, Kind = TokenName(token.Kind), Category = "token", Start = token.Start, End = token.End, Token = token });
    public void Skipped(in TokenEvent token, int run, SkipKind kind)
    {
        SkippedCount++;
        Add(new TreeNode { Id = Id, ParentId = Parent, Kind = TokenName(token.Kind), Category = "skipped", Start = token.Start, End = token.End, Token = token, Recovery = new { run, kind = kind.ToString() } });
    }
    public void Missing(MissingKind kind, ushort[] expected, int position)
    {
        MissingCount++;
        Add(new TreeNode { Id = Id, ParentId = Parent, Kind = "Missing " + kind, Category = "missing", Start = position, End = position, Recovery = new { kind = kind.ToString(), expected } });
    }
    public void Problem(in ParseProblem problem)
    {
        var p = problem;
        Diagnostics.Add(new
        {
            severity = "error",
            code = p.Code == 0 ? p.Kind.ToString() : p.Code.ToString(System.Globalization.CultureInfo.InvariantCulture),
            start = p.Start,
            length = p.Length,
            message = p.Message ?? $"{p.Kind}: found {TokenName(p.Found.Kind)}; expected {string.Join(", ", p.Expected.Select(t => TokenName(t)))}",
            expected = p.Expected,
            found = p.Found,
            nodeId = Parent
        });
    }
    public void Observe(in ParseObservation observation)
    {
        ObservationCount++;
        var o = observation;
        if (o.Kind == "choice" && !o.Speculative && o.Alternative >= 0 && grammar.ProductionCounts.GetValueOrDefault(o.Rule) != 1)
            Hit(AlternativeHits, $"{o.Rule}:{o.Alternative}");
        if (o.Kind == "guard") Hit(GuardHits, $"{o.Guard}:{o.Result}:{o.Speculative}");
        if (Observations.Count < traceLimit) Observations.Add(new { sequence = ObservationCount, nodeId = Parent, o.Kind, o.Rule, o.Alternative, o.Guard, o.Result, o.Speculative, o.At });
    }
    public void CloseIncomplete(int end) { while (open.Count > 0) FinishNode(Math.Max(open.Peek().Node.Start, end)); }
    static void Hit(Dictionary<string, long> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
}
