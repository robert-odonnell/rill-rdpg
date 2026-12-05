namespace Rdpg.Emit.CSharp;

internal sealed class CSharpCodeWriter
{
    private const string IndentString = "    ";
    private const string NewLine = "\n";

    private readonly StringBuilder sb = new();
    private int indent;
    private bool atLineStart = true;

    public override string ToString() => sb.ToString();

    public void Write(string s)
    {
        if (s.Length == 0)
        {
            return;
        }

        if (atLineStart)
        {
            for (var i = 0; i < indent; i++)
            {
                sb.Append(IndentString);
            }
            atLineStart = false;
        }

        sb.Append(s);
    }

    public void WriteLine(string s = "")
    {
        if (s.Length != 0)
        {
            Write(s);
        }
        sb.Append(NewLine);
        atLineStart = true;
    }

    public IDisposable Indent() => new IndentScope(this);

    public IDisposable Block(string headerLine)
    {
        WriteLine(headerLine);
        WriteLine("{");
        indent++;
        return new BlockScope(this);
    }

    public IDisposable If(string condition) => Block($"if ({condition})");

    public IDisposable Switch(string expression) => Block($"switch ({expression})");

    public IDisposable LoopForever() => Block("for (;;)");

    public IDisposable Case(IReadOnlyList<string> labels)
    {
        for (var i = 0; i < labels.Count; i++)
        {
            WriteLine($"case {labels[i]}:");
        }
        return Indent();
    }

    public IDisposable DefaultCase()
    {
        WriteLine("default:");
        return Indent();
    }

    private sealed class IndentScope : IDisposable
    {
        private readonly CSharpCodeWriter writer;

        public IndentScope(CSharpCodeWriter writer)
        {
            this.writer = writer;
            this.writer.indent++;
        }

        public void Dispose()
        {
            writer.indent--;
        }
    }

    private sealed class BlockScope(CSharpCodeWriter writer) : IDisposable
    {
        public void Dispose()
        {
            writer.indent--;
            writer.WriteLine("}");
        }
    }
}
