using System.IO;
using Rdpg.Core.Emit;
using Rdpg.Emit.CSharp;
using Xunit;

namespace Rdpg.Core.Tests;

// Parsers generated from the fixture grammars are checked in beside
// Rdpg.Runtime.Tests, which compiles them against the runtime and runs them
// (RDPG-CONFORM-008(2)). These tests keep them what the generator emits today;
// `RDPG_UPDATE_SNAPSHOTS=1` rewrites them.
public sealed class GeneratedFixtureFreshnessTests
{
    public static readonly (string Grammar, string ParserName)[] Fixtures =
    [
        ("generated-runtime.ebnf", "SplitGuardRecoveryParser"),
        ("guarded-decision-runtime.ebnf", "GuardedDecisionParser"),
        ("lookahead-k-runtime.ebnf", "LookaheadParser"),
        ("runtime-events.ebnf", "RuntimeEventsParser"),
        ("lexer-runtime.ebnf", "TemplateParser"),
        ("review-runtime.ebnf", "ReviewParser"),
        ("operand-runtime.ebnf", "OperandParser"),
    ];

    public static TheoryData<string, string> FixtureData()
    {
        var data = new TheoryData<string, string>();
        foreach (var (grammar, parser) in Fixtures)
            data.Add(grammar, parser);
        return data;
    }

    // spec: RDPG-CONFORM-008(2), RDPG-CONTRACT-008(1)
    [SnapshotGuardTheory]
    [MemberData(nameof(FixtureData))]
    public void CheckedInFixtureParserIsCurrent(string grammar, string parserName)
    {
        foreach (var (path, text) in Render(grammar, parserName))
        {
            Assert.True(File.Exists(path), $"{path} is missing; run the tests with RDPG_UPDATE_SNAPSHOTS=1.");
            Assert.Equal(text, File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void GenerateReviewFixtureWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("RILL_GENERATE_REVIEW_FIXTURE") != "1") return;
        foreach (var (path, text) in Render("review-runtime.ebnf", "ReviewParser"))
            File.WriteAllText(path, text);
    }

    // The files generated for the fixture, by path: its parser, and its lexer
    // when the grammar has a @lexer block, both internal and in a namespace
    // named for the parser.
    public static IReadOnlyList<(string Path, string Text)> Render(string grammarFileName, string parserName)
    {
        var grammar = File.ReadAllText(Path.Combine(RdpgRoot(), "Rdpg.Core.Tests", "Fixtures", grammarFileName));
        var (_, _, program, _) = TestPipelineHelpers.BuildParserProgramFromGrammar(grammar);
        var ns = "Rdpg.Runtime.Tests.Generated." + parserName;
        var lexerName = parserName.Replace("Parser", "Lexer", StringComparison.Ordinal);
        var files = CSharpCodeGenerator.Render(program, new CSharpEmitOptions
        {
            Parser = new CSharpPartialType(ns, parserName, IsPublic: false),
            Lexer = program.OfType<EmitLexer>().Any() ? new CSharpPartialType(ns, lexerName, IsPublic: false) : null,
            GrammarName = grammarFileName,
            GrammarSha256 = CSharpEmitOptions.HashGrammar(grammar)
        });

        var rendered = new List<(string, string)> { (OutputPath(parserName), files.Parser!) };
        if (files.Lexer is { } lexer)
        {
            rendered.Add((OutputPath(lexerName), lexer));
        }

        return rendered;
    }

    public static string OutputPath(string typeName) =>
        Path.Combine(RdpgRoot(), "Rdpg.Runtime.Tests", "Generated", typeName + ".g.cs");

    private static string RdpgRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "Rdpg.sln")))
                return current.FullName;
        }

        throw new DirectoryNotFoundException("Could not find the rdpg directory above the test output.");
    }
}
