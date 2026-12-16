---
id: RDPG-GRAMMAR
title: Grammar language
part: parser-generation
authority: NORMATIVE
version: 0.2
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
---

# Grammar language

This chapter specifies Rdpg grammar syntax and the grammar-source parsing contract: tokens, blocks, declarations, expressions, guards, references, and recoverable errors.

The input is grammar source text. The output is an `AstGrammar` with diagnostics, except where the failure rules below require parsing to abort. Grammar lowering, analysis, planning, and generated-parser execution are specified in the following chapters.

## Why the grammar language is shaped this way

A rule has one guard predicate with one optional lookahead limit (RDPG-GRAMMAR-006(1)). An author who needs two conditions writes `A && B` inside it, where both start at the same cursor; combining two separately limited guards would need a further rule about which limit applies where, so a second `@guard` is an error rather than an implicit `&&`.

An `@op` block is a convenient place to define an expression's atoms and suffixes, and ordinary productions may need the same rules, so a bare reference outside the block falls back to a rule declared inside one (RDPG-GRAMMAR-005(4)). An `@ll` definition still wins, and two matching blocks give the generator no basis for choosing, hence the error. `#name` says explicitly "read this as a rule reference"; a bare identifier already means that, so `#Expr` and `Expr` are deliberately the same reference (RDPG-GRAMMAR-005(1), (2)). The sigil changes neither scope nor lookup order.

`@postfix` and `@suffix` are separate fixities because they do different work (RDPG-GRAMMAR-007). A postfix operator such as Rill's `++` is complete at its token; a suffix such as Rill's call must go on to parse arguments and a closing `)`, which is what `"(" -> CallSuffix` supplies. `@over(N)` constrains the left operand of an infix operator. A marker where its operation has no meaning is an error rather than ignored (RDPG-GRAMMAR-007(2), (4)), because a grammar that looks restrictive but accepts something else is worse than one that does not compile.

`@when` guards exactly the optional piece that is ambiguous, in place, without adding a helper node to every consumer's parse events (RDPG-GRAMMAR-013(2)). TypeScript's `TypeReference` always parses the type name and takes its type arguments only when no line break intervenes. An empty right-hand side has a concrete use too (RDPG-GRAMMAR-006(1), RDPG-GRAMMAR-010(2)): operator entry points take their productions from a Pratt table, and TypeScript's `ImplicitEos @virtual` recognises a permitted statement boundary without consuming a token. `@virtual` is what distinguishes that successful empty match from a declaration with no productions.

Guard atoms test something: `@any` the current token against alternatives, `@sequence` successive tokens. An argument-free atom is an error (RDPG-GRAMMAR-008(3)) so that an empty test is caught rather than given a constant truth value. Only `@try` runs a trial parser, so only there does a parenthesised LL alternative have a defined meaning (RDPG-GRAMMAR-008(4)).

## Model

```mermaid
flowchart LR
    Source["Grammar source text"]
    Lex["Lexer"]
    Stream["TokenStream"]
    Parse["Parser.Parse()"]
    Ast["AstGrammar"]
    Lower["GrammarPipeline.Lower (ch. 02)"]

    Source --> Lex --> Stream --> Parse --> Ast --> Lower
```

Grammar parsing consumes a token stream and reports errors through a diagnostic sink. Recoverable failures must preserve an AST containing the constructs recovered successfully. Error and warning caps limit recovery; RDPG-GRAMMAR-009 defines the default limits and abort behavior.

AST nodes carry monotonically increasing identifiers. Leaf nodes use token spans, and most enclosing constructs end at the next unconsumed token's start. The parser token stream buffers lookahead through end of file and supports nested mark, commit, and dispose operations.

## Rules and invariants

### RDPG-GRAMMAR-001 — Token shapes and sigils

1. The lexer recognizes exactly five token shapes: end-of-file, an unsigned decimal number, a quoted string, an identifier, and a punctuation symbol, dispatching on the first non-trivia character.

2. A leading `$`, `#`, `%`, or `@` gives an identifier referential meaning (token, forced-rule, pattern, and attribute/keyword/directive respectively); each sigil requires at least one identifier character after it, and a bare sigil with nothing following raises a `LEX` diagnostic.

