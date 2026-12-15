namespace Elevate.Core.Support;

/// <summary>A tenant's two-letter mark and its stable colour slot, as on macOS.</summary>
public static class Monogram
{
    /// <summary>The first letters of the first two words, or the first two letters of a single word.</summary>
    public static string Initials(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = name.Split([.. name.Where(c => !char.IsLetterOrDigit(c)).Distinct()], StringSplitOptions.RemoveEmptyEntries);
        var letters = words.Length >= 2 ? $"{words[0][0]}{words[1][0]}" : string.Concat(name.Where(char.IsLetterOrDigit).Take(2));
        return letters.ToUpperInvariant();
    }

    /// <summary>FNV-1a over the tenant id: the same tenant keeps its colour between launches and platforms.</summary>
    public static int ColorIndex(string tenantId, int count)
    {
        ArgumentNullException.ThrowIfNull(tenantId);
        var hash = 2_166_136_261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(tenantId.ToLowerInvariant()))
        {
            hash = unchecked((hash ^ b) * 16_777_619u);
        }

        return (int)(hash % (uint)count);
    }
}
