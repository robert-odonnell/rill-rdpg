using System.Globalization;
using Rdpg.Core.Ast;
using Rdpg.Core.Diag;
using Rdpg.Core.Emit;
using Rdpg.Core.Text;
using Rdpg.Planning.Grammar;

namespace Rdpg.Planning.Lexing;

// Turns a grammar's `@lexer` block into the tables of a generated lexer
// (RDPG-LEX). Every check of the chapter reports here; a block with errors
// yields no tables.
public sealed class LexerBuilder(IInterner interner, DiagSink diags)
{
    private const string EndOfInputKind = "EndOfInput";
    private const string ErrorKind = "Error";
    private const string InvalidCharacter = "InvalidCharacter";

    private readonly Dictionary<string, AstLexDecl> names = [];
    private readonly Dictionary<string, Rx?> resolved = [];
    private readonly HashSet<string> resolving = [];
    private readonly Dictionary<UnicodeCategory, CodeUnitSet> categorySets = [];
    private readonly List<string> errorCodes = [InvalidCharacter];
    private readonly List<(string Key, IReadOnlyList<EmitLexKeyword> Words)> keywordSets = [];
    private readonly List<(string Name, int[] Tokens)> afterSets = [];
    private readonly List<CodeUnitSet> aheadSets = [];
    private readonly Dictionary<string, int> modeIndex = [];
    private readonly HashSet<int> pushedModes = [];
    private readonly Dictionary<AstLexSpellingAnnotation, Properties> spellingProperties = [];

    private GrammarModel model = null!;
    private Dictionary<string, int> tokenByName = [];
    private Dictionary<string, int> tokenByLiteral = [];
    private Dictionary<string, List<int>> tokensByGroup = [];
    private string?[] spellingOf = [];
    private bool usesUnicode;
    private int errorCount;

    public EmitLexer? Build(AstGrammar grammar, GrammarModel grammarModel)
    {
        var blocks = grammar.Blocks.OfType<AstLexerBlock>().ToList();
        if (blocks.Count == 0)
        {
            return null;
        }

        errorCount = diags.Items.Count(item => item.Severity == DiagSeverity.Error);
        foreach (var extra in blocks.Skip(1))
        {
            Error(extra.Span, "LEX_BLOCK_DUPLICATE", "A grammar may contain at most one @lexer block.");
        }

        model = grammarModel;
        IndexTokens();
        var block = blocks[0];
        var modes = CollectNames(block);
        if (modes.Count == 0)
        {
            Error(block.Span, "LEX_NO_MODE", "A @lexer block must declare at least one @mode.");
            return null;
        }

        var errorToken = model.Tokens.FindIndex(token => KindName(token.Id.Value) == ErrorKind);
        if (errorToken < 0)
        {
            Error(block.Span, "LEX_NO_ERROR_KIND", "A grammar with a @lexer block must declare a token kind named Error.");
        }

        RegisterErrorCodes(block);
        var newline = ResolveNewline(block);
        if (newline is null && UsesNewlineGuard(grammar))
        {
            Error(block.Span, "LEX_NEWLINE_UNDECLARED", "The grammar uses the @newline guard, so its @lexer block must declare @newline.");
        }

        var levels = modes.Select(BuildLevel).ToList();
        var parents = ResolveParents(modes);
        var effective = modes.Select((_, index) => Effective(index, levels, parents)).ToList();
        CheckSpellingAnnotations(levels, effective);
        CheckPops(modes, effective);
        CheckProduced(levels, effective);
        if (HasNewErrors())
        {
            return null;
        }

        var sets = new List<CodeUnitSet>(aheadSets);
        if (newline is not null)
        {
            sets.Add(newline);
        }

        foreach (var alternative in effective.SelectMany(mode => mode.Trivia.Concat(mode.Tokens)))
        {
            RxWalker.CollectSets(alternative.Expr, sets);
        }

        var alphabet = new CodeUnitAlphabet(sets);
        var automata = effective.Select(mode => (
            Trivia: Automaton(mode.Trivia, alphabet),
            Tokens: Automaton(mode.Tokens, alphabet))).ToList();
        CheckKeywords(levels, alphabet);
        for (var index = 0; index < modes.Count; index++)
        {
            CheckShadowedSpellings(modes[index], effective[index], automata[index].Tokens, alphabet);
        }

        if (HasNewErrors())
        {
            return null;
        }

        return Assemble(errorToken, modes, effective, automata, alphabet, newline);
    }

    // ---- tokens -------------------------------------------------------------