3. `&&` lexes only as its full two-character form, and so does `..`; a lone `&` or `.` is a `LEX` error. `-` lexes as `->` when `>` follows it and as a lone `-` otherwise, and `|` lexes as a one-character alternation token on its own and only extends to `||` when a second `|` follows. `~` lexes as a one-character token. The lone `-`, `..`, and `~` exist for lexical expressions (RDPG-LEX-002).

### RDPG-GRAMMAR-002 — Trivia and lexical failure modes

1. Line comments (`//`) and block comments (`/* ... */`) are trivia skipped alongside Unicode whitespace.

2. An unterminated block comment is silently consumed to end of file with no diagnostic; by contrast, an unterminated string literal, a trailing-backslash escape inside one, or an escape the fourth clause does not list raises a `LEX` diagnostic.

3. A number literal is parsed as an unsigned decimal digit run with no leading-sign support; a literal whose value exceeds `Int32` range raises a `LEX` diagnostic.

4. A string literal's escapes are `\\`, `\'`, `\"`, `\n`, `\r`, `\t`, `\f`, `\v`, `\0`, and `\u{H...}`, whose one to six hexadecimal digits name a code point no greater than `10FFFF`. A string denotes its decoded text, so a single-quoted and a double-quoted string with the same decoded text are the same string.

5. A `LEX` diagnostic spans the text the lexer rejected, and lexing resumes after that text. When the parser's token stream is given the diagnostic sink, it reports lexical errors there and continues lexing, subject to the diagnostic limits in RDPG-GRAMMAR-009. Without a sink, a lexical error propagates as `DiagRecoveryException`.

### RDPG-GRAMMAR-003 — Top-level block structure

1. A grammar source file is a sequence of top-level blocks, each introduced by exactly one of the keywords `@tokens`, `@split`, `@ll`, `@op`, `@nodes`, or `@lexer`. RDPG-LEX owns the `@lexer` block.

2. Any other leading token at the top level is a `PARSE` error; the file does not stop there — the parser resynchronizes to the next block boundary and keeps parsing the remaining blocks into the same grammar.

### RDPG-GRAMMAR-004 — Token and split block grammar

1. Within `@tokens`, a token group is a named, brace-delimited list of token defs, each mapping a bare word or quoted-string key to a token-kind identifier.

2. Within `@split`, a split declaration maps a mode name to one composite reference and one or more part references, and restricts every one of those references to a token reference or a string literal — rule and pattern references are rejected there. This top-level split declaration is unrelated to the two inline `@split(mode, expr)` wrapper forms usable inside an LL expression and inside a guard expression, which take a full nested expression rather than a bare reference list.

3. A token group declared `Name @soft(Base) { ... }` makes each token it declares a soft token of `Base`, a token or string reference. A soft token is its own token, and is also `Base` wherever the grammar expects `Base`. A production that takes `Base` takes each soft token too, and a `@ll(k)` string that begins with `Base` begins with each soft token as well. So a word such as `type` can be a keyword where a rule names it and an identifier everywhere else. A `Base` that is not a token or string reference is a `SOFT_BAD_ARG` error.

### RDPG-GRAMMAR-005 — Reference resolution by sigil

1. A reference resolves by the lexical shape of its lead token: `$name` is a token reference, `#name` is a rule reference, a bare `name` is also a rule reference, `%name` is a pattern reference, and a quoted string is a string reference.

2. The AST carries no marker distinguishing the explicit `#`-forced rule reference from the implicit bare-word one — both construct the same rule-reference node shape.

3. A plain identifier used as a rule name and a sigil-prefixed identifier used as a reference are lexically the same token kind, disambiguated only by a leading-sigil check, never by token subtype.

4. A rule reference outside an `@op` block that names no `@ll` rule resolves to the rule of that name declared inside an `@op` block, provided exactly one `@op` block declares one; when more than one does, the reference is a `REF_AMBIG_RULE` error. A reference inside an `@op` block still resolves to that block's own rule first.

### RDPG-GRAMMAR-006 — Rule declaration and LL expression grammar

