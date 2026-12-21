using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Text;

namespace Rdpg.Planning.Grammar;

public sealed class GuardCompiler
{
    private readonly AstGrammar ast;
    private readonly SymbolContext sym;
    private readonly SymbolResolver resolver;
    private readonly IInterner interner;
    private readonly DiagSink diags;
    private readonly GrammarModel grammarModel;
    private readonly Dictionary<(OPSpecId, int), int> cache = [];
    private readonly GrammarBuilder builder;
    private readonly Dictionary<AstGuardExprKind, IGuardExprCompiler> exprCompilers;
    private readonly Dictionary<AstRefKind, IGuardRefCompiler> refCompilers;
    private readonly LL.EbnfToBnfLowerer groupLowerer;

    public GuardCompiler(
        AstGrammar ast,
        SymbolContext sym,
        SymbolResolver resolver,
        IInterner interner,
        DiagSink diags,
        GrammarModel grammarModel)
    {
        this.ast = ast;
        this.sym = sym;
        this.resolver = resolver;
        this.interner = interner;
        this.diags = diags;
        this.grammarModel = grammarModel;
        builder = grammarModel.CreateBuilder();
        groupLowerer = new(grammarModel, resolver, diags, new LL.SyntheticRuleLowerer(grammarModel, interner));

        var childCompiler = new GuardChildrenCompiler();
        exprCompilers = new()
        {
            [AstGuardExprKind.Or] = childCompiler,
            [AstGuardExprKind.And] = childCompiler,
            [AstGuardExprKind.Not] = new GuardNotCompiler(),
            [AstGuardExprKind.Atom] = new GuardAtomCompiler(),
            [AstGuardExprKind.Split] = new GuardSplitCompiler()
        };

        refCompilers = new()
        {
            [AstRefKind.Token] = new GuardTokenRefCompiler(),
            [AstRefKind.String] = new GuardStringRefCompiler(),
            [AstRefKind.Pattern] = new GuardPatternRefCompiler(),
            [AstRefKind.Rule] = new GuardRuleRefCompiler(),
            [AstRefKind.Group] = new GuardGroupRefCompiler()
        };
    }

    public int RequestGuardPlan(AstGuard guard, OPSpecId specId)
    {
        if (cache.TryGetValue((specId, guard.NodeId), out var idx))
        {
            return idx;
        }

        var planIdx = CompileGuard(guard, specId);
        cache[(specId, guard.NodeId)] = planIdx;
        return planIdx;
    }

    // An `@attach` rule's guard: its level, then its own guard if it has one. The
    // level is asked first, so a rule ruled out there runs no trial.
    public int RequestLevelGuardPlan(int level, SourceSpan span, AstGuard? guard, OPSpecId specId)
    {
        GuardExpr root = new GuardAtomExpr(builder.AddLevelGuardAtom(level, span), span);
        if (guard is not null)
        {
            root = new GuardAndExpr([root, CompileGuardExpr(guard.Expr, specId)], guard.Span);
        }

        return builder.AddGuardPlan(guard?.Limit ?? 0, root, guard?.Span ?? span);
    }

    private int CompileGuard(AstGuard guard, OPSpecId specId)
    {
        var limit = guard.Limit ?? 0;
        var root = CompileGuardExpr(guard.Expr, specId);
        return builder.AddGuardPlan(limit, root, guard.Span);
    }

    private GuardExpr CompileGuardExpr(AstGuardExpr expr, OPSpecId specId)
    {
        if (!exprCompilers.TryGetValue(expr.Kind, out var compiler))
        {
            diags.Error(expr.Span, "GUARD_BAD", "Unsupported guard expression node.");
            return new GuardAtomExpr(builder.AddGuardAtom(AstGuardAtomKind.Try, Array.Empty<GuardAtomArgument>(), expr.Span), expr.Span);
        }

        return compiler.Compile(this, expr, specId);
    }

    private GuardAtomPlan CompileGuardAtom(AstGuardAtom atom, OPSpecId specId)
    {
        var args = new List<GuardAtomArgument>();

        foreach (var rf in atom.Args)
        {
            if (!refCompilers.TryGetValue(rf.Kind, out var compiler))
            {
                diags.Error(rf.Span, "GUARD_REF_BAD", "Guard atom args must be token refs or %pattern refs.");
                continue;
            }

            if (rf.Kind == AstRefKind.Group && atom.Kind != AstGuardAtomKind.Try)
            {
                diags.Error(rf.Span, "GUARD_REF_BAD", "Only @try accepts a parenthesised alternative as an argument.");
                continue;
            }

            compiler.Compile(this, rf, specId, args);
        }

        if (atom.Kind is AstGuardAtomKind.Any or AstGuardAtomKind.Sequence)
        {
            ValidateTokenOnlyAtomArgs(atom, args, atom.Args);
        }

        return builder.AddGuardAtom(atom.Kind, [.. args], atom.Span);
    }

