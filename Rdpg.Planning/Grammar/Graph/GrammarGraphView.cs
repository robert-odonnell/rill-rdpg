using System.Runtime.CompilerServices;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar.Graph;

public static class GrammarGraphView
{
    private static readonly ConditionalWeakTable<GrammarModel, CachedGraph> Cache = new();

    public static GrammarGraph GetOrBuild(GrammarModel grammarProgram, IInterner interner)
    {
        ArgumentNullException.ThrowIfNull(grammarProgram);
        ArgumentNullException.ThrowIfNull(interner);

        var cached = Cache.GetOrCreateValue(grammarProgram);
        lock (cached)
        {
            if (cached.Graph is not null)
            {
                if (!ReferenceEquals(cached.Interner, interner))
                {
                    throw new InvalidOperationException("GrammarGraph was already built with a different interner instance for this GrammarModel.");
                }

                return cached.Graph;
            }

            cached.Interner = interner;
            cached.Graph = GrammarGraphBuilder.Build(grammarProgram, interner);
            return cached.Graph;
        }
    }

    private sealed class CachedGraph
    {
        public IInterner? Interner { get; set; }
        public GrammarGraph? Graph { get; set; }
    }
}

