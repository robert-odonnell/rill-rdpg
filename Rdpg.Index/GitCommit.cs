using System.Diagnostics;

namespace Rdpg.Index;

/// <summary>
/// Resolves the HEAD commit SHA for a git working tree via <c>git -C &lt;root&gt; rev-parse HEAD</c>.
/// Falls back to the literal string <c>"working-tree"</c> for ANY failure - root not a git repo,
/// git not on PATH, non-zero exit, empty output - matching the (already-shipped) C# indexer's and
/// the removed CLI scaffold's fallback so a dump can always be produced even outside a git checkout.
/// </summary>
public static class GitCommit
{
    public static string Resolve(string root)
    {
        try
        {
            var psi = new ProcessStartInfo("git")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(root);
            psi.ArgumentList.Add("rev-parse");
            psi.ArgumentList.Add("HEAD");

            using var process = Process.Start(psi);
            if (process is null)
                return "working-tree";

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            var stdout = stdoutTask.GetAwaiter().GetResult();
            _ = stderrTask.GetAwaiter().GetResult();

            if (process.ExitCode != 0)
                return "working-tree";

            var sha = stdout.Trim();
            return sha.Length == 0 ? "working-tree" : sha;
        }
        catch
        {
            // git missing from PATH, root path invalid, process launch failure, etc. - any of
            // these means "we can't identify a commit", not "the indexer should fail".
            return "working-tree";
        }
    }
}
