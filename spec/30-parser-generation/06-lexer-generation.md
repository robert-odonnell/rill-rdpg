---
id: RDPG-LEX
title: Lexer generation
part: parser-generation
authority: APPROVED
version: 0.1
conformance: VERIFIED
replaces: null
depends-on:
  - RDPG-INDEX
  - RDPG-GRAMMAR
  - RDPG-CONTRACT
---

# Lexer generation

This chapter specifies the `@lexer` block of a grammar and the lexer rdpg
generates from it. The block says how source text becomes the tokens that the
grammar's `@tokens` block declares. The generated lexer is a table-driven
subclass of `Rdpg.Runtime.Lexer`, emitted into its own file beside the parser's.

The chapter owns the block's syntax and meaning, the checks the generator
makes, the tables it emits, and how the runtime lexer runs those tables. It
does not own how a host turns a token into a value, which each host does in
its own code, or how the parser reads the tokens (RDPG-RECOVERY). Parser
analysis ignores `@lexer`: a grammar's parser plan is the same with or without
the block.

## Why the lexer is built this way

The lexer is tables run by one runtime loop, while the parser is generated code (RDPG-LEX-016, RDPG-LEX-017(1)), for expediency and simplicity: each lexer mode and phase reduces to a DFA, so one matching loop can run every grammar's tables, whereas a parser plan's calls, choices, loops, Pratt recursion and recovery map directly onto C# methods. The lexer still uses generated code where it fits, such as its keyword switch.

Trivia is skipped in its own phase (RDPG-LEX-010) because it has priority at a token boundary: if the mode recognises `/*x*/` as a comment, the next token in `/*x*/abc` starts at `a`, even if a token rule could have started at `/`. The separate phase also carries a skipped line break forward to the next token, which TypeScript's newline guards need.

Matching works on UTF-16 code units (RDPG-LEX-003) because the lexer reads .NET `char` memory, so transitions and offsets use the same units as source slicing. `@unicode` is a one-unit class; `@property` can match a surrogate pair, which lets TypeScript's identifiers use `ID_Start` and `ID_Continue` across all planes. This is the minimum the grammars need, chosen so as not to rule out a better design later.

Punctuation matches its literal spelling through `@spellings`; a keyword must first respect the boundary of the whole word, so it goes through `@keywords` lookup on the word rule (RDPG-LEX-007(1), RDPG-LEX-008(1)). That way `if` becomes a keyword while `iffy` stays one identifier, and the grammar chooses which modes and keyword groups reclassify. Lookup compares the raw matched text (RDPG-LEX-008(3)): `if` takes the keyword kind while `if` stays an identifier, as TypeScript requires, and decoding escapes first would impose one language's escape policy on every generated lexer. At equal length, a mode's own alternative beats an inherited one and an explicit rule beats a mechanically supplied spelling (RDPG-LEX-012(2)), so a mode can specialise its parent locally; declaration order then settles what is left in a way the author controls.

`@tokens` is the one vocabulary shared by analysis, the parser and whichever lexer fills the buffer, so the lexer block adds no kinds and analysis never reads it (RDPG-LEX-001(5), RDPG-LEX-013): adding a generated lexer cannot change parser prediction. A declared kind that a requested lexer never produces is unreachable from source text and usually means a missing lexical rule, so it is an error (RDPG-LEX-001(6)); `EndOfInput` and `Error` are exempt. `@depth` takes only `0` because depth zero is the boundary interpolation needs: a `}` inside nested braces closes a brace, while a `}` at depth zero can end the interpolation (RDPG-LEX-006(6)).

## Terminology

- **Code unit.** One UTF-16 `char` of the source text. Lexical expressions
  match code units.
- **Spelling.** A quoted key of a token def in `@tokens`, such as `"fn"` or
  `"+="`, together with the token kind it maps to.
- **Word spelling.** A spelling whose first code unit is an ASCII letter or
  `_` and whose remaining code units are ASCII letters, ASCII digits, or `_`.
  Every other spelling is a non-word spelling.
- **Alternative.** One `|`-separated branch of a token or trivia rule, with
  its annotations. Alternatives are the candidates the lexer ranks.
- **Frame.** A pair `(mode, depth)` on the lexer's frame stack. The top frame
  is the current frame.

## Model