    private void IndexTokens()
    {
        tokenByName = [];
        tokenByLiteral = [];
        tokensByGroup = [];
        spellingOf = new string?[model.Tokens.Count];
        foreach (var token in model.Tokens)
        {
            var id = token.Id.Value;
            var group = interner.Get(token.GroupNameTextId);
            if (!tokensByGroup.TryGetValue(group, out var members))
            {
                tokensByGroup[group] = members = [];
            }

            members.Add(id);
            switch (token.Key)
            {
                case AstTokenIdentKey ident:
                    tokenByName.TryAdd(interner.Get(ident.Identifier.TextId), id);
                    break;
                case AstTokenStringKey literal:
                    var raw = interner.Get(literal.Literal.TextId);
                    tokenByLiteral.TryAdd(raw, id);
                    spellingOf[id] = raw[1..^1];
                    break;
            }
        }
    }

    private string KindName(int tokenId) => interner.Get(model.Tokens[tokenId].KindNameTextId);

    private int ResolveToken(AstRef reference)
    {
        switch (reference)
        {
            case AstTokenRef tokenRef:
            {
                var name = interner.Get(tokenRef.Identifier.TextId)[1..];
                if (tokenByName.TryGetValue(name, out var id))
                {
                    return id;
                }

                Error(reference.Span, "LEX_UNKNOWN_TOKEN", $"@tokens declares no token '${name}'.");
                return -1;
            }
            case AstStringRef stringRef:
            {
                var raw = interner.Get(stringRef.Literal.TextId);
                if (tokenByLiteral.TryGetValue(raw, out var id))
                {
                    return id;
                }

                Error(reference.Span, "LEX_UNKNOWN_TOKEN", $"@tokens declares no spelling {raw}.");
                return -1;
            }
            default:
                Error(reference.Span, "LEX_UNKNOWN_TOKEN", "Expected a token reference ($Name or \"spelling\").");
                return -1;
        }
    }

    private List<int>? ResolveGroup(AstIdentifier group)
    {
        var name = interner.Get(group.TextId);
        if (tokensByGroup.TryGetValue(name, out var members))
        {
            return members;
        }

        Error(group.Span, "LEX_UNKNOWN_GROUP", $"@tokens declares no group '{name}'.");
        return null;
    }

    // RDPG-LEX terminology: a word spelling is an ASCII letter or `_`, then
    // ASCII letters, digits, or `_`.
    private static bool IsWord(string spelling) =>
        spelling.Length > 0 &&
        (char.IsAsciiLetter(spelling[0]) || spelling[0] == '_') &&
        spelling.All(unit => char.IsAsciiLetterOrDigit(unit) || unit == '_');

    // ---- names and expressions ----------------------------------------------

    private List<AstLexModeDecl> CollectNames(AstLexerBlock block)
    {
        var modes = new List<AstLexModeDecl>();
        var sawNewline = false;
        foreach (var decl in block.Decls)
        {
            AstIdentifier? name = decl switch
            {
                AstLexClassDecl classDecl => classDecl.Name,
                AstLexTokenSetDecl setDecl => setDecl.Name,
                AstLexModeDecl modeDecl => modeDecl.Name,
                _ => null,
            };

            if (decl is AstLexNewlineDecl)
            {
                if (sawNewline)
                {
                    Error(decl.Span, "LEX_DUPLICATE_NAME", "A @lexer block declares @newline at most once.");
                }

                sawNewline = true;
            }

            if (name is null)
            {
                continue;
            }

            var text = interner.Get(name.TextId);
            if (decl is AstLexClassDecl && text == "Any")
            {
                Error(name.Span, "LEX_DUPLICATE_NAME", "'Any' is reserved; a class or fragment cannot be named Any.");
                continue;
            }

            if (!names.TryAdd(text, decl))
            {
                Error(name.Span, "LEX_DUPLICATE_NAME", $"'{text}' is declared twice in the @lexer block.");
                continue;
            }

            if (decl is AstLexModeDecl mode)
            {
                modeIndex[text] = modes.Count;
                modes.Add(mode);
            }
        }

        return modes;
    }

    private Rx Resolve(AstLexExpr expr)
    {
        switch (expr)
        {
            case AstLexStringExpr text:
                return Rx.Text(Decoded(text.Literal));
            case AstLexRangeExpr range:
            {
                var from = Decoded(range.From);
                var to = Decoded(range.To);
                if (from.Length != 1 || to.Length != 1 || from[0] > to[0])
                {
                    Error(range.Span, "LEX_NOT_A_CLASS", "Each end of a '..' range must be one code unit, the first no greater than the second.");
                    return new RxSet(CodeUnitSet.Empty);
                }

                return new RxSet(CodeUnitSet.Range(from[0], to[0]));
            }
            case AstLexAltExpr alt:
                return new RxAlt([.. alt.Alternatives.Select(Resolve)]);
            case AstLexSeqExpr seq:
                return new RxSeq([.. seq.Items.Select(Resolve)]);
            case AstLexDiffExpr diff:
                return new RxDiff(Resolve(diff.Left), Resolve(diff.Right));
            case AstLexOptionalExpr optional:
                return new RxOptional(Resolve(optional.Inner));
            case AstLexRepeatExpr repeat:
                return new RxRepeat(Resolve(repeat.Inner));
            case AstLexNotExpr not:
            {
                if (Resolve(not.Operand).AsSet() is { } set)
                {
                    return new RxSet(set.Complement());
                }

                Error(not.Span, "LEX_NOT_A_CLASS", "'~' applies only to an expression that matches single code units.");
                return new RxSet(CodeUnitSet.Empty);
            }
            case AstLexAnyExpr:
                return new RxSet(CodeUnitSet.All);
            case AstLexUnicodeExpr unicode:
                return new RxSet(ResolveUnicode(unicode));
            case AstLexPropertyExpr property:
                return ResolveProperty(property);
            case AstLexUptoExpr upto:
            {
                var terminator = Decoded(upto.Terminator);
                if (terminator.Length == 0)
                {
                    Error(upto.Span, "LEX_UPTO_EMPTY", "@upto takes a non-empty string.");
                    return Rx.Empty;
                }

                var any = new RxRepeat(new RxSet(CodeUnitSet.All));
                return new RxDiff(any, new RxSeq([any, Rx.Text(terminator), any]));
            }
            case AstLexNameExpr name:
                return ResolveName(name.Name);
            default:
                throw new InvalidOperationException($"Unknown lexical expression {expr.GetType().Name}.");
        }
    }

