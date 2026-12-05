namespace Rdpg.Index;

public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            var (repository, root, output) = ParseArgs(args);
            var dump = GrammarIndexer.IndexRepository(repository, root);
            File.WriteAllText(output, DumpJson.Write(dump));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static (string Repository, string Root, string Output) ParseArgs(string[] args)
    {
        string? repository = null, root = null, output = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--repository" when i + 1 < args.Length: repository = args[++i]; break;
                case "--root" when i + 1 < args.Length: root = args[++i]; break;
                case "--output" when i + 1 < args.Length: output = args[++i]; break;
            }
        }

        if (repository is null || root is null || output is null)
            throw new ArgumentException("Usage: --repository <name> --root <path> --output <path>");

        return (repository, root, output);
    }
}
