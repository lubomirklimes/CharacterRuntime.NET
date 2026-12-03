namespace CharacterRuntime.Pack;

/// <summary>Entry paths (CharacterPack.md §6.1).</summary>
internal static class PackPaths
{
    /// <summary>The manifest's fixed name (§2.2).</summary>
    public const string Manifest = "characterpack.json";
    /// <summary>The reserved root directory for detached signatures (§6.1, §11.3).</summary>
    public const string SignaturesPrefix = "signatures/";
    public const int MaxBytes = 200, MaxSegments = 8, MaxSegmentLength = 64;

    /// <summary>True when <paramref name="path"/> is a valid entry path: ASCII, 1–8 segments separated by <c>/</c>, at most 200 bytes,
    /// each segment matching <c>[a-z0-9_-]([a-z0-9._-]{0,62}[a-z0-9_-])?</c>, and no segment whose part before its first <c>.</c> is a
    /// Windows device name.</summary>
    public static bool IsValid(string path)
    {
        if (path.Length is 0 or > MaxBytes) return false;
        int segments = 0;
        foreach (var range in path.AsSpan().Split('/'))
        {
            if (++segments > MaxSegments || !IsValidSegment(path.AsSpan()[range])) return false;
        }
        return true;
    }

    static bool IsValidSegment(ReadOnlySpan<char> s)
    {
        if (s.Length is 0 or > MaxSegmentLength) return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            bool edge = c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-';
            if (!(edge || (c == '.' && i > 0 && i < s.Length - 1))) return false;
        }
        int dot = s.IndexOf('.');
        return !IsDeviceName(dot < 0 ? s : s[..dot]);
    }

    static bool IsDeviceName(ReadOnlySpan<char> stem)
    {
        if (stem is "con" or "prn" or "aux" or "nul") return true;
        return stem.Length == 4 && (stem.StartsWith("com") || stem.StartsWith("lpt")) && stem[3] is >= '1' and <= '9';
    }

    /// <summary>True for a path under the reserved <c>signatures/</c> directory (including the directory entry itself).</summary>
    public static bool IsReserved(string path) => path.StartsWith(SignaturesPrefix, StringComparison.Ordinal);
}
