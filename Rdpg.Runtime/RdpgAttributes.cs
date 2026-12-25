namespace Rdpg.Runtime;

// Marks the partial class that rdpg completes with the parser it generates
// from the project's .ebnf grammar (RDPG-SOURCEGEN-001). The class's own
// declaration owns its namespace, name, accessibility and modifiers.
#pragma implements RDPG-SOURCEGEN-001(1)
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RdpgParserAttribute : Attribute
{
}

// Marks the partial class that rdpg completes with the lexer it generates
// from the grammar's @lexer block (RDPG-SOURCEGEN-001, RDPG-LEX-016).
#pragma implements RDPG-SOURCEGEN-001(1)
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RdpgLexerAttribute : Attribute
{
}
