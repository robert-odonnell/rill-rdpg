using System.Security.Cryptography;
using System.Text;

namespace Rdpg.Index;

public static class ContentHasher
{
    public static string Hash(string content)
    {
        var normalized = content.ReplaceLineEndings("\n");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(bytes);
    }
}