    private void ValidateTokenOnlyAtomArgs(AstGuardAtom atom, IReadOnlyList<GuardAtomArgument> args, IReadOnlyList<AstRef> refs)
    {
        if (args.Count == 0)
        {
            return;
        }

        var atomName = atom.Kind == AstGuardAtomKind.Any ? "@any" : "@sequence";
        var len = Math.Min(args.Count, refs.Count);

        for (var i = 0; i < len; i++)
        {
            var arg = args[i];
            if (arg.Kind != GuardArgKind.Pattern)
            {
                continue;
            }

            diags.Error(atom.Span, "GUARD_ARG_KIND", $"{atomName} only accepts token/string arguments; pattern arguments are not allowed.");
            diags.Error(refs[i].Span, "GUARD_ARG_KIND", "This argument resolves to a pattern, which is not allowed for this guard atom.");
        }
    }

    private interface IGuardExprCompiler
    {
        GuardExpr Compile(GuardCompiler compiler, AstGuardExpr expr, OPSpecId specId);
    }

    private sealed class GuardChildrenCompiler : IGuardExprCompiler
    {
        public GuardExpr Compile(GuardCompiler compiler, AstGuardExpr expr, OPSpecId specId)
        {
            IReadOnlyList<AstGuardExpr> children = expr switch
            {
                AstGuardOrExpr orExpr => orExpr.Children,
                AstGuardAndExpr andExpr => andExpr.Children,
                _ => []
            };

            var childNodes = new GuardExpr[children.Count];
            for (var i = 0; i < children.Count; i++)
            {
                childNodes[i] = compiler.CompileGuardExpr(children[i], specId);
            }

            return expr.Kind == AstGuardExprKind.Or
                ? new GuardOrExpr(childNodes, expr.Span)
                : new GuardAndExpr(childNodes, expr.Span);
        }
    }

    private sealed class GuardNotCompiler : IGuardExprCompiler
    {
        public GuardExpr Compile(GuardCompiler compiler, AstGuardExpr expr, OPSpecId specId)
        {
            if (expr is not AstGuardNotExpr notExpr)
            {
                compiler.diags.Error(expr.Span, "GUARD_BAD", "Expected negation guard expression.");
                return new GuardNotExpr(new GuardAtomExpr(compiler.builder.AddGuardAtom(AstGuardAtomKind.Try, Array.Empty<GuardAtomArgument>(), expr.Span), expr.Span), expr.Span);
            }

            return new GuardNotExpr(compiler.CompileGuardExpr(notExpr.Child, specId), expr.Span);
        }
    }

    private sealed class GuardAtomCompiler : IGuardExprCompiler
    {
        public GuardExpr Compile(GuardCompiler compiler, AstGuardExpr expr, OPSpecId specId)
        {
            if (expr is not AstGuardAtomExpr atomExpr)
            {
                compiler.diags.Error(expr.Span, "GUARD_BAD", "Expected guard atom expression.");
                return new GuardAtomExpr(compiler.builder.AddGuardAtom(AstGuardAtomKind.Try, Array.Empty<GuardAtomArgument>(), expr.Span), expr.Span);
            }

            var atomPlan = compiler.CompileGuardAtom(atomExpr.Atom, specId);
            return new GuardAtomExpr(atomPlan, expr.Span);
        }
    }

    private sealed class GuardSplitCompiler : IGuardExprCompiler
    {
        public GuardExpr Compile(GuardCompiler compiler, AstGuardExpr expr, OPSpecId specId)
        {
            if (expr is not AstGuardSplitExpr splitExpr)
            {
                compiler.diags.Error(expr.Span, "GUARD_BAD", "Expected @split(mode, ...) guard wrapper.");
                return new GuardSplitExpr(
                    new SplitModeId(-1),
                    new GuardAtomExpr(
                        compiler.builder.AddGuardAtom(AstGuardAtomKind.Try, Array.Empty<GuardAtomArgument>(), expr.Span),
                        expr.Span),
                    expr.Span);
            }

            var splitModeId = compiler.resolver.ResolveSplitMode(splitExpr.Mode.TextId, splitExpr.Mode.Span);
            return new GuardSplitExpr(splitModeId, compiler.CompileGuardExpr(splitExpr.Child, specId), expr.Span);
        }
    }

    private interface IGuardRefCompiler
    {
        void Compile(GuardCompiler compiler, AstRef rf, OPSpecId specId, List<GuardAtomArgument> args);
    }

    private sealed class GuardTokenRefCompiler : IGuardRefCompiler
    {
        public void Compile(GuardCompiler compiler, AstRef rf, OPSpecId specId, List<GuardAtomArgument> args)
        {
            if (rf is not AstTokenRef tokenRef)
            {
                compiler.diags.Error(rf.Span, "GUARD_REF_BAD", "Expected token guard argument.");
                return;
            }

            var text = compiler.interner.Get(tokenRef.Identifier.TextId);
            if (text.StartsWith("$", StringComparison.Ordinal))
            {
                text = text[1..];
            }

            var internedTextId = compiler.interner.Intern(text);
            var tok = compiler.resolver.ResolveTokenByName(internedTextId, tokenRef.Span);
            args.Add(new(GuardArgKind.Token, tok.Value));
        }
    }

