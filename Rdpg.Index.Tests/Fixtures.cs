namespace Rdpg.Index.Tests;

internal static class Fixtures
{
    // System.IO.Path must be spelled out in both members: the unqualified name `Path` binds to
    // this class's own Path(string) helper, not to the BCL type.
    public static string Root => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static string Path(string name) => System.IO.Path.Combine(Root, name);
}
