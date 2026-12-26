using Rdpg.Index;
using Xunit;

namespace Rdpg.Index.Tests;

#pragma verifies none: Rdpg.Index is a tool for kn, and its output is no part of the parser's contract
public sealed class GrammarIndexerScaffoldTests
{
    [Fact]
    public void A_root_with_no_grammar_files_produces_an_empty_but_valid_dump()
    {
        var root = Path.Combine(Path.GetTempPath(), "rdpg-index-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var dump = GrammarIndexer.IndexRepository("rill-compiler", root);

            Assert.Equal("rill-compiler", dump.Repository);

            // Absolute, forward-slashed - the same normalization the Roslyn and libclang indexers
            // apply. The merge that folds a multi-indexer repository's dumps together rejects a
            // root mismatch, so this has to agree with them exactly.
            Assert.Equal(Path.GetFullPath(root).Replace('\\', '/'), dump.Root);
            Assert.Empty(dump.Files);
            Assert.Empty(dump.Warnings);
            Assert.False(string.IsNullOrWhiteSpace(dump.Commit));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Content_hash_is_line_ending_insensitive()
    {
        Assert.Equal(ContentHasher.Hash("a\nb"), ContentHasher.Hash("a\r\nb"));
    }

    [Fact]
    public void Git_commit_falls_back_to_working_tree_outside_a_repo()
    {
        var root = Path.Combine(Path.GetTempPath(), "rdpg-nogit-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.False(string.IsNullOrWhiteSpace(GitCommit.Resolve(root)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
