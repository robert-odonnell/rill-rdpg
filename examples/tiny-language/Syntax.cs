using Rdpg.Runtime;

namespace TinyLanguage;

// rdpg completes these two classes from TinyLanguage.ebnf when the project
// builds. Everything about them but their contents is declared here.
[RdpgLexer]
public sealed partial class Lexer
{
}

[RdpgParser]
public sealed partial class Parser
{
}