1. A rule declaration — in `@ll`, and identically nested inside `@op` — is a bare identifier, zero or more attributes drawn from a fixed set of eleven (`@start`, `@op`, `@first`, `@recover`, `@pattern`, `@atom`, `@ll`, `@split`, `@virtual`, `@sealed`, `@leveled`) in any combination or count, an `=`, an optional right-hand-side LL expression, and a `;`; omitting the right-hand side entirely (an immediate `;`) yields an empty rule body rather than an error.

2. An LL expression is an alternation of `,`-joined sequences of primaries — a reference, a parenthesized group, an optional `[...]` (with an optional trailing `@guarded` marker), a repetition `{...}` (with an optional trailing `@loop` marker), an inline `@split` wrapper, or an inline `@when` wrapper (RDPG-GRAMMAR-013) — and a sequence with zero primaries is itself syntactically legal, which is how a rule or alternative can be empty.

3. A rule declaration may additionally carry at most one `@guard` clause, in the same position as its attributes and in any order among them; a second `@guard` on one rule is a `PARSE` error. The clause has the same syntax as an operator entry's, and attaches the guard to the rule rather than to an operator.

### RDPG-GRAMMAR-007 — Operator-precedence block grammar

1. Reference: Binding-power evaluation and candidate order are owned by `RDPG-ANALYSIS-017`. An `@op` block names a target rule and holds an ordered list of items, each either a precedence declaration (`@prefix`/`@left`/`@right`/`@postfix`/`@suffix`, an integer precedence, and a comma-separated operator list) or an ordinary nested rule declaration for local pattern/atom rules.

2. Within an operator entry, a `-> ref` suffix-rule mapping is syntactically valid only under `@suffix` fixity, and is itself optional even there — using `->` under any other fixity is a hard `PARSE` error.

3. Each operator entry may independently carry an optional `@virtual` marker and an optional `@guard` clause, in that order, after the optional suffix mapping.

4. In a `@left` or `@right` declaration, `@over(N)` may follow the precedence; RDPG-ANALYSIS-020(5) says what it means. On any other fixity it is a `PARSE` error.

### RDPG-GRAMMAR-008 — Guard clause grammar

1. A guard clause is `@guard`, an optional `@limit(N)` integer argument, then a brace-delimited guard expression. The same clause form appears on an `@op` operator entry and on a rule declaration.

2. The expression is a boolean tree — n-ary `||` (lowest precedence), n-ary `&&`, then zero-or-more stacked prefix `!` — bottoming out at parenthesized groups or atoms.

3. An atom is one of `@any(...)`, `@sequence(...)`, or `@try(...)`, each requiring at least one comma-separated reference argument (a zero-argument call is a syntax error, not empty-guard shorthand), the argument-free `@newline`, or an inline `@split(mode, expr)` wrapper around a nested guard expression. An argument of `@try` may also be a parenthesised LL expression.

4. `@newline` holds when a line terminator comes before the token at the guard's position, which the generated parser asks its runtime (RDPG-RECOVERY-013(4)). A parenthesised `@try` argument is tried as a rule whose productions are its alternatives; `@any` and `@sequence` reject one with `GUARD_REF_BAD`. Guard evaluation is specified by `RDPG-RECOVERY-018`.

### RDPG-GRAMMAR-009 — Recoverable parse errors

1. A construct the parser cannot recognize — a block, token group, token def, split declaration, rule declaration, OP item, or guard-expression body — does not by itself abort the parse: the parser must record one diagnostic for it (code `LEX` from the lexer, `PARSE` from the parser) and resynchronize to the nearest boundary for that construct, so later well-formed constructs still parse into the same grammar.

2. A guard expression that fails to parse is not omitted from its enclosing operator: the parser substitutes a poisoned, zero-argument `@any` atom in its place and continues parsing the rest of the file normally.

3. The diagnostic sink caps errors and warnings separately (255 of each by default).

4. With the default `throwOnLimit: true`, exceeding either cap must abort parsing with `DiagException`.

5. With `throwOnLimit: false`, nothing more is recorded or repaired once the error cap is exceeded: the parser passes over the rest of the file, so the parse always ends.

### RDPG-GRAMMAR-010 — A `@virtual` rule is chosen by its guard alone

