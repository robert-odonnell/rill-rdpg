using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public sealed class GrammarPassContext(
    AstGrammar ast,
    GrammarModel grammarModel,
    IInterner interner,
    DiagSink diags)
{
    public AstGrammar Ast { get; } = ast;
    public GrammarModel GrammarModel { get; } = grammarModel;
    public IInterner Interner { get; } = interner;
    public DiagSink Diags { get; } = diags;

    public SymbolContext Symbols { get; set; } = new();
    public SymbolResolver? Resolver { get; set; }
}


