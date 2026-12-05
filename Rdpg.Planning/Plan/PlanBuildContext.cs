using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;
using Rdpg.Planning.Grammar.LL;

namespace Rdpg.Planning.Plan;

public sealed class PlanBuildContext
{
    public PlanBuildContext(GrammarModel grammarProgram, AnalysisResult analysisResult, IInterner interner)
    {
        GrammarModel = grammarProgram;
        Analysis = analysisResult;
        Interner = interner;
        DecisionPlanner = new(this);
        StartTokenResolver = new(this, DecisionPlanner);
    }

    public GrammarModel GrammarModel { get; }
    public AnalysisResult Analysis { get; }
    public IInterner Interner { get; }
    public List<PlanFunction> Functions { get; } = [];
    public List<PlanPrattTable> PrattTables { get; } = [];
    public List<PlanPrattExpr> PrattExprs { get; } = [];
    public Dictionary<int, LLDecisionPlan> DecisionByRule { get; set; } = [];
    public HashSet<int> OptionalRules { get; set; } = [];
    public HashSet<int> RepeatRules { get; set; } = [];
    public Dictionary<int, BnfRule> BnfByRule { get; set; } = [];
    public Dictionary<int, List<TokenId>> FirstTokensByRule { get; set; } = [];
    public Dictionary<int, int> RuleStartSetIds { get; set; } = [];
    public PlanTokenSetPool TokenSets { get; } = new();
    public PlanDecisionPlanner DecisionPlanner { get; }
    public PlanStartTokenResolver StartTokenResolver { get; }
}