1. A rule declaring `@virtual` must also declare `@guard`; without one it is a `VIRTUAL_RULE_UNGUARDED` error. How its productions are decided is RDPG-ANALYSIS-013(5).

2. A `@virtual` rule's empty right-hand side is the empty string, so the rule matches without consuming a token. An empty right-hand side on any other rule is still a placeholder with no productions, as an `@op` target's is.

### RDPG-GRAMMAR-011 — Host-built node kinds

1. A `@nodes` block is a brace-delimited list of names, each followed by `;`. Each name is a node kind the grammar's host builds itself, such as a kind its normalizer produces. The generated node enum lists them after the rules' kinds (RDPG-CONTRACT-011).

2. A `@nodes` name that is also a rule's name, or that appears twice, is a `NODES_DUPLICATE` error.

### RDPG-GRAMMAR-012 — A `@sealed` rule ends its operand

1. `@sealed` takes no argument (one is a `SEALED_ARG_COUNT` error) and may be declared on any rule, in `@ll` or inside `@op`. It says that what the rule parses is whole: no operator of any operator table applies to it. What that means for a parse is RDPG-ANALYSIS-019 and RDPG-RECOVERY-019.

### RDPG-GRAMMAR-013 — `@when` guards part of a production

1. `@when({ guard }, expr)`, with an optional `@limit(N)` before the brace, is a primary of an LL expression. It is `expr`, taken only where the guard holds. The guard has the syntax and meaning of a rule's (RDPG-GRAMMAR-008) and is asked at the position `expr` would begin.

2. The wrapper declares no rule and so adds no node kind. Where a named rule with a `@guard` would put a node of its own name around what it guards, `@when` puts nothing a host that looks through rdpg's own rules can see.

3. It is lowered to a rule rdpg makes, carrying the guard as its rule guard, so every decision that could enter it asks the guard as RDPG-ANALYSIS-013 says: `[ @when({ g }, X) ]` is skipped where `g` fails, on a token `X` could begin with.

### RDPG-GRAMMAR-014 — A `@leveled` operator rule

1. `@leveled` takes no argument; one is a `LEVELED_ARG_COUNT` error. On an operator-table target, it makes the table bind by level, as RDPG-ANALYSIS-020 says.

## Conformance

<!-- Evidence references correspond to // spec: links in tests. -->