    private Rx ResolveName(AstIdentifier name)
    {
        var text = interner.Get(name.TextId);
        if (!names.TryGetValue(text, out var decl) || decl is not AstLexClassDecl classDecl)
        {
            Error(name.Span, "LEX_UNKNOWN_NAME", $"'{text}' is not a class or fragment of the @lexer block.");
            return new RxSet(CodeUnitSet.Empty);
        }

        if (resolved.TryGetValue(text, out var done))
        {
            return done ?? new RxSet(CodeUnitSet.Empty);
        }

        if (!resolving.Add(text))
        {
            Error(name.Span, "LEX_RECURSIVE", $"'{text}' refers to itself; classes and fragments cannot be recursive.");
            resolved[text] = null;
            return new RxSet(CodeUnitSet.Empty);
        }

        var rx = Resolve(classDecl.Expr);
        if (!classDecl.IsFragment)
        {
            if (rx.AsSet() is { } set)
            {
                rx = new RxSet(set);
            }
            else
            {
                Error(classDecl.Span, "LEX_NOT_A_CLASS", $"@class '{text}' must match only single code units.");
                rx = new RxSet(CodeUnitSet.Empty);
            }
        }

        resolving.Remove(text);
        resolved.TryAdd(text, rx);
        return rx;
    }

    private CodeUnitSet ResolveSet(AstLexExpr expr, string what)
    {
        if (Resolve(expr).AsSet() is { } set)
        {
            return set;
        }

        Error(expr.Span, "LEX_NOT_A_CLASS", $"{what} must match only single code units.");
        return CodeUnitSet.Empty;
    }

    private string Decoded(AstStringLiteral literal) => interner.Get(literal.TextId)[1..^1];

    // RDPG-LEX-003: each UTF-16 code unit classified on its own, from the
    // character data of the runtime the generator runs on.
    private CodeUnitSet ResolveUnicode(AstLexUnicodeExpr unicode)
    {
        usesUnicode = true;
        var result = CodeUnitSet.Empty;
        foreach (var name in unicode.Categories)
        {
            var text = interner.Get(name.TextId);
            var categories = UnicodeCategories.Named(text);
            if (categories is null)
            {
                Error(name.Span, "LEX_UNICODE_CATEGORY", $"'{text}' is not a Unicode general category.");
                continue;
            }

            foreach (var category in categories)
            {
                result = result.Union(CategorySet(category));
            }
        }

        return result;
    }

    // RDPG-LEX-003(4): one code point with any of the named properties, from the
    // ranges rdpg carries: a code unit of the Basic Multilingual Plane, or a high
    // surrogate followed by a low one.
    private Rx ResolveProperty(AstLexPropertyExpr property)
    {
        usesUnicode = true;
        var ranges = new List<(int Low, int High)>();
        foreach (var name in property.Properties)
        {
            var text = interner.Get(name.TextId);
            if (UnicodeProperties.Named(text) is { } named)
            {
                ranges.AddRange(named);
            }
            else
            {
                Error(name.Span, "LEX_UNICODE_PROPERTY", $"'{text}' is not a property @property knows; it knows ID_Start and ID_Continue.");
            }
        }

        var (single, pairs) = UnicodeProperties.AsCodeUnits(ranges);
        var alternatives = new List<Rx> { new RxSet(single) };
        alternatives.AddRange(pairs.Select(pair => (Rx)new RxSeq([new RxSet(pair.High), new RxSet(pair.Low)])));
        return alternatives.Count == 1 ? alternatives[0] : new RxAlt(alternatives);
    }