```mermaid
flowchart LR
    Block["@lexer block"]
    Resolve["resolve names,\nexpand spellings"]
    Classes["code-unit classes"]
    Nfa["NFA per mode\nand phase"]
    Dfa["minimal DFA per\nmode and phase"]
    Emit["lexer class + tables\n(its own file)"]
    Runtime["Rdpg.Runtime.Lexer"]
    Buffer["TokenBuffer + LexErrors"]

    Block --> Resolve --> Classes --> Nfa --> Dfa --> Emit
    Emit -. "interpreted by" .-> Runtime --> Buffer
```

Each call to the runtime lexer's `Next()` first skips trivia, then takes one
token by the ranking of RDPG-LEX-012, then runs that alternative's actions.
Modes decide which rules apply; a stack of frames lets a mode be entered and
left, as a template or interpolation hole is.

## Rules and invariants

### RDPG-LEX-001 — The `@lexer` block

1. A grammar may contain at most one `@lexer` block. A second one is a
   `LEX_BLOCK_DUPLICATE` error.

2. The block holds, in any order, `@class`, `@fragment`, `@tokenset`,
   `@newline`, and `@mode` declarations:

   ```ebnf
   @class Name = expr ;
   @fragment Name = expr ;
   @tokenset Name = ref { , ref } ;
   @newline expr ;
   @mode Name [ : Parent ] [ @eof(Code) ] { ... }
   ```

3. The block must declare at least one mode; a block with none is a
   `LEX_NO_MODE` error. The first mode declared is the start mode.

4. Class, fragment, token-set, and mode names share one namespace. A name
   declared twice is a `LEX_DUPLICATE_NAME` error, and so is a class or
   fragment named `Any`. A name that is referenced and not declared is a
   `LEX_UNKNOWN_NAME` error, within the limit of RDPG-LEX-002(7).

5. The block cannot add token kinds. Every token kind its rules produce is a
   kind `@tokens` declares.

6. Reference: The block does not change the parser a grammar generates;
   analysis and planning (RDPG-ANALYSIS) never read it.

### RDPG-LEX-002 — Lexical expressions

1. A lexical expression is built from these forms:

   | Form | Matches |
   |---|---|
   | `"abc"`, `'a'` | that sequence of code units |
   | `'a'..'z'` | one code unit in the inclusive range |
   | `A, B` | `A` then `B` |
   | `A \| B` | `A` or `B` |
   | `[ A ]` | `A` or nothing |
   | `{ A }` | zero or more `A` |
   | `( A )` | `A` |
   | `~C` | one code unit that `C` does not match |
   | `A - B` | every string `A` matches and `B` does not |
   | `Any` | any one code unit |
   | `@unicode(Cat, ...)` | one code unit in any listed general category |
   | `@property(Prop, ...)` | one code point with any listed property: a code unit, or a surrogate pair |
   | `@upto("s")` | any string that does not contain `s` |
   | `Name` | the class or fragment named `Name` |

2. `~` binds tightest and applies to one primary. `,` binds tighter than `-`,
   and `-` binds tighter than `|`. `-` is left-associative.

3. A string denotes its decoded text (RDPG-GRAMMAR-002(4)). Each end of a
   `..` range must be a string of exactly one code unit, and the first must
   not be greater than the second; otherwise the range is a
   `LEX_NOT_A_CLASS` error.

4. `@upto("s")` means `{ Any } - ( { Any }, "s", { Any } )`. An empty
   string is a `LEX_UPTO_EMPTY` error.

5. `~C`, the body of a `@class`, the operand of `@ahead`, and the `@newline`
   expression must each match only single code units. An expression that can
   match the empty string or two or more code units there is a
   `LEX_NOT_A_CLASS` error.

6. A class or fragment must not refer to itself, directly or through other
   classes and fragments. Such a cycle is a `LEX_RECURSIVE` error. Every
   lexical expression therefore denotes a regular language.

7. The body of a class or fragment is checked when a rule, an annotation or
   `@newline` reaches its name, directly or through other classes and
   fragments. An error in one that nothing reaches is not reported.

### RDPG-LEX-003 — Unicode categories

1. `@unicode` takes one or more general-category names. A two-letter name
   (`Lu`, `Nd`, `Zs`, ...) is that category. A one-letter name (`L`, `M`,
   `N`, `P`, `S`, `Z`, `C`) is every category that begins with that letter.
   Any other name is a `LEX_UNICODE_CATEGORY` error.

