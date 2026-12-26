using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

#pragma verifies none: Rdpg.Index is a tool for kn, and its output is no part of the parser's contract
public sealed class DiagnosticsGatingTests
{
    [Fact]
    public void Error_diagnostics_throw_rather_than_producing_a_symbol_less_file()
    {
        var ex = Assert.Throws<GrammarParseException>(() =>
            GrammarIndexer.IndexFile("rill-compiler", Fixtures.Root, Fixtures.Path("broken.ebnf")));

        Assert.Contains("broken.ebnf", ex.Message);
    }

    [Fact]
    public void An_unrecovered_parse_throw_is_normalized_to_the_same_exception_type()
    {
        // Some malformed shapes never become diagnostics - an unknown top-level block escapes
        // Parse as a raw DiagRecoveryException. It means the same thing as an error diagnostic,
        // so callers should not have to catch two exception types to detect "unreadable grammar".
        var ex = Assert.Throws<GrammarParseException>(() =>
            GrammarIndexer.IndexFile("rill-compiler", Fixtures.Root, Fixtures.Path("unparseable.ebnf")));

        Assert.Contains("unparseable.ebnf", ex.Message);
    }

    [Fact]
    public void Program_exits_non_zero_and_writes_no_output_when_a_grammar_is_broken()
    {
        var output = Path.Combine(Path.GetTempPath(), $"dump-{Guid.NewGuid():n}.json");
        var exitCode = Program.Main(
            ["--repository", "rill-compiler", "--root", Fixtures.Root, "--output", output]);

        try
        {
            Assert.NotEqual(0, exitCode);
            Assert.False(File.Exists(output));
        }
        finally
        {
            if (File.Exists(output))
                File.Delete(output);
        }
    }
}
