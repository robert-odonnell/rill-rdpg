namespace Rdpg.Core.Emit;

public static class EmitNameMap
{
    public static Dictionary<int, string> Build(
        IEnumerable<(int Id, string Name)> source,
        Func<string, string> sanitizeName,
        bool ensureUnique)
    {
        var map = new Dictionary<int, string>();
        if (!ensureUnique)
        {
            foreach (var (id, name) in source)
            {
                map[id] = sanitizeName(name);
            }

            return map;
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, rawName) in source.OrderBy(static x => x.Id))
        {
            var baseName = sanitizeName(rawName);
            var name = baseName;
            var suffix = 2;
            while (!used.Add(name))
            {
                name = $"{baseName}_{suffix}";
                suffix++;
            }

            map[id] = name;
        }

        return map;
    }
}
