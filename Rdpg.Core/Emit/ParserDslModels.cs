namespace Rdpg.Core.Emit;

public enum ParserDslSectionKind : byte
{
    Tokens,
    Names,
    TokenSets,
    SplitPolicies,
    Guards,
    Decisions,
    Recovery,
    Pratt,
    Units
}

public sealed record ParserDslProgram(
    IReadOnlyList<EmitToken> Tokens,
    IReadOnlyList<EmitRuleName> Rules,
    IReadOnlyList<EmitOPScopeName> OPScopeTargets,
    IReadOnlyList<EmitTokenSet> TokenSets,
    IReadOnlyList<EmitSplitMode> SplitModes,
    IReadOnlyList<EmitSplitMapping> SplitMappings,
    IReadOnlyList<EmitGuardPlan> GuardPlans,
    IReadOnlyList<EmitGuardNode> GuardNodes,
    IReadOnlyList<EmitGuardAtom> GuardAtoms,
    IReadOnlyList<EmitGuardPatternDispatch> GuardPatternDispatch,
    IReadOnlyList<EmitGuardRulePayload> GuardRules,
    IReadOnlyList<EmitDecisionPlan> Decisions,
    IReadOnlyDictionary<int, EmitDecisionPlan> DecisionById,
    IReadOnlyList<EmitDecisionFunction> DecisionFunctions,
    IReadOnlyList<EmitRecoveryFunc> RecoveryFuncs,
    IReadOnlyList<EmitPrattSpec> PrattSpecs,
    IReadOnlyList<EmitSection> Units)
{
    public IReadOnlyList<EmitSoftToken> SoftTokens { get; init; } = [];

    // Node kinds the host builds, listed after the rules' kinds.
    public IReadOnlyList<string> HostNodes { get; init; } = [];

    // The grammar's generated lexer, when it has a @lexer block (RDPG-LEX-016).
    public EmitLexer? Lexer { get; init; }

    // The @start rule's id, or -1 when the grammar declares none.
    public int StartRule { get; init; } = -1;

    public static ParserDslProgram Build(IEnumerable<EmitSection> program)
    {
        IReadOnlyList<EmitToken> tokens = [];
        IReadOnlyList<EmitSoftToken> softTokens = [];
        IReadOnlyList<string> hostNodes = [];
        var startRule = -1;
        EmitLexer? lexer = null;
        IReadOnlyList<EmitRuleName> rules = [];
        IReadOnlyList<EmitOPScopeName> opScopeTargets = [];
        IReadOnlyList<EmitTokenSet> tokenSets = [];
        IReadOnlyList<EmitSplitMode> splitModes = [];
        IReadOnlyList<EmitSplitMapping> splitMappings = [];
        IReadOnlyList<EmitGuardPlan> guardPlans = [];
        IReadOnlyList<EmitGuardNode> guardNodes = [];
        IReadOnlyList<EmitGuardAtom> guardAtoms = [];
        IReadOnlyList<EmitGuardPatternDispatch> guardPatternDispatch = [];
        IReadOnlyList<EmitGuardRulePayload> guardRules = [];
        IReadOnlyList<EmitDecisionPlan> decisions = [];
        IReadOnlyList<EmitDecisionFunction> decisionFunctions = [];
        IReadOnlyList<EmitRecoveryFunc> recoveryFuncs = [];
        IReadOnlyList<EmitPrattSpec> prattSpecs = [];
        var units = new List<EmitSection>();

        foreach (var item in program)
        {
            switch (item)
            {
                case EmitTokensTable tokensTable:
                    tokens = tokensTable.Tokens;
                    softTokens = tokensTable.SoftTokens ?? [];
                    break;
                case EmitNameTable nameTable:
                    rules = nameTable.Rules;
                    opScopeTargets = nameTable.OPScopeTargets;
                    hostNodes = nameTable.HostNodes ?? [];
                    startRule = nameTable.StartRule;
                    break;
                case EmitTokenSetsTable tokenSetsTable:
                    tokenSets = tokenSetsTable.TokenSets;
                    break;
                case EmitSplitPoliciesTable splitPoliciesTable:
                    splitModes = splitPoliciesTable.Modes;
                    splitMappings = splitPoliciesTable.Mappings;
                    break;
                case EmitGuardsTable guardsTable:
                    guardPlans = guardsTable.GuardPlans;
                    guardNodes = guardsTable.GuardNodes;
                    guardAtoms = guardsTable.GuardAtoms;
                    guardPatternDispatch = guardsTable.GuardPatternDispatch;
                    guardRules = guardsTable.GuardRules;
                    break;
                case EmitDecisionsTable decisionsTable:
                    decisions = decisionsTable.Decisions;
                    decisionFunctions = decisionsTable.Functions;
                    break;
                case EmitRecoveryTable recoveryTable:
                    recoveryFuncs = recoveryTable.RecoveryFuncs;
                    break;
                case EmitPrattTable prattTable:
                    prattSpecs = prattTable.PrattSpecs;
                    break;
                case EmitParserFunction function:
                    units.Add(function);
                    break;
                case EmitPrattUnit prattUnit:
                    units.Add(prattUnit);
                    break;
                case EmitLexer lexerSection:
                    lexer = lexerSection;
                    break;
            }
        }

        var decisionById = decisions.ToDictionary(plan => plan.PlanId);
        return new ParserDslProgram(
            tokens,
            rules,
            opScopeTargets,
            tokenSets,
            splitModes,
            splitMappings,
            guardPlans,
            guardNodes,
            guardAtoms,
            guardPatternDispatch,
            guardRules,
            decisions,
            decisionById,
            decisionFunctions,
            recoveryFuncs,
            prattSpecs,
            units)
        {
            SoftTokens = softTokens,
            HostNodes = hostNodes,
            Lexer = lexer,
            StartRule = startRule
        };
    }
}