2. The generator resolves each `@unicode` to code-unit ranges when it
   generates the lexer, from character data that rdpg carries: the general
   category of each UTF-16 code unit, taken from one .NET release's
   `CharUnicodeInfo`. The runtime hosting the generator never changes the
   ranges (RDPG-CONTRACT-014). Each code unit is classified on its own, so a
   code point outside the Basic Multilingual Plane is never in a category's
   ranges.

3. A generated file whose lexer uses `@unicode` or `@property` must name, in its
   header, the .NET major version the carried character data came from.

4. `@property` takes one or more code-point property names: `ID_Start` and
   `ID_Continue`, the identifier properties of Unicode Standard Annex #31. Any
   other name is a `LEX_UNICODE_PROPERTY` error.
   - It matches one code point that has any of the named properties, in every
     plane: a code point of the Basic Multilingual Plane as its code unit, and a
     supplementary one as its surrogate pair, a high surrogate then a low one. A
     lone surrogate is never matched.
   - Because it may match two code units, it is not a class (RDPG-LEX-002(5)): it
     may stand in a fragment or a token rule, not in a `@class`, under `~` or in
     `@ahead`.
   - The generator resolves each name to code-point ranges that rdpg carries,
     derived as Unicode's DerivedCoreProperties.txt derives them: ID_Start is the
     categories `Lu`, `Ll`, `Lt`, `Lm`, `Lo`, `Nl` and Other_ID_Start, less
     Pattern_Syntax and Pattern_White_Space; ID_Continue is ID_Start with `Mn`,
     `Mc`, `Nd`, `Pc` and Other_ID_Continue, less the same. The categories are
     those of every code point in the same .NET release's `CharUnicodeInfo` as
     clause 2, and the four lists are carried with them. The runtime hosting the
     generator never changes the ranges (RDPG-CONTRACT-014).

### RDPG-LEX-004 — Token sets and line breaks

1. `@tokenset Name = ref, ...;` names a set of token kinds for `@after`. A
   `ref` is `$Kind`, a quoted spelling, or `@soft($Kind)`, which means every
   soft token of `$Kind` (RDPG-GRAMMAR-004(3)). A kind or spelling `@tokens`
   does not declare is a `LEX_UNKNOWN_TOKEN` error in a set some `@after`
   names; a set none names is not checked.

2. `@newline expr;` names the code units that count as line breaks. It may
   appear at most once; a second is a `LEX_DUPLICATE_NAME` error.

3. A grammar with a `@lexer` block that uses the `@newline` guard atom
   (RDPG-GRAMMAR-008(4)) must declare `@newline`; otherwise it is a
   `LEX_NEWLINE_UNDECLARED` error.

### RDPG-LEX-005 — Modes

1. A mode's body holds, in any order, `@trivia { ... }` blocks, token rules,
   `@spellings Group, ...;` declarations, and spelling annotations. Its trivia
   rules are those of all its `@trivia` blocks, in order.

2. `@mode Name : Parent` inherits the parent mode's trivia rules, token rules,
   spellings, and spelling annotations, including what the parent inherits.
   An inheritance cycle is a `LEX_MODE_CYCLE` error.

3. `@eof(Code)` names a lexical error that end of input reports while a frame
   of this mode is open (RDPG-LEX-010(4)).

### RDPG-LEX-006 — Token rules and trivia rules

1. A token rule is `Target { annotation } = alternative { | alternative } ;`,
   where `Target` is `$Kind` or a quoted spelling that `@tokens` declares; any
   other target is a `LEX_UNKNOWN_TOKEN` error. Each alternative is a lexical
   expression followed by zero or more annotations. The rule produces
   `Target`'s kind.

2. An annotation written after the target applies to every alternative of the
   rule, before the alternative's own annotations.

3. A trivia rule is `Name = alternative { | alternative } ;` inside
   `@trivia`. Its name labels it and is not a token kind. A trivia
   alternative may carry `@error`, `@ahead`, `@after`, `@depth(0)`, and
   `@bof`; `@keywords` and the actions are a `LEX_ANNOTATION_BAD` error there.

4. An alternative that matches the empty string is a `LEX_EMPTY_MATCH` error.

