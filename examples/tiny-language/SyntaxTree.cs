using System.Text;
using Rdpg.Runtime;

namespace TinyLanguage;

// Parses a program and prints its tree, one node or token per line, then
// any errors.
public static class SyntaxTree
{
    public static string Print(string source)
    {
        var lexer = new Lexer(source.AsMemory());
        var sink = new TreeSink(source);
        new Parser(lexer.Tokenize(), sink).Parse();

        var text = new StringBuilder();
        foreach (var child in sink.Root.Children)
        {
            Write(text, child, 0);
        }

        foreach (var error in lexer.Errors)
        {
            text.AppendLine($"error at {error.Start}: {(LexerError)error.Code}");
        }

        foreach (var error in sink.Errors)
        {
            text.AppendLine(error);
        }

        return text.ToString();
    }

    private static void Write(StringBuilder text, object item, int depth)
    {
        text.Append(' ', depth * 2);
        if (item is Node node)
        {
            text.AppendLine(node.Kind.ToString());
            foreach (var child in node.Children)
            {
                Write(text, child, depth + 1);
            }
        }
        else
        {
            text.AppendLine((string)item);
        }
    }

    private sealed class Node(NodeKind kind)
    {
        public NodeKind Kind { get; } = kind;

        public List<object> Children { get; } = [];
    }

    // The parse arrives as events. An operator's node opens around a left
    // operand already received (StartNodeAt), so the sink keeps the children
    // of each open node until the node finishes.
    private sealed class TreeSink(string source) : IParseSink
    {
        private readonly Stack<Node> open = new();

        public Node Root { get; } = new(default);

        public List<string> Errors { get; } = [];

        private List<object> Children => open.Count == 0 ? Root.Children : open.Peek().Children;

        public void StartNode(ushort kind, int start)
        {
            var node = new Node((NodeKind)kind);
            Children.Add(node);
            open.Push(node);
        }

        public void StartNodeAt(int firstChild, ushort kind, int start)
        {
            var node = new Node((NodeKind)kind);
            var children = Children;
            node.Children.AddRange(children.Skip(firstChild));
            children.RemoveRange(firstChild, children.Count - firstChild);
            children.Add(node);
            open.Push(node);
        }

        public void FinishNode(int endOffset) => open.Pop();

        public void Token(in TokenEvent token)
        {
            if ((TokenKind)token.Kind != TokenKind.EndOfInput)
            {
                Children.Add($"{(TokenKind)token.Kind} '{source.Substring(token.Start, token.Length)}'");
            }
        }

        public void Skipped(in TokenEvent token, int run, SkipKind kind) =>
            Children.Add($"skipped '{source.Substring(token.Start, token.Length)}'");

        public void Missing(MissingKind kind, ushort[] expected, int position) =>
            Children.Add($"missing {Names(expected)}");

        public void Problem(in ParseProblem problem) =>
            Errors.Add($"error at {problem.Found.Start}: expected {Names(problem.Expected)}");

        private static string Names(ushort[] kinds) => string.Join(" or ", kinds.Select(kind => (TokenKind)kind));
    }
}