    private CodeUnitSet CategorySet(UnicodeCategory category)
    {
        if (categorySets.TryGetValue(category, out var set))
        {
            return set;
        }

        var ranges = new List<(int Low, int High)>();
        for (var unit = 0; unit <= CodeUnitSet.MaxCodeUnit; unit++)
        {
            if (UnicodeCategories.Of(unit) == category)
            {
                ranges.Add((unit, unit));
            }
        }

        return categorySets[category] = CodeUnitSet.FromRanges(ranges);
    }

    private CodeUnitSet? ResolveNewline(AstLexerBlock block)
    {
        var decl = block.Decls.OfType<AstLexNewlineDecl>().FirstOrDefault();
        return decl is null ? null : ResolveSet(decl.Expr, "@newline");
    }

    private static bool UsesNewlineGuard(AstGrammar grammar)
    {
        var guards = new List<AstGuard>();
        foreach (var block in grammar.Blocks)
        {
            switch (block)
            {
                case AstLLBlock ll:
                    guards.AddRange(ll.Rules.Select(rule => rule.Guard).OfType<AstGuard>());
                    break;
                case AstOPBlock op:
                    foreach (var item in op.Items)
                    {
                        if (item is AstOPRuleDeclItem { RuleDecl.Guard: { } ruleGuard })
                        {
                            guards.Add(ruleGuard);
                        }
                        else if (item is AstOPPrecDeclItem prec)
                        {
                            guards.AddRange(prec.PrecDecl.Operators.Select(op => op.Guard).OfType<AstGuard>());
                        }
                    }

                    break;
            }
        }

        return guards.Any(guard => MentionsNewline(guard.Expr));

        static bool MentionsNewline(AstGuardExpr expr) => expr switch
        {
            AstGuardOrExpr or => or.Children.Any(MentionsNewline),
            AstGuardAndExpr and => and.Children.Any(MentionsNewline),
            AstGuardNotExpr not => MentionsNewline(not.Child),
            AstGuardSplitExpr split => MentionsNewline(split.Child),
            AstGuardAtomExpr atom => atom.Atom.Kind == AstGuardAtomKind.Newline,
            _ => false,
        };
    }

    // The error enum lists codes in the order the block first names them
    // (RDPG-LEX-014(3)).
    private void RegisterErrorCodes(AstLexerBlock block)
    {
        void Add(AstIdentifier code)
        {
            var text = interner.Get(code.TextId);
            if (!errorCodes.Contains(text))
            {
                errorCodes.Add(text);
            }
        }

        void AddAll(IEnumerable<AstLexAnnotation> annotations)
        {
            foreach (var annotation in annotations.Where(annotation => annotation.Kind is AstLexAnnotationKind.Error or AstLexAnnotationKind.Validate))
            {
                Add(annotation.Names[0]);
            }
        }

        foreach (var mode in block.Decls.OfType<AstLexModeDecl>())
        {
            if (mode.EofCode is { } eof)
            {
                Add(eof);
            }

            foreach (var item in mode.Items)
            {
                switch (item)
                {
                    case AstLexTriviaBlock trivia:
                        foreach (var rule in trivia.Rules)
                        {
                            foreach (var alternative in rule.Alternatives)
                            {
                                AddAll(alternative.Annotations);
                            }
                        }

                        break;
                    case AstLexTokenRule rule:
                        AddAll(rule.Annotations);
                        foreach (var alternative in rule.Alternatives)
                        {
                            AddAll(alternative.Annotations);
                        }

                        break;
                    case AstLexSpellingAnnotation spelling:
                        AddAll(spelling.Annotations);
                        break;
                }
            }
        }
    }

    // ---- modes --------------------------------------------------------------

    // What one mode declares itself.
    private sealed class Level
    {
        public required AstLexModeDecl Decl { get; init; }
        public List<Alternative> Trivia { get; } = [];
        public List<Alternative> Rules { get; } = [];
        public List<(AstLexSpellingsDecl Decl, List<int> Tokens)> Spellings { get; } = [];
        public Dictionary<string, AstLexSpellingAnnotation> SpellingAnnotations { get; } = [];
    }

    // One ranked candidate of a mode (RDPG-LEX-012).
    private sealed class Alternative
    {
        public required Rx Expr { get; init; }
        public required SourceSpan Span { get; init; }
        public int Token { get; init; } = -1;
        public string? Spelling { get; init; }
        public Properties Properties { get; set; } = new();
    }

    private sealed record Properties
    {
        public int Error { get; init; }
        public int Validation { get; init; }
        public int KeywordSet { get; init; } = -1;
        public int Ahead { get; init; } = -1;
        public bool AheadNegated { get; init; }
        public int After { get; init; } = -1;
        public bool AfterNegated { get; init; }
        public bool DepthZero { get; init; }
        public bool Bof { get; init; }
        public IReadOnlyList<EmitLexAction> Actions { get; init; } = [];

        public bool HasCondition => Ahead >= 0 || After >= 0 || DepthZero || Bof;

        public bool Pops => Actions.Any(action => action.Kind == EmitLexActionKind.Pop);
    }