    private sealed class GuardStringRefCompiler : IGuardRefCompiler
    {
        public void Compile(GuardCompiler compiler, AstRef rf, OPSpecId specId, List<GuardAtomArgument> args)
        {
            if (rf is not AstStringRef stringRef)
            {
                compiler.diags.Error(rf.Span, "GUARD_REF_BAD", "Expected string guard argument.");
                return;
            }

            var tok = compiler.resolver.ResolveTokenByLiteral(stringRef.Literal.TextId, stringRef.Span);
            args.Add(new(GuardArgKind.Token, tok.Value));
        }
    }

    private sealed class GuardPatternRefCompiler : IGuardRefCompiler
    {
        public void Compile(GuardCompiler compiler, AstRef rf, OPSpecId specId, List<GuardAtomArgument> args)
        {
            if (rf is not AstPatternRef patternRef)
            {
                compiler.diags.Error(rf.Span, "GUARD_REF_BAD", "Expected pattern guard argument.");
                return;
            }

            var text = compiler.interner.Get(patternRef.Identifier.TextId);
            if (text.StartsWith("%", StringComparison.Ordinal))
            {
                text = text[1..];
            }

            var internedTextId = compiler.interner.Intern(text);
            // RDPG-GRAMMAR-016(5): a `@pattern` rule becomes a pattern of the entry
            // whose guard names it. A guard outside any entry has no patterns.
            if (specId.Value >= 0
                && !compiler.sym.PatternByName.ContainsKey((specId, internedTextId))
                && compiler.sym.RuleDeclByName.TryGetValue(internedTextId, out var decl)
                && decl.Attrs.Any(attr => attr.Name == AstAttrName.Pattern)
                && compiler.sym.GlobalRuleByName.TryGetValue(internedTextId, out var ruleId))
            {
                var created = new PatternId(compiler.grammarModel.Patterns.Count);
                compiler.grammarModel.Patterns.Add(new(created, internedTextId, specId, ruleId, decl.Span));
                compiler.sym.PatternByName[(specId, internedTextId)] = created;
            }

            var pid = compiler.resolver.ResolvePattern(specId, internedTextId, patternRef.Span);
            args.Add(new(GuardArgKind.Pattern, pid.Value));
        }
    }

    private sealed class GuardRuleRefCompiler : IGuardRefCompiler
    {
        public void Compile(GuardCompiler compiler, AstRef rf, OPSpecId specId, List<GuardAtomArgument> args)
        {
            if (rf is not AstRuleRef ruleRef)
            {
                compiler.diags.Error(rf.Span, "GUARD_REF_BAD", "Expected rule guard argument.");
                return;
            }

            var text = compiler.interner.Get(ruleRef.Identifier.TextId);
            if (text.StartsWith("#", StringComparison.Ordinal))
            {
                text = text[1..];
            }

            var internedTextId = compiler.interner.Intern(text);
            if (compiler.sym.PatternByName.TryGetValue((specId, internedTextId), out var pid))
            {
                args.Add(new(GuardArgKind.Pattern, pid.Value));
                return;
            }

            pid = new(compiler.grammarModel.Patterns.Count);
            var ruleId = compiler.resolver.ResolveRuleGlobal(internedTextId, ruleRef.Span);
            compiler.grammarModel.Patterns.Add(new(pid, internedTextId, specId, ruleId, ruleRef.Span));
            compiler.sym.PatternByName[(specId, internedTextId)] = pid;
            args.Add(new(GuardArgKind.Pattern, pid.Value));
        }
    }

    // `( ":" | "=" )` tries whichever alternative matches: the group is lowered
    // to a synthetic rule and tried the way a named rule is.
    private sealed class GuardGroupRefCompiler : IGuardRefCompiler
    {
        public void Compile(GuardCompiler compiler, AstRef rf, OPSpecId specId, List<GuardAtomArgument> args)
        {
            if (rf is not AstGroupRef groupRef)
            {
                compiler.diags.Error(rf.Span, "GUARD_REF_BAD", "Expected parenthesised guard argument.");
                return;
            }

            var ruleId = compiler.groupLowerer.LowerGuardGroup(
                groupRef,
                compiler.interner,
                specId.Value >= 0 ? specId : null);
            var pid = new PatternId(compiler.grammarModel.Patterns.Count);
            compiler.grammarModel.Patterns.Add(new(pid, compiler.grammarModel.Rules[ruleId.Value].NameTextId, specId, ruleId, groupRef.Span));
            args.Add(new(GuardArgKind.Pattern, pid.Value));
        }
    }
}


