using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rdpg.SourceGenerator.Model;
using Rdpg.SourceGenerator.Pipeline;

namespace Rdpg.SourceGenerator.Tests;

// What the generator reports, where, and that it then generates nothing
// (RDPG-SOURCEGEN-001 to 005).
public sealed class DiagnosticTests
{
    private static readonly (string, string) Grammar = (GeneratorHarness.TinyGrammarPath, GeneratorHarness.TinyGrammar);

#pragma verifies RDPG-SOURCEGEN-002(1), RDPG-SOURCEGEN-004(2)
    [Theory]
    [InlineData("class Tiny { }")]
    [InlineData("partial record Tiny { }")]
    public void ATargetThatIsNotAPartialClassIsAnError(string declaration)
    {
        var run = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser]\n" + declaration, Grammar);

        var diagnostic = run.Single("RDPG100");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("'Tiny' carries [RdpgParser] but is not a partial class; declare it 'partial class Tiny'", diagnostic.GetMessage());
        AssertAt(diagnostic, "/project/Source.cs", line: 1);
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-002(2), RDPG-SOURCEGEN-004(2)
    [Theory]
    [InlineData("class Outer { [Rdpg.Runtime.RdpgParser] public partial class Tiny { } }", "Outer.Tiny", "nested in another type")]
    [InlineData("[Rdpg.Runtime.RdpgParser] partial class Tiny<T> { }", "Tiny<T>", "generic")]
    [InlineData("[Rdpg.Runtime.RdpgParser] static partial class Tiny { }", "Tiny", "static")]
    [InlineData("[Rdpg.Runtime.RdpgParser] file partial class Tiny { }", "Tiny", "file-local")]
    public void ATargetMustBeTopLevelNonGenericAndNonStatic(string source, string name, string detail)
    {
        var run = GeneratorHarness.Run(source, Grammar);

        Assert.Contains(detail, run.Single("RDPG103").GetMessage(), StringComparison.Ordinal);
        Assert.StartsWith($"'{name}' carries [RdpgParser]", run.Single("RDPG103").GetMessage(), StringComparison.Ordinal);
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-003(1)
    [Fact]
    public void AProjectWithoutAGrammarIsAnErrorOnEachTarget()
    {
        var run = GeneratorHarness.Run(
            "[Rdpg.Runtime.RdpgParser] partial class P { }\n[Rdpg.Runtime.RdpgLexer] partial class L { }",
            ("/project/readme.txt", "no grammar"));

        Assert.Equal(2, run.Diagnostics.Count(diagnostic => diagnostic.Id == "RDPG101"));
        Assert.Contains(run.Diagnostics, diagnostic => diagnostic.GetMessage() == "'P' carries [RdpgParser], but no .ebnf file is among the project's AdditionalFiles");
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-003(1), RDPG-SOURCEGEN-004(3)
    [Fact]
    public void AProjectWithTwoGrammarsIsAnErrorNamingThemInOrder()
    {
        var source = "[Rdpg.Runtime.RdpgParser] partial class P { }";
        (string, string) other = ("/project/b/Other.EBNF", GeneratorHarness.TinyGrammar);

        var run = GeneratorHarness.Run(source, Grammar, other);
        var swapped = GeneratorHarness.Run(source, other, Grammar);

        Assert.Equal(
            "'P' carries [RdpgParser], but the project's AdditionalFiles hold 2 .ebnf files (TinyLanguage.ebnf, Other.EBNF); rdpg generates from exactly one",
            run.Single("RDPG102").GetMessage());
        Assert.Equal(run.Single("RDPG102").GetMessage(), swapped.Single("RDPG102").GetMessage());
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-001(2)
    [Fact]
    public void TwoParsersAreAnErrorOnBoth()
    {
        var run = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser] partial class A { }\n[Rdpg.Runtime.RdpgParser] partial class B { }", Grammar);

        var messages = run.Diagnostics.Where(diagnostic => diagnostic.Id == "RDPG104").Select(diagnostic => diagnostic.GetMessage()).Order(StringComparer.Ordinal);
        Assert.Equal(["'A' carries [RdpgParser], and so does 'B'; a project has at most one", "'B' carries [RdpgParser], and so does 'A'; a project has at most one"], messages);
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-001(3)
    [Fact]
    public void OneClassCannotBeBoth()
    {
        var run = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser, Rdpg.Runtime.RdpgLexer] partial class Both { }", Grammar);

        Assert.Equal("'Both' carries both [RdpgParser] and [RdpgLexer]; declare the parser and the lexer as two classes", run.Single("RDPG106").GetMessage());
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-003(2)
    [Fact]
    public void ALexerNeedsTheGrammarsLexerBlock()
    {
        var grammar = GeneratorHarness.TinyGrammar[..GeneratorHarness.TinyGrammar.IndexOf("@lexer", StringComparison.Ordinal)];
        var run = GeneratorHarness.Run(
            "[Rdpg.Runtime.RdpgParser] partial class P { }\n[Rdpg.Runtime.RdpgLexer] partial class L { }",
            ("/project/NoLexer.ebnf", grammar));

        var diagnostic = run.Single("RDPG105");
        Assert.Equal("'L' carries [RdpgLexer], but NoLexer.ebnf has no @lexer block to generate a lexer from", diagnostic.GetMessage());
        AssertAt(diagnostic, "/project/Source.cs", line: 1);
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-005(1), RDPG-SOURCEGEN-004(2)
    [Fact]
    public void AGrammarErrorIsReportedAtItsSpanInTheGrammarFile()
    {
        var grammar = GeneratorHarness.TinyGrammar.Replace("Print = \"print\", Expr, \";\" ;", "Print = \"print\", Nowhere, \";\" ;", StringComparison.Ordinal);
        var line = grammar.Split('\n').ToList().FindIndex(text => text.Contains("Nowhere", StringComparison.Ordinal));

        var run = GeneratorHarness.Run("[Rdpg.Runtime.RdpgParser] partial class P { }", ("/project/Broken.ebnf", grammar));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("RDPG001", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Matches("^[A-Z_]+: ", diagnostic.GetMessage());
        Assert.Contains("Nowhere", diagnostic.GetMessage(), StringComparison.Ordinal);
        AssertAt(diagnostic, "/project/Broken.ebnf", line);
        Assert.Empty(run.HintNames);
    }

    // An analysis error stops generation before plans are built, so recovery
    // rules are never built for a left-recursive grammar.
#pragma verifies RDPG-RECOVERY-009(2), RDPG-SOURCEGEN-004(2)
    [Fact]
    public void LeftRecursionStopsBeforeAnythingIsGenerated()
    {
        var run = GeneratorHarness.Run(
            "[Rdpg.Runtime.RdpgParser] partial class P { }",
            ("/project/Left.ebnf", "@tokens { Main { A: A; } } Start @start = Start, $A | $A;"));

        Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "RDPG001" && diagnostic.GetMessage().StartsWith("LL_LEFT_RECURSION: ", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "RDPG900");
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-007(1)
    [Theory]
    [InlineData(LanguageVersion.CSharp7_3, "7.3")]
    [InlineData(LanguageVersion.CSharp11, "11.0")]
    public void AProjectBelowCSharp12IsAnErrorOnEachTarget(LanguageVersion version, string shown)
    {
        var run = GeneratorHarness.Run(version, "[Rdpg.Runtime.RdpgParser] partial class P { }\n[Rdpg.Runtime.RdpgLexer] partial class L { }", Grammar);

        Assert.Equal(2, run.Diagnostics.Count(diagnostic => diagnostic.Id == "RDPG107"));
        Assert.Contains(run.Diagnostics, diagnostic => diagnostic.GetMessage() ==
            $"'P' carries [RdpgParser], but the project compiles C# {shown}; rdpg generates C# 12.0. Set <LangVersion> to 12.0 or later.");
        AssertAt(run.Diagnostics.First(diagnostic => diagnostic.Id == "RDPG107"), "/project/Source.cs", line: 1);
        Assert.Empty(run.HintNames);
    }

#pragma verifies RDPG-SOURCEGEN-007(1)
    [Fact]
    public void CSharp12IsEnough()
    {
        var run = GeneratorHarness.Run(LanguageVersion.CSharp12, "[Rdpg.Runtime.RdpgParser] partial class P { }\n[Rdpg.Runtime.RdpgLexer] partial class L { }", Grammar);

        Assert.Empty(run.Diagnostics);
        Assert.Equal(2, run.HintNames.Count());
        Assert.Empty(run.CompileErrors);
    }

#pragma verifies RDPG-SOURCEGEN-005(1)
    [Fact]
    public void AGrammarWarningIsAWarning()
    {
        var run = GeneratorHarness.Run(
            "[Rdpg.Runtime.RdpgParser] partial class P { }",
            ("/project/NoStart.ebnf", GeneratorHarness.TinyGrammar.Replace("Program @start =", "Program =", StringComparison.Ordinal)));

        var diagnostic = run.Single("RDPG002");
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.StartsWith("NO_START: ", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("/project/NoStart.ebnf", diagnostic.Location.GetLineSpan().Path);
    }

    // Bad input is a diagnostic, never an exception: every prefix of a real
    // grammar is reported, and none reaches RDPG900.
#pragma verifies RDPG-SOURCEGEN-005(2)
    [Fact]
    public void NoPrefixOfAGrammarMakesRdpgFail()
    {
        var grammar = GeneratorHarness.TinyGrammar;
        for (var length = 0; length <= grammar.Length; length++)
        {
            var build = GrammarBuild.Run(new GrammarText("/project/Cut.ebnf", grammar[..length]), CancellationToken.None);
            Assert.DoesNotContain(build.Diagnostics, diagnostic => diagnostic.Descriptor.Id == "RDPG900");
        }
    }

#pragma verifies RDPG-SOURCEGEN-005(2), RDPG-CONTRACT-003(2)
    [Fact]
    public void AnExceptionFromRdpgIsAnErrorNotAThrow()
    {
        var build = GrammarBuild.Run(new GrammarText("/project/TinyLanguage.ebnf", GeneratorHarness.TinyGrammar), CancellationToken.None);

        // Asking for neither class makes the renderer throw.
        var result = Renderer.Render(build, new GenerationRequest(null, null));

        var failure = Assert.Single(result.Failures).ToDiagnostic();
        Assert.Equal("RDPG900", failure.Id);
        Assert.Equal(DiagnosticSeverity.Error, failure.Severity);
        Assert.StartsWith("rdpg failed on TinyLanguage.ebnf: ArgumentException: ", failure.GetMessage(), StringComparison.Ordinal);
        Assert.Empty(result.Sources);
    }

    private static void AssertAt(Diagnostic diagnostic, string path, int line)
    {
        var span = diagnostic.Location.GetLineSpan();
        Assert.Equal(path, span.Path);
        Assert.Equal(line, span.StartLinePosition.Line);
    }
}
