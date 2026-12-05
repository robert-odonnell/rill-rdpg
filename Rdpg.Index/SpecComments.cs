using System.Text.RegularExpressions;

namespace Rdpg.Index;

// Reproduces the exact grammar recognized by Rill.Steward.CodeIndexer.RoslynIndexer's
// spec-comment extraction (see its SpecCommentPattern/RuleKeyPattern and ExtractDeclaredRules):
// a comment line of the form `spec: RULE-KEY[, RULE-KEY...] (kind: implements|verifies|diagnoses|related-to)`.
// The `(kind: ...)` suffix is optional; when absent, the kind defaults per `isTest`.
//
// This is a third deliberate duplicate of the parser (Roslyn indexer, C++ indexer, here). Rdpg's
// lexer drops comments as trivia, so the comment block reaching Parse comes from SourceText's
// raw-text backscan rather than from the AST.
public static partial class SpecComments
{
    [GeneratedRegex(@"spec:\s*(?<keys>(?:[^(
]|\(\d+\))+?)\s*(?:\(kind:\s*(?<kind>[\w-]+)\s*\))?\s*$")]
    private static partial Regex SpecCommentPattern();

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*(?:-[A-Z0-9]+)*-(?:\d{3}|[0-9A-HJKMNP-TV-Z]{26})$")]
    private static partial Regex RuleKeyPattern();

    /// <summary>
    /// Parses a (possibly multi-line) comment block for `spec: ...` annotations, one per
    /// physical line. <paramref name="isTest"/> selects the default link kind
    /// (<c>verifies</c> for test declarations, <c>implements</c> otherwise) used when a line
    /// omits the `(kind: ...)` suffix. Invalid rule keys are silently skipped.
    /// </summary>
    public static IReadOnlyList<DeclaredRuleLink> Parse(string commentBlock, bool isTest)
    {
        var results = new List<DeclaredRuleLink>();
        if (string.IsNullOrWhiteSpace(commentBlock))
            return results;

        var defaultKind = isTest ? "verifies" : "implements";

        foreach (var rawLine in commentBlock.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = StripCommentMarkers(rawLine);
            if (line.Length == 0)
                continue;

            var match = SpecCommentPattern().Match(line);
            if (!match.Success)
                continue;

            var kind = match.Groups["kind"].Success ? match.Groups["kind"].Value : defaultKind;
            foreach (var rawKey in match.Groups["keys"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (RuleKeyPattern().IsMatch(rawKey))
                {
                    results.Add(new DeclaredRuleLink(rawKey, kind));
                }
            }
        }

        return results;
    }

    private static string StripCommentMarkers(string line)
        => line.Trim().TrimStart('/', '*').TrimEnd('*', '/').Trim();
}