    private sealed record EffectiveMode(List<Alternative> Trivia, List<Alternative> Tokens);

    private Level BuildLevel(AstLexModeDecl decl)
    {
        var level = new Level { Decl = decl };
        foreach (var item in decl.Items)
        {
            switch (item)
            {
                case AstLexTriviaBlock trivia:
                    foreach (var rule in trivia.Rules)
                    {
                        foreach (var alternative in rule.Alternatives)
                        {
                            level.Trivia.Add(NewAlternative(alternative, [], token: -1, trivia: true));
                        }
                    }

                    break;
                case AstLexTokenRule rule:
                {
                    var token = ResolveToken(rule.Target);
                    foreach (var alternative in rule.Alternatives)
                    {
                        level.Rules.Add(NewAlternative(alternative, rule.Annotations, token, trivia: false));
                    }

                    break;
                }
                case AstLexSpellingsDecl spellings:
                {
                    var tokens = new List<int>();
                    foreach (var group in spellings.Groups)
                    {
                        if (ResolveGroup(group) is { } members)
                        {
                            tokens.AddRange(members.Where(token => spellingOf[token] is { } spelling && !IsWord(spelling)));
                        }
                    }

                    level.Spellings.Add((spellings, tokens));
                    break;
                }
                case AstLexSpellingAnnotation annotation:
                    level.SpellingAnnotations[Decoded(annotation.Spelling)] = annotation;
                    break;
            }
        }

        return level;
    }

    private Alternative NewAlternative(AstLexAlternative alternative, IReadOnlyList<AstLexAnnotation> header, int token, bool trivia)
    {
        var expr = Resolve(alternative.Expr);
        if (expr.Nullable)
        {
            Error(alternative.Span, "LEX_EMPTY_MATCH", "A lexer alternative must not match the empty string.");
        }

        return new Alternative
        {
            Expr = expr,
            Span = alternative.Span,
            Token = token,
            Properties = ReadAnnotations([.. header, .. alternative.Annotations], trivia),
        };
    }

    private Properties ReadAnnotations(IReadOnlyList<AstLexAnnotation> annotations, bool trivia)
    {
        var properties = new Properties();
        var seen = new HashSet<AstLexAnnotationKind>();
        var actions = new List<EmitLexAction>();
        foreach (var annotation in annotations)
        {
            var isCondition = annotation.Kind is AstLexAnnotationKind.Ahead or AstLexAnnotationKind.After
                or AstLexAnnotationKind.Depth or AstLexAnnotationKind.Bof;
            if ((isCondition || annotation.Kind is AstLexAnnotationKind.Error or AstLexAnnotationKind.Validate or AstLexAnnotationKind.Keywords) &&
                !seen.Add(annotation.Kind))
            {
                Error(annotation.Span, "LEX_ANNOTATION_BAD", "An alternative carries at most one annotation of each kind.");
                continue;
            }

            if (trivia && !isCondition && annotation.Kind != AstLexAnnotationKind.Error)
            {
                Error(annotation.Span, "LEX_ANNOTATION_BAD", "Trivia takes only @error and conditions.");
                continue;
            }

            switch (annotation.Kind)
            {
                case AstLexAnnotationKind.Validate:
                    properties = properties with { Validation = ErrorCode(annotation.Names[0]) };
                    break;
                case AstLexAnnotationKind.Error:
                    properties = properties with { Error = ErrorCode(annotation.Names[0]) };
                    break;
                case AstLexAnnotationKind.Keywords:
                    properties = properties with { KeywordSet = KeywordSet(annotation) };
                    break;
                case AstLexAnnotationKind.Ahead:
                {
                    var set = ResolveSet(annotation.Class!, "@ahead");
                    var index = aheadSets.IndexOf(set);
                    if (index < 0)
                    {
                        index = aheadSets.Count;
                        aheadSets.Add(set);
                    }

                    properties = properties with { Ahead = index, AheadNegated = annotation.Negated };
                    break;
                }
                case AstLexAnnotationKind.After:
                    properties = properties with { After = AfterSet(annotation.Names[0]), AfterNegated = annotation.Negated };
                    break;
                case AstLexAnnotationKind.Depth:
                    if (annotation.Number != 0)
                    {
                        Error(annotation.Span, "LEX_ANNOTATION_BAD", "@depth takes only 0.");
                    }

                    properties = properties with { DepthZero = true };
                    break;
                case AstLexAnnotationKind.Bof:
                    properties = properties with { Bof = true };
                    break;
                case AstLexAnnotationKind.Push:
                {
                    var name = interner.Get(annotation.Names[0].TextId);
                    if (modeIndex.TryGetValue(name, out var mode))
                    {
                        pushedModes.Add(mode);
                        actions.Add(new EmitLexAction(EmitLexActionKind.Push, mode));
                    }
                    else
                    {
                        Error(annotation.Names[0].Span, "LEX_UNKNOWN_NAME", $"'{name}' is not a mode of the @lexer block.");
                    }

                    break;
                }
                case AstLexAnnotationKind.Pop:
                    actions.Add(new EmitLexAction(EmitLexActionKind.Pop));
                    break;
                case AstLexAnnotationKind.Open:
                    actions.Add(new EmitLexAction(EmitLexActionKind.Open));
                    break;
                case AstLexAnnotationKind.Close:
                    actions.Add(new EmitLexAction(EmitLexActionKind.Close));
                    break;
            }
        }

        return properties with { Actions = actions };
    }

