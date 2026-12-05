using System.Text.Json;

namespace Rdpg.Index;

public static class DumpJson
{
    public static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string Write(IndexDump dump) => JsonSerializer.Serialize(dump, Options);
}
