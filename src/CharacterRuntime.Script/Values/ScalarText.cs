namespace CharacterRuntime.Script.Values;

/// <summary>Strings as sequences of Unicode scalar values (CharacterScript.md §6.1, §11.1). Script strings are well-formed UTF-16
/// (<see cref="ScriptValue.FromString"/>), so every surrogate is half of a pair and ordinal UTF-16 matching of well-formed strings
/// matches whole scalars.</summary>
internal static class ScalarText
{
    /// <summary>The maximum length of a String in scalar values (§6.1, error 14 above it).</summary>
    public const int MaxLength = 65536;

    /// <summary>True when <paramref name="s"/> is well-formed UTF-16 (every surrogate is half of a pair): a sequence of scalar values.</summary>
    public static bool IsWellFormed(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(c)) return false;
        }
        return true;
    }

    /// <summary>The number of scalar values.</summary>
    public static int Length(string s)
    {
        int pairs = 0;
        foreach (char c in s) if (char.IsHighSurrogate(c)) pairs++;
        return s.Length - pairs;
    }

    /// <summary>The UTF-16 offset of the scalar with the 0-based index <paramref name="scalarIndex"/> (s.Length when it is the end).</summary>
    public static int Offset(string s, int scalarIndex)
    {
        int offset = 0;
        for (int i = 0; i < scalarIndex && offset < s.Length; i++) offset += char.IsHighSurrogate(s[offset]) ? 2 : 1;
        return offset;
    }

    /// <summary>The 0-based scalar index of a UTF-16 offset that starts a scalar.</summary>
    public static int ScalarIndex(string s, int offset)
    {
        int pairs = 0;
        for (int i = 0; i < offset; i++) if (char.IsHighSurrogate(s[i])) pairs++;
        return offset - pairs;
    }

    /// <summary>The scalars from the 0-based index <paramref name="start"/>, at most <paramref name="count"/> of them.</summary>
    public static string Substring(string s, int start, int count)
    {
        int from = Offset(s, start);
        int to = from;
        for (int i = 0; i < count && to < s.Length; i++) to += char.IsHighSurrogate(s[to]) ? 2 : 1;
        return s.Substring(from, to - from);
    }

    /// <summary>Binary comparison by Unicode scalar values, element by element; a proper prefix is smaller (§6.5). UTF-16 ordinal
    /// order differs from scalar order when a supplementary scalar meets U+E000…U+FFFF, so surrogate pairs are decoded.</summary>
    public static int Compare(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            int x = char.IsHighSurrogate(a[i]) ? char.ConvertToUtf32(a[i], a[i + 1]) : a[i];
            int y = char.IsHighSurrogate(b[j]) ? char.ConvertToUtf32(b[j], b[j + 1]) : b[j];
            if (x != y) return x < y ? -1 : 1;
            i += x > 0xFFFF ? 2 : 1;
            j += y > 0xFFFF ? 2 : 1;
        }
        return (i < a.Length ? 1 : 0) - (j < b.Length ? 1 : 0);
    }

    /// <summary>Error 14 when a result would exceed <see cref="MaxLength"/> scalar values.</summary>
    public static void CheckLength(long scalars)
    {
        if (scalars > MaxLength) throw new ScriptErrorException(ScriptErrors.OutOfStringSpace);
    }
}
