using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public sealed class GrammarPipeline(IInterner interner, DiagSink diags)
{
    public GrammarModel Lower(AstGrammar ast)
    {
        var program = new GrammarModel();
        var ctx = new GrammarPassContext(ast, program, interner, diags);

        new SymbolCollectionPass().Run(ctx);
        new LLBlockLoweringPass().Run(ctx);
        new PrattLoweringPass().Run(ctx);
        new OPLocalRuleLoweringPass().Run(ctx);

        program.SetSymbolContext(ctx.Symbols, ctx.Resolver);
        CheckHostNodes(program);

        return program;
    }

    // A host-built node kind shares the node enum with every rule's kind.
    private void CheckHostNodes(GrammarModel program)
    {
        var names = program.Rules.Select(rule => rule.NameTextId).ToHashSet();
        foreach (var (name, span) in program.HostNodes)
        {
            if (!names.Add(name))
            {
                diags.Error(span, "NODES_DUPLICATE", $"'{interner.Get(name)}' is already a node kind.");
            }
        }
    }
}

