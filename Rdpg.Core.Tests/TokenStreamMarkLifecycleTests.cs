using Rdpg.Core.Parsing;
using Rdpg.Core.Text;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class TokenStreamMarkLifecycleTests
{
#pragma verifies RDPG-CONFORM-006(4)
    [SnapshotGuardFact]
    public void Commit_AfterDispose_ThrowsObjectDisposed()
    {
        var stream = CreateStream();
        var mark = stream.Mark();
        mark.Dispose();

        Assert.Throws<ObjectDisposedException>(() => mark.Commit());
    }

#pragma verifies RDPG-CONFORM-006(4)
    [SnapshotGuardFact]
    public void Commit_Twice_ThrowsInvalidOperation()
    {
        var stream = CreateStream();
        var mark = stream.Mark();
        mark.Commit();

        var ex = Assert.Throws<InvalidOperationException>(() => mark.Commit());
        Assert.Contains("already committed", ex.Message, StringComparison.Ordinal);
    }

#pragma verifies RDPG-CONFORM-006(4)
    [SnapshotGuardFact]
    public void Commit_OrderViolation_Throws()
    {
        var stream = CreateStream();
        var first = stream.Mark();
        stream.Next();
        var second = stream.Mark();

        Assert.Throws<InvalidOperationException>(() => first.Commit());

        second.Dispose();
        first.Dispose();
    }

#pragma verifies RDPG-CONFORM-006(4)
    [SnapshotGuardFact]
    public void Dispose_OrderViolation_Throws()
    {
        var stream = CreateStream();
        var first = stream.Mark();
        stream.Next();
        var second = stream.Mark();

        Assert.Throws<InvalidOperationException>(() => first.Dispose());

        second.Dispose();
        first.Dispose();
    }

    private static TokenStream CreateStream()
    {
        Token[] tokens =
        [
            new IdentifierToken(new SourceSpan(0, 1), 1),
            new EndOfFileToken(new SourceSpan(1, 0))
        ];
        return new TokenStream(new SequenceLexer(tokens));
    }

    private sealed class SequenceLexer(IReadOnlyList<Token> tokens) : ILexer
    {
        private int index;

        public Token Next()
        {
            if (index >= tokens.Count)
            {
                return new EndOfFileToken(SourceSpan.Empty);
            }

            return tokens[index++];
        }
    }
}