public abstract record ParserExpr;
public sealed record ParserVarExpr(string Name) : ParserExpr;
public sealed record ParserIntExpr(int Value) : ParserExpr;
public sealed record ParserBoolExpr(bool Value) : ParserExpr;
public sealed record ParserStringExpr(string Value) : ParserExpr;
public sealed record ParserCallExpr(string Name, IReadOnlyList<ParserExpr> Args) : ParserExpr;
public sealed record ParserUnaryExpr(string Op, ParserExpr Operand) : ParserExpr;
public sealed record ParserBinaryExpr(string Op, ParserExpr Left, ParserExpr Right) : ParserExpr;

public abstract record ParserStmt;
public sealed record ParserBlockStmt(IReadOnlyList<ParserStmt> Statements) : ParserStmt;
public sealed record ParserLocalStmt(string Name, string TypeName, ParserExpr? Init) : ParserStmt;
public sealed record ParserAssignStmt(string Name, ParserExpr Value) : ParserStmt;
public sealed record ParserExprStmt(ParserExpr Expr) : ParserStmt;
public sealed record ParserReturnStmt(ParserExpr? Value) : ParserStmt;
public sealed record ParserIfStmt(ParserExpr Condition, ParserStmt ThenBody, ParserStmt? ElseBody) : ParserStmt;
public sealed record ParserWhileStmt(ParserExpr Condition, ParserStmt Body) : ParserStmt;
public sealed record ParserSwitchStmt(ParserExpr Expr, IReadOnlyList<ParserSwitchCase> Cases, ParserStmt? DefaultBody) : ParserStmt;
public sealed record ParserBreakStmt : ParserStmt;
public sealed record ParserContinueLoopStmt : ParserStmt;

public sealed record ParserSwitchCase(IReadOnlyList<ParserCaseLabel> Labels, ParserStmt Body);
public abstract record ParserCaseLabel;
public sealed record ParserTokenCaseLabel(int TokenId) : ParserCaseLabel;
public sealed record ParserIntCaseLabel(int Value) : ParserCaseLabel;
