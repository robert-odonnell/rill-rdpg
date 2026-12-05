using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar.LL;

namespace Rdpg.Planning.Grammar;

public sealed class AnalysisPipeline(IInterner interner, DiagSink diags)
{
    private static readonly AstGrammar EmptyAst = new(-1, SourceSpan.Empty, Array.Empty<AstBlock>());

    public AnalysisResult Analyze(GrammarModel grammarProgram)
    {
        ArgumentNullException.ThrowIfNull(grammarProgram);
        grammarProgram.ThrowIfFinalized();

        var ctx = new GrammarPassContext(EmptyAst, grammarProgram, interner, diags)
        {
            Symbols = grammarProgram.SymbolContext ?? new SymbolContext(),
            Resolver = grammarProgram.SymbolResolver
        };

        // First, because a split rule's FIRST set takes the composites its mode
        // splits (RDPG-ANALYSIS-018).
        new SplitPolicyAnalysisPass().Run(ctx);
        new LLSetComputationPass().Run(ctx);
        new RecoveryTokenSetPass().Run(ctx);
        new ReachabilityPass().Run(ctx);
        new GuardOptimizationPass().Run(ctx);
        new GrammarValidationPass().Run(ctx);

        // Analyse reports conflicts as diagnostics/policies but does not commit dispatch shapes.
        new ConflictPlanner(grammarProgram, diags, interner, emitDiagnostics: true).BuildDecisionPlans();
        var result = AnalysisResult.Capture(grammarProgram);
        grammarProgram.ResetLLDecisionStorage();
        return result;
    }
}

