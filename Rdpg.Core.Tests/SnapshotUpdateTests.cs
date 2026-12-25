using Rdpg.Core.Emit;
using System.IO;
using Xunit;

namespace Rdpg.Core.Tests;

public sealed class SnapshotUpdateTests
{
    private const string UpdateEnvVar = "RDPG_UPDATE_SNAPSHOTS";

    private const string Grammar = """
        @tokens
        {
          Main
          {
            A: A;
            B: B;
          }
        }

        Start @start = Item, [Item] ;
        Item = $A | $B ;
        """;

    private const string PrattGrammar = """
        @tokens
        {
          Main
          {
            Number: Number;
            "(": LeftParen;
            ")": RightParen;
            "+": Plus;
            "*": Star;
          }
        }

        Start @start = Expr ;
        Expr @op(Expr) = Atom ;

        @operators Expr
        {
          @level p10 { @left: "+"; }
          @level p20 { @left: "*"; }
          @level p30 { @suffix: CallSuffix @virtual; }
        }

        Atom = $Number | "(", Expr, ")" ;
        CallSuffix = "(", ")" ;
        """;

    private const string SplitGrammar = """
            @tokens
            {
              Main
              {
                Identifier: Identifier;
                "<": LessThan;
                ">": GreaterThan;
                ">>": RightShift;
                ">>>": RightShift3;
                "(": LeftParen;
                ")": RightParen;
              }
            }

            @split
            {
              angle: ">>" -> ">", ">";
              angle: ">>>" -> ">", ">", ">";
            }

            Start @start = Expr ;
            Expr @op(Expr) = Atom ;

            @operators Expr
            {
              @level p95
              {
                @suffix: TypeArgsCall @virtual @guard
                {
                  @split(angle, @any("<") && @try(TypeArgs, "("))
                };
              }
            }

            Atom = $Identifier ;
            TypeArgs = "<", $Identifier, ">" ;
            TypeArgsCall = TypeArgs, "(", ")" ;
            """;

#pragma verifies RDPG-CONFORM-007(3)
    [Fact]
    public void UpdateSnapshots()
    {
        if (!ShouldUpdateSnapshots())
        {
            return;
        }

        var repoRoot = FindRepoRoot();
        var snapshotDir = Path.Combine(repoRoot, "Rdpg.Core.Tests", "Snapshots");

        UpdateParserSnapshots(snapshotDir);
        UpdateTokenSetSnapshots(snapshotDir);
        UpdateDispatchSnapshots(snapshotDir);
        UpdateGenerationSnapshots(repoRoot, snapshotDir);
        UpdateRuntimeFixtureParsers();
    }

    private static void UpdateRuntimeFixtureParsers()
    {
        foreach (var (grammar, parser) in GeneratedFixtureFreshnessTests.Fixtures)
        {
            foreach (var (path, text) in GeneratedFixtureFreshnessTests.Render(grammar, parser))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }
        }
    }

    private static bool ShouldUpdateSnapshots()
        => string.Equals(Environment.GetEnvironmentVariable(UpdateEnvVar), "1", StringComparison.Ordinal);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Rdpg.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repo root.");
    }

    private static void UpdateParserSnapshots(string snapshotDir)
    {
        WriteSnapshot(Path.Combine(snapshotDir, "parser.events.golden.dsl"), TestPipelineHelpers.GenerateParserDsl(Grammar));
        WriteSnapshot(Path.Combine(snapshotDir, "parser.pratt.events.golden.dsl"), TestPipelineHelpers.GenerateParserDsl(PrattGrammar));
        WriteSnapshot(Path.Combine(snapshotDir, "parser.split.events.golden.dsl"), TestPipelineHelpers.GenerateParserDsl(SplitGrammar));
    }

    private static void UpdateTokenSetSnapshots(string snapshotDir)
    {
        WriteSnapshot(
            Path.Combine(snapshotDir, "token-sets.golden.dslfrag"),
            TestPipelineHelpers.GenerateParserDslSection(Grammar, ParserDslSectionKind.TokenSets));
        WriteSnapshot(
            Path.Combine(snapshotDir, "recovery.branch.golden.dslfrag"),
            TestPipelineHelpers.GenerateParserDslSection(Grammar, ParserDslSectionKind.Recovery));
    }


    private static void UpdateDispatchSnapshots(string snapshotDir)
    {
        var kinds = new (EmitDispatchKind Kind, string Snapshot)[]
        {
            (EmitDispatchKind.Switch1, "dispatch.switch1.golden.dslfrag"),
            (EmitDispatchKind.IfChain1, "dispatch.ifchain1.golden.dslfrag"),
            (EmitDispatchKind.SwitchK, "dispatch.switchk.golden.dslfrag"),
            (EmitDispatchKind.GuardedDispatch, "dispatch.guarded.golden.dslfrag"),
            (EmitDispatchKind.Fallback, "dispatch.fallback.golden.dslfrag")
        };

        foreach (var (kind, snapshot) in kinds)
        {
            var dsl = ParserDslProgram.Build(DispatchPlanGoldenTests.BuildParserProgram(kind));
            var decisions = ParserDslPrettyPrinter.PrintSection(dsl, ParserDslSectionKind.Decisions);
            WriteSnapshot(Path.Combine(snapshotDir, snapshot), decisions);
        }
    }

    private static void UpdateGenerationSnapshots(string repoRoot, string snapshotDir)
    {
        var generationDir = Path.Combine(snapshotDir, "Generation");
        UpdateFixture(
            "simple",
            Path.Combine(repoRoot, "Rdpg.Core.Tests", "Fixtures", "simple-generation.ebnf"));
        UpdateFixture("peek2", Path.Combine(repoRoot, "Rdpg.Core.Tests", "Fixtures", "peek2.ebnf"));
        UpdateFixture(
            "complex-language",
            Path.Combine(repoRoot, "fixtures", "complex-language.ebnf"));

        return;

        void UpdateFixture(string snapshotName, string fixturePath)
        {
            var grammar = File.ReadAllText(fixturePath);
            WriteSnapshot(
                Path.Combine(generationDir, $"{snapshotName}.parser.cs.golden"),
                TestPipelineHelpers.GenerateParserProgramCSharp(grammar));
        }
    }

    private static void WriteSnapshot(string path, string contents)
    {
        var normalized = TestPipelineHelpers.Normalize(contents);
        File.WriteAllText(path, normalized + "\n");
    }

}