| Rule | Evidence | Level |
|---|---|---|
| RDPG-GRAMMAR-001(1) | `GrammarClauseConformanceTests.LexerProducesTheFiveTokenShapes` | structural |
| RDPG-GRAMMAR-001(2) | `GrammarClauseConformanceTests.SigilsRequireANameAndKeepTheIdentifierTokenKind` | structural |
| RDPG-GRAMMAR-001(3) | `GrammarClauseConformanceTests.OperatorSpellingsRemainWholeTokens`, `GrammarClauseConformanceTests.PartialTwoCharacterOperatorsReportLexicalErrors` | structural |
| RDPG-GRAMMAR-002(1) | `GrammarClauseConformanceTests.TriviaIncludingAnUnterminatedBlockCommentReachesEofWithoutError` | structural |
| RDPG-GRAMMAR-002(2) | `GrammarClauseConformanceTests.TriviaIncludingAnUnterminatedBlockCommentReachesEofWithoutError`, `GrammarClauseConformanceTests.UnterminatedStringsUseTheLexicalDiagnosticChannel` | structural |
| RDPG-GRAMMAR-002(3) | `GrammarClauseConformanceTests.DecimalNumbersHaveNoSignAndOverflowIsALexicalError` | structural |
| RDPG-GRAMMAR-002(4) | `GrammarClauseConformanceTests.AStringDenotesItsDecodedText`, `GrammarClauseConformanceTests.SingleAndDoubleQuotedStringsWithOneTextAreOneString` | structural |
| RDPG-GRAMMAR-002(5) | `GrammarClauseConformanceTests.ALexicalErrorIsReportedAtItsTextAndTheParseGoesOn` | structural |
| RDPG-GRAMMAR-003(1) | `AstGraphShapeTests.OpBlock_EmbedsPrecDeclItemsAndSuffixRuleRef`, `LexerGenerationConformanceTests.AGrammarHasAtMostOneLexerBlock`, `SplitPolicyAnalysisTests.Analyze_DerivesSplitMappings_FromExplicitDeclarations` | structural |
| RDPG-GRAMMAR-003(2) | `GrammarClauseConformanceTests.UnknownTopLevelInputRecoversAtTheFollowingBlock` | structural |
| RDPG-GRAMMAR-004(1) | `SplitPolicyAnalysisTests.Analyze_DerivesSplitMappings_FromExplicitDeclarations` | structural |
| RDPG-GRAMMAR-004(2) | `SplitPolicyAnalysisTests.Analyze_DerivesSplitMappings_FromExplicitDeclarations` | structural |
| RDPG-GRAMMAR-004(3) | `GrammarExtensionConformanceTests.ALookaheadStringThatBeginsWithABaseTokenBeginsWithItsSoftTokens`, `GrammarExtensionConformanceTests.ASoftGroupMustNameAToken`, `GrammarExtensionConformanceTests.ASoftTokenIsTakenWhereverItsBaseTokenIs` | structural |
| RDPG-GRAMMAR-005(1) | `AstGraphShapeTests.OpBlock_EmbedsPrecDeclItemsAndSuffixRuleRef`, `GrammarLlLoweringComponentsTests.EbnfToBnfLowerer_LowersSingleSequenceWithTokenAndRuleRef`, `GuardAtomValidationTests.AnyAndSequenceTokenArgs_AreAllowed`, `GuardAtomValidationTests.AnyPatternArg_IsRejected`, `GuardAtomValidationTests.SequencePatternArg_IsRejected`, `GuardAtomValidationTests.TryPatternArg_IsAllowed`, `GuardedDecisionConformanceTests.AHashReferenceInsideAnOperatorBlockNamesTheSameRuleAsABareOne` | structural |
| RDPG-GRAMMAR-005(2) | `AstGraphShapeTests.ExplicitAndImplicitRuleReferencesHaveTheSameAstShape` | structural |
| RDPG-GRAMMAR-005(3) | `GrammarClauseConformanceTests.SigilsRequireANameAndKeepTheIdentifierTokenKind` | structural |
| RDPG-GRAMMAR-005(4) | `GuardedDecisionConformanceTests.AnLLRuleReachesARuleDeclaredInsideAnOperatorBlockByName`, `GuardedDecisionConformanceTests.AHashReferenceInsideAnOperatorBlockNamesTheSameRuleAsABareOne` | structural |
| RDPG-GRAMMAR-006(1) | `GrammarLlLoweringComponentsTests.RulePolicyExtractor_ExtractsStartLlkFirstAndRecover`, `GuardedDecisionConformanceTests.AVirtualRuleClaimsNoTokenAndItsGuardDecidesAnyOther`, `LeveledTableGrammarTests.LeveledIsAnOperatorRuleAttributeWithNoArgument`, `OperandPlanningTests.OnlyALeveledTableTracksHowTightlyItsOperandIsBound`, `OperandPlanningTests.SealedIsARuleAttributeWithNoArgument` | structural |
| RDPG-GRAMMAR-006(2) | `AstGraphShapeTests.LlRule_EmbedsGroupOptionalRepeatChildren`, `GrammarLlLoweringComponentsTests.EbnfToBnfLowerer_LowersSingleSequenceWithTokenAndRuleRef` | structural |
| RDPG-GRAMMAR-006(3) | `GuardedProductionConformanceTests.ARuleDeclarationCarriesAtMostOneGuardClauseAmongItsAttributes` | structural |
| RDPG-GRAMMAR-007(1) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-GRAMMAR-007(2) | `AstGraphShapeTests.OpBlock_EmbedsPrecDeclItemsAndSuffixRuleRef` | structural |
| RDPG-GRAMMAR-007(3) | `AstGraphShapeTests.OpBlock_EmbedsPrecDeclItemsAndSuffixRuleRef` | structural |
| RDPG-GRAMMAR-007(4) | `LeveledTableGrammarTests.OverFollowsThePrecedenceOfALeftOrRightOperator`, `LeveledTableGrammarTests.OverOnAnyOtherFixityOrPositionIsAParseError` | structural |
| RDPG-GRAMMAR-008(1) | `AstGraphShapeTests.GuardClausesPreserveTheirOptionalIntegerLimit`, `GuardedProductionConformanceTests.ARuleDeclarationCarriesAtMostOneGuardClauseAmongItsAttributes` | structural |
| RDPG-GRAMMAR-008(2) | `AstGraphShapeTests.GuardExpression_EmbedsBooleanTreeByReferences` | structural |
| RDPG-GRAMMAR-008(3) | `AstGraphShapeTests.GuardExpression_EmbedsBooleanTreeByReferences`, `AstGraphShapeTests.GuardExpression_ParsesSplitWrapperNode`, `GuardedDecisionConformanceTests.NewlineIsAGuardAtomTheRuntimeAnswers`, `GuardedDecisionConformanceTests.TryAcceptsAParenthesisedAlternativeAsOneArgument` | structural |
| RDPG-GRAMMAR-008(4) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays`, `GuardedDecisionConformanceTests.NewlineIsAGuardAtomTheRuntimeAnswers`, `GuardedDecisionConformanceTests.TryAcceptsAParenthesisedAlternativeAsOneArgument` | structural |
| RDPG-GRAMMAR-009(1) | `ParserRecoveryTests.ParseLLBlock_RecoversToNextRuleDeclaration`, `ParserRecoveryTests.ParseOPBlock_RecoversMalformedGuardAndParsesFollowingRules`, `ParserRecoveryTests.ParseTokensBlock_RecoversToNextTokenGroup` | structural |
| RDPG-GRAMMAR-009(2) | `ParserRecoveryTests.ParseOPBlock_RecoversMalformedGuardAndParsesFollowingRules` | structural |
| RDPG-GRAMMAR-009(3) | `GrammarClauseConformanceTests.DefaultErrorAndWarningCapsAreIndependentAndAbortWhenExceeded` | structural |
| RDPG-GRAMMAR-009(4) | `GrammarClauseConformanceTests.DefaultErrorAndWarningCapsAreIndependentAndAbortWhenExceeded` | structural |
| RDPG-GRAMMAR-009(5) | `GrammarClauseConformanceTests.NonThrowingDiagnosticCapsSignalRecoveryToStop`, `GrammarClauseConformanceTests.ParsingEndsAfterTheNonThrowingCap` | structural |
| RDPG-GRAMMAR-010(1) | `GuardedDecisionConformanceTests.AVirtualRuleClaimsNoTokenAndItsGuardDecidesAnyOther`, `GuardedDecisionConformanceTests.AVirtualRuleWithoutAGuardIsAnError` | structural |
| RDPG-GRAMMAR-010(2) | `DecisionTests.GuardedDecisionsChooseAsTheGrammarSays` | structural |
| RDPG-GRAMMAR-011(1) | `RuntimeContractEmissionTests.HostNodeKindsFollowTheRulesKinds` | structural |
| RDPG-GRAMMAR-011(2) | `RuntimeContractEmissionTests.AHostNodeKindMayNotRepeatANodeKind` | structural |
| RDPG-GRAMMAR-012 | `OperandPlanningTests.SealedIsARuleAttributeWithNoArgument`, `GuardedDecisionConformanceTests.AnArgumentToAnAttributeThatTakesNoneIsAnError` | structural |
| RDPG-GRAMMAR-013(1) | `OperandPlanningTests.AGuardedPartIsARuleOfRdpgsOwnWithItsGuard`, `OperandTests.AGuardedPartIsTakenWhereItsGuardHoldsAndMakesNoNode` | structural |
| RDPG-GRAMMAR-013(2) | `OperandTests.AGuardedPartIsTakenWhereItsGuardHoldsAndMakesNoNode` | structural |
| RDPG-GRAMMAR-013(3) | `OperandPlanningTests.AGuardedPartIsARuleOfRdpgsOwnWithItsGuard` | structural |
| RDPG-GRAMMAR-014 | `LeveledTableGrammarTests.LeveledIsAnOperatorRuleAttributeWithNoArgument`, `GuardedDecisionConformanceTests.AnArgumentToAnAttributeThatTakesNoneIsAnError` | structural |