5. An annotation is `@keywords[(Group, ...)]`, `@error(Code)`, an action
   (RDPG-LEX-009), or a condition (RDPG-LEX-011). Annotations follow the
   expression they annotate, so `@ahead` can only stand at the end of an
   alternative; an annotation inside an expression is a `PARSE` error.

6. An alternative may carry at most one condition of each kind, one `@error`,
   and one `@keywords`. `@depth` takes only `0`. Violations are
   `LEX_ANNOTATION_BAD` errors.

### RDPG-LEX-007 — Spellings

1. `@spellings Group, ...;` makes each non-word spelling of the named
   `@tokens` groups an alternative of the mode that matches exactly that
   spelling and produces its kind. A group `@tokens` does not declare is a
   `LEX_UNKNOWN_GROUP` error.

2. A spelling whose kind an explicit token rule of the mode produces, its own
   or inherited, is left out, so that rule alone lexes the kind.

3. A spelling annotation `"s" { annotation } ;` attaches its annotations to
   the spelling alternative for `s`. `s` must be a spelling the mode's
   `@spellings` lexes, its own or inherited; otherwise it is a
   `LEX_SPELLING_UNKNOWN` error. A mode's own annotation of a spelling
   replaces an inherited one.

4. A spelling alternative that can never win, because an alternative ranked
   above it (RDPG-LEX-012) matches the same text with no condition, is a
   `LEX_SPELLING_SHADOWED` error.

### RDPG-LEX-008 — Keywords

1. `@keywords(Group, ...)` on an alternative makes the lexer look up the
   alternative's matched text among the word spellings of the named groups.
   With no arguments it looks among the word spellings of every group. When
   the text is one of them, the token takes that spelling's kind instead of
   the rule's.

2. Every word spelling an alternative's `@keywords` names must be text that
   the alternative's own expression matches. One that is not is a
   `LEX_KEYWORD_UNLEXABLE` error.

3. The lookup compares code units exactly. For example, it reads
   `i\u0066` as the raw text, with the backslash and digits intact.

### RDPG-LEX-009 — Frames and actions

1. The lexer keeps a stack of frames. It starts with one frame, the start
   mode at depth 0. Only the current frame's mode and depth decide what the
   lexer matches.

2. The actions an alternative can carry are these, and they run in the order
   written after the alternative wins:

   | Action | Effect |
   |---|---|
   | `@push(Mode)` | pushes the frame `(Mode, 0)` |
   | `@pop` | pops the current frame |
   | `@open` | adds 1 to the current frame's depth |
   | `@close` | subtracts 1 from the current frame's depth, unless it is 0 |

3. `@pop` in a mode that no `@push` names is a `LEX_POP_UNPUSHED` error. At
   run time `@pop` never pops the last frame.

### RDPG-LEX-010 — One token: two phases

1. `Next()` returns the next token. It first runs the trivia phase: while a
   trivia alternative of the current mode matches at the current position,
   the lexer takes the best one by RDPG-LEX-012 and moves past it. A mode
   with no trivia rules skips nothing.

2. Then it runs the token phase: it takes the best token alternative of the
   current mode by RDPG-LEX-012 and returns a token of that alternative's
   kind, after the keyword lookup of RDPG-LEX-008, over the text it matched.

3. Because trivia is skipped before any token rule is tried, text that trivia
   matches is never the start of a token. `/*x*/abc` is a comment followed by
   a word even where a rule could match `/*x*/`.

4. At the end of the text `Next()` returns `EndOfInput`, with length 0 at the
   end offset. First it reports, for each open frame from the current one
   outwards whose mode declares `@eof(Code)`, the error `Code` at the end
   offset with length 0. Every later call returns `EndOfInput` again and
   reports nothing.

5. Every token `Next()` returns except `EndOfInput` covers at least one code
   unit, so lexing any text terminates.

### RDPG-LEX-011 — Conditions

1. A condition removes an alternative from the ranking at a given length
   when it does not hold:

   | Condition | Holds when |
   |---|---|
   | `@ahead(C)` | the code unit after the match is one `C` matches |
   | `@ahead(!C)` | there is no code unit after the match, or it is not one `C` matches |
   | `@after(Set)` | the lexer has returned a token and the last one it returned is in `Set` |
   | `@after(!Set)` | the lexer has returned no token, or the last one is not in `Set` |
   | `@depth(0)` | the current frame's depth is 0 |
   | `@bof` | the match starts at offset 0 |

