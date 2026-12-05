// Prints the tree of the program given as an argument, or of a sample.
Console.Write(TinyLanguage.SyntaxTree.Print(args.Length > 0 ? string.Join(" ", args) : "let answer = 6 * (3 + 4); print -answer / 2;"));
