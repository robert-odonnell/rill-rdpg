using System.Collections;
using Rdpg.Core.Emit;

namespace Rdpg.Planning.Emit;

public sealed class EmitParserProgram : IEnumerable<EmitSection>
{
    private readonly IReadOnlyList<EmitSection> items;

    public EmitParserProgram(IReadOnlyList<EmitSection> items)
    {
        this.items = items;
    }

    public IEnumerator<EmitSection> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