2. `Set` is a `@tokenset` name. Trivia is not a token; `@after` looks past it
   to the last token returned.

### RDPG-LEX-012 — Which alternative wins

1. The lexer takes the longest match: the greatest length at which some
   alternative matches with its conditions holding. When the text stops
   matching partway through a longer candidate, the lexer backs off to that
   length.

2. Among alternatives that match at that length with their conditions
   holding, it takes the first in this order:
   1. an alternative of the mode itself before an inherited one, and one
      inherited from a nearer ancestor before one from a farther ancestor;
   2. then an alternative of an explicit rule before a spelling alternative;
   3. then the earlier rule, and within a rule the earlier alternative, in
      declaration order.

3. When no alternative matches, the token phase returns the grammar's `Error`
   kind over one code point: a high surrogate followed by a low surrogate is
   two code units, and any other code unit is one. The token carries the
   error `InvalidCharacter`.

4. A grammar with a `@lexer` block must declare a token kind named `Error` in
   `@tokens`; otherwise it is a `LEX_NO_ERROR_KIND` error. The grammar's
   `EndOfInput` kind is the one RDPG-CONTRACT-009 names.

### RDPG-LEX-013 — Every kind is produced

1. Every kind `@tokens` declares, except `EndOfInput` and `Error`, must be
   produced by a token rule, a spelling alternative, or a keyword lookup. A
   kind none of them produces is a `LEX_KIND_UNPRODUCED` error.

### RDPG-LEX-014 — Lexical errors

1. `@error(Code)` on an alternative gives the token it produces, or the
   trivia it skips, the error `Code`. The alternative still produces its
   token or skips its trivia.

2. Reference: Because the longest match wins, a well-formed alternative wins
   whenever it applies. A loose recovery alternative declared after a strict
   one ties with it on well-formed text and loses by order, and wins alone on
   malformed text.

3. The generated error enum has the member `None = 0`, then
   `InvalidCharacter`, then each code the block names in `@error` or `@eof`,
   once each, in the order the block first names them. The grammar names only
   codes; the host writes the messages.

4. The runtime lexer records every error in `Errors`, in the order it finds
   them, as a `LexError` of its code, start, and length. A token's own error is
   also its `LexToken.Error`, which is `0` for a well-formed token. A trivia
   error covers the trivia's text.

### RDPG-LEX-015 — Line breaks

1. When the block declares `@newline`, the lexer sets a token's
   `NewlineBefore` when the trivia skipped since the previous token contains a
   code unit the `@newline` expression matches. Otherwise `NewlineBefore` is
   always false.

2. Reference: The parser reads the flag through `GuardNewlineBefore`, which
   is false for every part of a split token after the first
   (RDPG-RECOVERY-013(4)).

### RDPG-LEX-016 — The generated lexer

1. When a grammar has a `@lexer` block, generation can complete a lexer
   class (RDPG-CONTRACT-010). The lexer's file declares the error enum and
   the class's part, which derives from `Rdpg.Runtime.Lexer`. The error enum
   is named after the class with `Error` appended. Asking for a lexer from a
   grammar with no `@lexer` block is an error.

2. The class exposes its tables as `public static readonly LexerTables
   Tables`, built through `Rdpg.Runtime.ContractV1.Lexer`, and its generated
   part declares one public constructor, taking the source text as
   `ReadOnlyMemory<char>`.

3. The tables hold a map from code unit to code-unit class, a direct table
   for the 128 ASCII code units and sorted ranges above them; one
   deterministic transition table over those classes, with a start state for
   each mode's trivia and token phases. The tables also hold the accepting
   alternatives for each state in the order of RDPG-LEX-012, and each
   alternative's kind, error, keyword set, conditions, and actions.

4. The builder minimizes each mode's trivia and token DFA using the ordered
   lists of accepting alternatives. It then shares table entries for
   alternatives with identical runtime properties.

5. The keyword lookup is emitted as a `switch` over the matched text for each
   distinct set of `@keywords` groups, so it allocates nothing.

6. Generating the same grammar twice must produce the same files.