    // One keyword set per distinct group list (RDPG-LEX-016(5)).
    private int KeywordSet(AstLexAnnotation annotation)
    {
        List<string> groups;
        if (annotation.Names.Count == 0)
        {
            groups = [.. tokensByGroup.Keys];
        }
        else
        {
            groups = [];
            foreach (var group in annotation.Names)
            {
                if (ResolveGroup(group) is not null)
                {
                    groups.Add(interner.Get(group.TextId));
                }
            }
        }

        var key = string.Join(',', groups.Distinct().Order(StringComparer.Ordinal));
        var index = keywordSets.FindIndex(set => set.Key == key);
        if (index >= 0)
        {
            return index;
        }

        var members = groups.SelectMany(group => tokensByGroup[group]).Distinct().Order();
        var words = members
            .Where(token => spellingOf[token] is { } spelling && IsWord(spelling))
            .Select(token => new EmitLexKeyword(spellingOf[token]!, token))
            .ToList();
        keywordSets.Add((key, words));
        return keywordSets.Count - 1;
    }

    private int AfterSet(AstIdentifier name)
    {
        var text = interner.Get(name.TextId);
        var index = afterSets.FindIndex(set => set.Name == text);
        if (index >= 0)
        {
            return index;
        }

        if (!names.TryGetValue(text, out var decl) || decl is not AstLexTokenSetDecl setDecl)
        {
            Error(name.Span, "LEX_UNKNOWN_NAME", $"'{text}' is not a @tokenset of the @lexer block.");
            return -1;
        }

        var tokens = new SortedSet<int>();
        foreach (var item in setDecl.Items)
        {
            var token = ResolveToken(item.Token);
            if (token < 0)
            {
                continue;
            }

            if (item.Soft)
            {
                tokens.UnionWith(model.SoftTokens.Where(soft => soft.Value == token).Select(soft => soft.Key));
            }
            else
            {
                tokens.Add(token);
            }
        }

        afterSets.Add((text, [.. tokens]));
        return afterSets.Count - 1;
    }

    private int[] ResolveParents(List<AstLexModeDecl> modes)
    {
        var parents = new int[modes.Count];
        for (var index = 0; index < modes.Count; index++)
        {
            parents[index] = -1;
            if (modes[index].Parent is not { } parent)
            {
                continue;
            }

            var name = interner.Get(parent.TextId);
            if (modeIndex.TryGetValue(name, out var parentIndex))
            {
                parents[index] = parentIndex;
            }
            else
            {
                Error(parent.Span, "LEX_UNKNOWN_NAME", $"'{name}' is not a mode of the @lexer block.");
            }
        }

        for (var index = 0; index < modes.Count; index++)
        {
            var seen = new HashSet<int> { index };
            for (var ancestor = parents[index]; ancestor >= 0; ancestor = parents[ancestor])
            {
                if (!seen.Add(ancestor))
                {
                    Error(modes[index].Span, "LEX_MODE_CYCLE", $"Mode '{interner.Get(modes[index].Name.TextId)}' inherits from itself.");
                    parents[index] = -1;
                    break;
                }
            }
        }

        return parents;
    }

    private static List<int> Chain(int mode, int[] parents)
    {
        var chain = new List<int>();
        for (var level = mode; level >= 0 && !chain.Contains(level); level = parents[level])
        {
            chain.Add(level);
        }

        return chain;
    }

    // A mode's alternatives in rank order (RDPG-LEX-012(2)): each level of its
    // inheritance chain, nearest first, its explicit rules then its spellings.
    private EffectiveMode Effective(int mode, List<Level> levels, int[] parents)
    {
        var chain = Chain(mode, parents);
        var explicitKinds = chain.SelectMany(level => levels[level].Rules).Select(rule => rule.Token).ToHashSet();
        var trivia = chain.SelectMany(level => levels[level].Trivia).ToList();
        var tokens = new List<Alternative>();
        var spellings = new HashSet<string>();
        foreach (var level in chain)
        {
            tokens.AddRange(levels[level].Rules);
            foreach (var (decl, members) in levels[level].Spellings)
            {
                foreach (var token in members)
                {
                    var spelling = spellingOf[token]!;
                    if (explicitKinds.Contains(token) || !spellings.Add(spelling))
                    {
                        continue;
                    }

                    var annotation = chain
                        .Select(owner => levels[owner].SpellingAnnotations.GetValueOrDefault(spelling))
                        .FirstOrDefault(found => found is not null);
                    tokens.Add(new Alternative
                    {
                        Expr = Rx.Text(spelling),
                        Span = annotation?.Span ?? decl.Span,
                        Token = token,
                        Spelling = spelling,
                        Properties = annotation is null ? new() : SpellingProperties(annotation),
                    });
                }
            }
        }

        return new EffectiveMode(trivia, tokens);
    }

