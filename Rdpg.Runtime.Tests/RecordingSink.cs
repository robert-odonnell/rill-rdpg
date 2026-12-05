using System.Text;

namespace Rdpg.Runtime.Tests;

// A sink that keeps every event and builds the tree they describe, so a test
// can check both the stream and its shape.
internal sealed class RecordingSink<TToken, TNode> : IParseSink
    where TToken : struct, Enum
    where TNode : struct, Enum
{
    private readonly Stack<Node> open = new();
    private readonly Node root = new(default, 0);

    public List<string> Events { get; } = [];

    public List<TokenEvent> Consumed { get; } = [];

    public List<(TokenEvent Token, int Run, SkipKind Kind)> SkippedTokens { get; } = [];

    public List<ParseProblem> Problems { get; } = [];

    public List<(MissingKind Kind, ushort[] Expected, int Position)> MissingItems { get; } = [];

    // Every node the parse finished, in the order it finished.
    public List<(TNode Kind, int Start, int End)> Finished { get; } = [];

    private List<object> Children => open.Count == 0 ? root.Children : open.Peek().Children;

    public void StartNode(ushort kind, int start)
    {
        Events.Add($"Start {Name<TNode>(kind)}");
        var node = new Node(As<TNode>(kind), start);
        Children.Add(node);
        open.Push(node);
    }

    public void StartNodeAt(int firstChild, ushort kind, int start)
    {
        Events.Add($"StartAt {firstChild} {Name<TNode>(kind)}");
        var children = Children;
        if (firstChild > children.Count)
            throw new InvalidOperationException($"StartNodeAt({firstChild}) with only {children.Count} children.");

        var node = new Node(As<TNode>(kind), start);
        node.Children.AddRange(children.Skip(firstChild));
        children.RemoveRange(firstChild, children.Count - firstChild);
        children.Add(node);
        open.Push(node);
    }

    public void FinishNode(int endOffset)
    {
        var node = open.Pop();
        Events.Add($"Finish {node.Kind}");
        Finished.Add((node.Kind, node.Start, endOffset));
    }

    public void Token(in TokenEvent token)
    {
        Events.Add($"Token {Name<TToken>(token.Kind)}");
        Consumed.Add(token);
        Children.Add(token);
    }

    public void Skipped(in TokenEvent token, int run, SkipKind kind)
    {
        Events.Add($"Skipped {Name<TToken>(token.Kind)} run {run} {kind}");
        SkippedTokens.Add((token, run, kind));
        Children.Add($"!{Name<TToken>(token.Kind)}");
    }

    public void Missing(MissingKind kind, ushort[] expected, int position)
    {
        Events.Add($"Missing {kind} {string.Join(",", expected.Select(Name<TToken>))}");
        MissingItems.Add((kind, expected, position));
        Children.Add($"?{string.Join("|", expected.Select(Name<TToken>))}");
    }

    public void Problem(in ParseProblem problem)
    {
        Events.Add($"Problem {problem.Kind}");
        Problems.Add(problem);
    }

    // The tree as `(Kind child ...)`, tokens by their accepted kind, with
    // synthetic `__syn` nodes dissolved.
    public string Tree()
    {
        var text = new StringBuilder();
        foreach (var child in root.Children)
            Write(text, child);
        return text.ToString().Trim();
    }

    private static void Write(StringBuilder text, object item)
    {
        switch (item)
        {
            case Node node when node.Kind.ToString()!.StartsWith("__syn", StringComparison.Ordinal):
                foreach (var child in node.Children)
                    Write(text, child);
                break;
            case Node node:
                text.Append('(').Append(node.Kind);
                foreach (var child in node.Children)
                {
                    text.Append(' ');
                    Write(text, child);
                }

                text.Append(')');
                break;
            case TokenEvent token:
                text.Append(Name<TToken>(token.Accepted));
                break;
            default:
                text.Append(item);
                break;
        }

        if (text.Length > 1 && text[^1] == ' ')
            text.Length--;
    }

    private static T As<T>(ushort kind) where T : struct, Enum => (T)Enum.ToObject(typeof(T), kind);

    private static string Name<T>(ushort kind) where T : struct, Enum => As<T>(kind).ToString();

    private sealed class Node(TNode kind, int start)
    {
        public TNode Kind { get; } = kind;

        public int Start { get; } = start;

        public List<object> Children { get; } = [];
    }
}