### RDPG-LEX-017 — The runtime lexer

1. `Rdpg.Runtime.Lexer` interprets the tables of RDPG-LEX-016 as this
   chapter specifies. `Next()` returns one `LexToken`; `Tokenize()` calls
   `Next()` from the current position up to and including `EndOfInput` and
   returns a `TokenBuffer`. `Errors` lists the errors found so far.

2. The lexer never throws on any text. Every code unit of the text is either
   inside a token, inside trivia, or reported as `Error`.

3. `Next()` can allocate to record errors or when a push grows the frame stack.

## Failure behavior

Every check in this chapter reports a grammar diagnostic with the code named
beside it, as an error. A grammar with any of these errors generates nothing.
At run time the lexer has no failure mode: malformed text becomes tokens that
carry errors (RDPG-LEX-014) or `Error` tokens (RDPG-LEX-012(3)).

## Conformance

<!-- Evidence references correspond to // spec: links in tests. -->

| Rule | Evidence | Level |
|---|---|---|
| RDPG-LEX-001(1) | `LexerGenerationConformanceTests.AGrammarHasAtMostOneLexerBlock` | structural |
| RDPG-LEX-001(2) | `LexerGenerationConformanceTests.ALexerBlockDeclaresAtLeastOneMode` | structural |
| RDPG-LEX-001(3) | `LexerGenerationConformanceTests.ALexerBlockDeclaresAtLeastOneMode` | structural |
| RDPG-LEX-001(4) | `LexerGenerationConformanceTests.AReferenceNamesADeclaration`, `LexerGenerationConformanceTests.NamesAreDeclaredOnce` | structural |
| RDPG-LEX-001(5) | `LexerGenerationConformanceTests.ARuleProducesOnlyADeclaredKind` | structural |
| RDPG-LEX-001(6) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-LEX-002(1) | `LexerTests.AnUnterminatedTextEndsBeforeTheLineBreak`, `LexerTests.TemplateTextIsADifferenceThatStopsBeforeAHole` | structural |
| RDPG-LEX-002(2) | `LexerGenerationConformanceTests.SequenceBindsTighterThanDifferenceAndDifferenceTighterThanAlternation` | structural |
| RDPG-LEX-002(3) | `LexerGenerationConformanceTests.ClassesMatchOnlySingleCodeUnits` | structural |
| RDPG-LEX-002(4) | `LexerGenerationConformanceTests.UptoTakesANonEmptyString` | structural |
| RDPG-LEX-002(5) | `LexerGenerationConformanceTests.APropertyMatchesOneCodePointAndSoIsNoClass`, `LexerGenerationConformanceTests.ClassesMatchOnlySingleCodeUnits` | structural |
| RDPG-LEX-002(6) | `LexerGenerationConformanceTests.FragmentsCannotReferToThemselves` | structural |
| RDPG-LEX-002(7) | `LexerGenerationConformanceTests.ADeclarationNothingReachesIsNotChecked` | structural |
| RDPG-LEX-003(1) | `LexerGenerationConformanceTests.UnicodeTakesGeneralCategoryNames` | structural |
| RDPG-LEX-003(2) | `LexerTests.UnicodeCategoriesClassifyEachCodeUnit`, `UnicodeCategoryDataTests.EveryCodeUnitHasItsRuntimeCategory`, `UnicodeCategoryDataTests.TheCarriedTableIsThisRuntimesCharacterData` | structural |
| RDPG-LEX-003(3) | `LexerGenerationConformanceTests.AFileWhoseLexerUsesAPropertyNamesItsCharacterData`, `LexerGenerationConformanceTests.AFileWhoseLexerUsesUnicodeNamesItsCharacterData` | structural |
| RDPG-LEX-003(4) | `LexerGenerationConformanceTests.AFileWhoseLexerUsesAPropertyNamesItsCharacterData`, `LexerGenerationConformanceTests.APropertyMatchesOneCodePointAndSoIsNoClass`, `LexerGenerationConformanceTests.APropertyTakesASupplementaryCodePointAsItsSurrogatePair`, `LexerGenerationConformanceTests.PropertyTakesTheIdentifierPropertyNames`, `UnicodePropertyDataTests.EveryStartingCharacterContinuesAndNoSurrogateIsEither`, `UnicodePropertyDataTests.IdentifierPropertiesFollowUnicodesDerivation`, `UnicodePropertyDataTests.TheCarriedRangesAreThisRuntimesDerivation` | structural |
| RDPG-LEX-004(1) | `LexerGenerationConformanceTests.ARuleProducesOnlyADeclaredKind`, `LexerGenerationConformanceTests.ADeclarationNothingReachesIsNotChecked` | structural |
| RDPG-LEX-004(2) | `LexerGenerationConformanceTests.ANewlineGuardNeedsNewlineDeclared` | structural |
| RDPG-LEX-004(3) | `LexerGenerationConformanceTests.ANewlineGuardNeedsNewlineDeclared` | structural |
| RDPG-LEX-005(1) | `LexerGenerationConformanceTests.AModesTriviaIsEveryTriviaBlocksRules` | structural |
| RDPG-LEX-005(2) | `LexerGenerationConformanceTests.AModesOwnSpellingAnnotationReplacesTheInheritedOne`, `LexerGenerationConformanceTests.ModesCannotInheritFromThemselves`, `LexerTests.AHoleEndsAtTheBraceThatClosesItAtDepthZero` | structural |
| RDPG-LEX-005(3) | `LexerTests.EndOfInputReportsEveryOpenFramesEofErrorOnce` | structural |
| RDPG-LEX-006(1) | `LexerGenerationConformanceTests.ARuleProducesOnlyADeclaredKind` | structural |
| RDPG-LEX-006(2) | `LexerGenerationConformanceTests.AHeaderAnnotationAppliesToEveryAlternative` | structural |
| RDPG-LEX-006(3) | `LexerGenerationConformanceTests.AnnotationsAreChecked` | structural |
| RDPG-LEX-006(4) | `LexerGenerationConformanceTests.AnAlternativeMustConsumeInput` | structural |
| RDPG-LEX-006(5) | `LexerGenerationConformanceTests.AnAnnotationInsideAnExpressionIsASyntaxError` | structural |
| RDPG-LEX-006(6) | `LexerGenerationConformanceTests.AnnotationsAreChecked` | structural |
| RDPG-LEX-007(1) | `LexerGenerationConformanceTests.SpellingsLexNonWordSpellingsExceptThoseAnExplicitRuleProduces` | structural |
| RDPG-LEX-007(2) | `LexerGenerationConformanceTests.SpellingsLexNonWordSpellingsExceptThoseAnExplicitRuleProduces` | structural |
| RDPG-LEX-007(3) | `LexerGenerationConformanceTests.AModesOwnSpellingAnnotationReplacesTheInheritedOne`, `LexerGenerationConformanceTests.ASpellingAnnotationNamesALexedSpelling`, `LexerTests.AheadLooksAtTheCodeUnitAfterTheMatch` | structural |
| RDPG-LEX-007(4) | `LexerGenerationConformanceTests.ASpellingThatCanNeverWinIsAnError` | structural |
| RDPG-LEX-008(1) | `LexerGenerationConformanceTests.KeywordsCompareTheMatchedTextExactly`, `LexerTests.AKeywordLookupGivesEveryWordSpellingItsOwnKind`, `LexerTests.AnAlternativeWithoutKeywordsNeverBecomesAKeyword` | structural |
| RDPG-LEX-008(2) | `LexerGenerationConformanceTests.AKeywordItsAlternativeCannotLexIsAnError` | structural |
| RDPG-LEX-008(3) | `LexerGenerationConformanceTests.KeywordsCompareTheMatchedTextExactly` | structural |
| RDPG-LEX-009(1) | `LexerTests.AHoleEndsAtTheBraceThatClosesItAtDepthZero`, `LexerTests.TemplatesNestInsideHoles` | structural |
| RDPG-LEX-009(2) | `LexerTests.AHoleEndsAtTheBraceThatClosesItAtDepthZero`, `LexerTests.TemplatesNestInsideHoles` | structural |
| RDPG-LEX-009(3) | `LexerGenerationConformanceTests.PopNeedsAPushAndNeverPopsTheLastFrame` | structural |
| RDPG-LEX-010(1) | `LexerTests.TriviaIsSkippedBeforeAnyTokenRuleIsTried` | structural |
| RDPG-LEX-010(2) | `LexerTests.AKeywordLookupGivesEveryWordSpellingItsOwnKind` | structural |
| RDPG-LEX-010(3) | `LexerTests.TriviaIsSkippedBeforeAnyTokenRuleIsTried` | structural |
| RDPG-LEX-010(4) | `LexerTests.EndOfInputReportsEveryOpenFramesEofErrorOnce` | structural |
| RDPG-LEX-010(5) | `LexerGenerationConformanceTests.AnAlternativeMustConsumeInput` | structural |
| RDPG-LEX-011(1) | `LexerGenerationConformanceTests.AHeaderAnnotationAppliesToEveryAlternative`, `LexerTests.AfterLooksAtTheLastTokenReturned`, `LexerTests.AheadLooksAtTheCodeUnitAfterTheMatch`, `LexerTests.BofHoldsOnlyAtOffsetZero` | structural |
| RDPG-LEX-011(2) | `LexerTests.AfterLooksAtTheLastTokenReturned` | structural |
| RDPG-LEX-012(1) | `LexerTests.TheLongestMatchWinsAndBacksOffToTheLastAcceptedLength` | structural |
| RDPG-LEX-012(2) | `LexerGenerationConformanceTests.OnATieAnOwnRuleBeatsAnInheritedOneAndAnExplicitRuleBeatsASpelling`, `LexerTests.AHoleEndsAtTheBraceThatClosesItAtDepthZero`, `LexerTests.ALooseRecoveryFormWinsOnlyOnMalformedText` | structural |
| RDPG-LEX-012(3) | `LexerTests.ALoneSurrogateIsOneErrorToken`, `LexerTests.AnUnmatchedCodePointIsOneErrorToken` | structural |
| RDPG-LEX-012(4) | `LexerGenerationConformanceTests.ALexerNeedsAnErrorKind` | structural |
| RDPG-LEX-013 | `LexerGenerationConformanceTests.EveryKindIsProduced` | structural |
| RDPG-LEX-014(1) | `LexerTests.ALooseRecoveryFormWinsOnlyOnMalformedText`, `LexerTests.AnUnterminatedTextEndsBeforeTheLineBreak`, `LexerTests.ATriviaErrorCoversTheTriviasText` | structural |
| RDPG-LEX-014(2) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-LEX-014(3) | `LexerGenerationConformanceTests.ErrorCodesAreNumberedInTheOrderTheBlockNamesThem` | structural |
| RDPG-LEX-014(4) | `LexerTests.ALooseRecoveryFormWinsOnlyOnMalformedText`, `LexerTests.ATriviaErrorCoversTheTriviasText` | structural |
| RDPG-LEX-015(1) | `LexerTests.ALineBreakInTheTriviaBeforeATokenSetsItsFlag` | structural |
| RDPG-LEX-015(2) | no evidence required — the obligation is stated elsewhere | reference |
| RDPG-LEX-016(1) | `LexerGenerationConformanceTests.TheLexerClassDerivesFromTheRuntimeLexer`, `PartialEmissionTests.ALexerNeedsALexerBlock` | structural |
| RDPG-LEX-016(2) | `LexerGenerationConformanceTests.TheLexerClassDerivesFromTheRuntimeLexer`, `LexerTests.TheGeneratedParserReadsWhatTheGeneratedLexerTokenizes` | structural |
| RDPG-LEX-016(3) | `LexerGenerationConformanceTests.EachModesAutomatonIsMinimal` | structural |
| RDPG-LEX-016(4) | `LexerGenerationConformanceTests.EachModesAutomatonIsMinimal` | structural |
| RDPG-LEX-016(5) | `LexerGenerationConformanceTests.TheLexerClassDerivesFromTheRuntimeLexer`, `LexerTests.AKeywordLookupGivesEveryWordSpellingItsOwnKind` | structural |
| RDPG-LEX-016(6) | `LexerGenerationConformanceTests.AFileWhoseLexerUsesUnicodeNamesItsCharacterData` | structural |
| RDPG-LEX-017(1) | `LexerTests.TheGeneratedParserReadsWhatTheGeneratedLexerTokenizes` | structural |
| RDPG-LEX-017(2) | `LexerTests.AnUnmatchedCodePointIsOneErrorToken` | structural |
| RDPG-LEX-017(3) | `LexerTests.NextAllocatesNothingForWellFormedText` | structural |