    // A spelling annotation's properties, read once however many modes
    // inherit it.
    private Properties SpellingProperties(AstLexSpellingAnnotation annotation)
    {
        if (!spellingProperties.TryGetValue(annotation, out var properties))
        {
            properties = ReadAnnotations(annotation.Annotations, trivia: false);
            spellingProperties.Add(annotation, properties);
        }

        return properties;
    }

    // ---- checks -------------------------------------------------------------

    private void CheckSpellingAnnotations(List<Level> levels, List<EffectiveMode> effective)
    {
        for (var index = 0; index < levels.Count; index++)
        {
            var lexed = effective[index].Tokens.Select(token => token.Spelling).OfType<string>().ToHashSet();
            foreach (var (spelling, annotation) in levels[index].SpellingAnnotations)
            {
                if (!lexed.Contains(spelling))
                {
                    Error(annotation.Span, "LEX_SPELLING_UNKNOWN",
                        $"Mode '{interner.Get(levels[index].Decl.Name.TextId)}' does not lex the spelling \"{spelling}\" through @spellings.");
                }
            }
        }
    }

    private void CheckPops(List<AstLexModeDecl> modes, List<EffectiveMode> effective)
    {
        var reported = new HashSet<Alternative>();
        for (var index = 0; index < modes.Count; index++)
        {
            if (pushedModes.Contains(index))
            {
                continue;
            }

            foreach (var alternative in effective[index].Tokens.Where(token => token.Properties.Pops && reported.Add(token)))
            {
                Error(alternative.Span, "LEX_POP_UNPUSHED",
                    $"@pop in mode '{interner.Get(modes[index].Name.TextId)}', which no @push names.");
            }
        }
    }

    private void CheckProduced(List<Level> levels, List<EffectiveMode> effective)
    {
        var produced = levels.SelectMany(level => level.Rules).Select(rule => rule.Token).ToHashSet();
        produced.UnionWith(effective.SelectMany(mode => mode.Tokens).Select(token => token.Token));
        produced.UnionWith(keywordSets.SelectMany(set => set.Words).Select(word => word.TokenId));
        foreach (var token in model.Tokens)
        {
            var kind = interner.Get(token.KindNameTextId);
            if (kind is EndOfInputKind or ErrorKind || produced.Contains(token.Id.Value))
            {
                continue;
            }

            Error(token.Span, "LEX_KIND_UNPRODUCED", $"No lexer rule, spelling, or keyword produces token kind '{kind}'.");
        }
    }

    private void CheckKeywords(List<Level> levels, CodeUnitAlphabet alphabet)
    {
        foreach (var alternative in levels.SelectMany(level => level.Rules).Where(rule => rule.Properties.KeywordSet >= 0))
        {
            var dfa = Dfa.Of(alternative.Expr, alphabet);
            foreach (var word in keywordSets[alternative.Properties.KeywordSet].Words)
            {
                var state = dfa.Run(alphabet, word.Spelling);
                if (state < 0 || dfa.Accepts(state).Count == 0)
                {
                    Error(alternative.Span, "LEX_KEYWORD_UNLEXABLE",
                        $"The alternative looks up keyword \"{word.Spelling}\" but cannot lex it.");
                }
            }
        }
    }

    private void CheckShadowedSpellings(AstLexModeDecl mode, EffectiveMode effective, Dfa tokens, CodeUnitAlphabet alphabet)
    {
        for (var rank = 0; rank < effective.Tokens.Count; rank++)
        {
            var alternative = effective.Tokens[rank];
            if (alternative.Spelling is not { } spelling)
            {
                continue;
            }

            var state = tokens.Run(alphabet, spelling);
            IReadOnlyList<int> winners = state < 0 ? [] : tokens.Accepts(state);
            var shadow = winners.TakeWhile(winner => winner < rank).FirstOrDefault(winner => !effective.Tokens[winner].Properties.HasCondition, -1);
            if (shadow >= 0)
            {
                Error(alternative.Span, "LEX_SPELLING_SHADOWED",
                    $"In mode '{interner.Get(mode.Name.TextId)}' the spelling \"{spelling}\" can never win: an alternative ranked above it always matches it.");
            }
        }
    }

    // ---- tables -------------------------------------------------------------

    private static Dfa Automaton(List<Alternative> alternatives, CodeUnitAlphabet alphabet)
    {
        var nfa = new Nfa(alphabet);
        var start = nfa.AddState();
        for (var rank = 0; rank < alternatives.Count; rank++)
        {
            var (fragmentStart, fragmentEnd) = nfa.Build(alternatives[rank].Expr);
            nfa.AddEpsilon(start, fragmentStart);
            var accept = nfa.AddState(rank);
            nfa.AddEpsilon(fragmentEnd, accept);
        }

        return Dfa.Minimize(Dfa.Determinize(nfa, start, alphabet.ClassCount));
    }

    private EmitLexer Assemble(
        int errorToken,
        List<AstLexModeDecl> modes,
        List<EffectiveMode> effective,
        List<(Dfa Trivia, Dfa Tokens)> automata,
        CodeUnitAlphabet alphabet,
        CodeUnitSet? newline)
    {
        // Alternatives that behave alike at run time share one entry.
        var runtime = new List<EmitLexAlternative>();
        var runtimeIds = new Dictionary<string, int>();
        int RuntimeId(Alternative alternative)
        {
            var p = alternative.Properties;
            var entry = new EmitLexAlternative(alternative.Token, p.Error, p.KeywordSet, p.Ahead, p.AheadNegated, p.After, p.AfterNegated, p.DepthZero, p.Bof, p.Actions) { Validation = p.Validation };
            var key = $"{entry.TokenId}|{entry.Error}|{entry.Validation}|{entry.KeywordSet}|{entry.Ahead}|{entry.AheadNegated}|{entry.After}|{entry.AfterNegated}|{entry.DepthZero}|{entry.Bof}|" +
                string.Join(';', entry.Actions.Select(action => $"{action.Kind}:{action.Mode}"));
            if (!runtimeIds.TryGetValue(key, out var id))
            {
                id = runtime.Count;
                runtime.Add(entry);
                runtimeIds.Add(key, id);
            }

            return id;
        }

        var tables = new List<Dfa>();
        var modeStarts = new List<(int Trivia, int Tokens)>();
        for (var index = 0; index < modes.Count; index++)
        {
            var mode = effective[index];
            var trivia = automata[index].Trivia.Relabel(ranks => [.. ranks.Select(rank => RuntimeId(mode.Trivia[rank])).Distinct()]);
            var tokens = automata[index].Tokens.Relabel(ranks => [.. ranks.Select(rank => RuntimeId(mode.Tokens[rank])).Distinct()]);
            modeStarts.Add((Place(trivia), Place(tokens)));
        }

        int Place(Dfa dfa)
        {
            if (dfa.StateCount == 0)
            {
                return 0;
            }

            var offset = 1 + tables.Sum(table => table.StateCount);
            tables.Add(dfa);
            return offset;
        }

        var classCount = alphabet.ClassCount;
        var stateCount = 1 + tables.Sum(table => table.StateCount);
        var transitions = new int[stateCount * classCount];
        var acceptOffsets = new List<int> { 0, 0 };
        var accepts = new List<int>();
        var first = 1;
        foreach (var table in tables)
        {
            for (var state = 0; state < table.StateCount; state++)
            {
                for (var classId = 0; classId < classCount; classId++)
                {
                    var to = table.Next(state, classId);
                    transitions[(first + state) * classCount + classId] = to < 0 ? 0 : first + to;
                }

                accepts.AddRange(table.Accepts(state));
                acceptOffsets.Add(accepts.Count);
            }

            first += table.StateCount;
        }

        var ascii = Enumerable.Range(0, 128).Select(unit => alphabet.ClassOf((char)unit)).ToList();
        var ranges = alphabet.Intervals
            .Where(interval => interval.High >= 128)
            .Select(interval => new EmitLexClassRange(Math.Max(interval.Low, 128), interval.High, interval.Class))
            .ToList();

        return new EmitLexer(
            errorToken,
            errorCodes,
            ascii,
            ranges,
            classCount,
            transitions,
            acceptOffsets,
            accepts,
            runtime,
            [.. modes.Select((mode, index) => new EmitLexMode(
                interner.Get(mode.Name.TextId),
                modeStarts[index].Trivia,
                modeStarts[index].Tokens,
                mode.EofCode is { } eof ? ErrorCode(eof) : 0))],
            [.. aheadSets.Select(set => (IReadOnlyList<int>)alphabet.ClassesOf(set))],
            [.. afterSets.Select(set => (IReadOnlyList<int>)set.Tokens)],
            newline is null ? null : alphabet.ClassesOf(newline),
            [.. keywordSets.Select(set => set.Words)],
            usesUnicode ? UnicodeCategories.DataVersion : null);
    }

    // A code's value in the error enum, whose member 0 is None.
    private int ErrorCode(AstIdentifier code) => errorCodes.IndexOf(interner.Get(code.TextId)) + 1;

    // ---- diagnostics --------------------------------------------------------

    private void Error(SourceSpan span, string code, string message) => diags.Error(span, code, message);

    private bool HasNewErrors() => diags.Items.Count(item => item.Severity == DiagSeverity.Error) > errorCount;
}
