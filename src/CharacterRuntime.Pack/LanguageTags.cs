namespace CharacterRuntime.Pack;

/// <summary>BCP 47 language tags (CharacterPack.md §5.1, §6.2, §9): syntax, case-insensitive comparison and RFC 4647 lookup.</summary>
internal static class LanguageTags
{
    /// <summary>Longest accepted tag (CharacterPack.md §16, RFC 5646 §4.4.1).</summary>
    public const int MaxLength = 35;

    /// <summary>The regular grandfathered tags of RFC 5646 §2.2.8: they match the <c>langtag</c> production but are not langtags, and
    /// are refused like the irregular ones.</summary>
    static readonly HashSet<string> RegularGrandfathered = new(StringComparer.OrdinalIgnoreCase)
        { "art-lojban", "cel-gaulish", "no-bok", "no-nyn", "zh-guoyu", "zh-hakka", "zh-min", "zh-min-nan", "zh-xiang" };

    /// <summary>True for a well-formed RFC 5646 <c>langtag</c> (language, extlang, script, region, variants, extensions, private use; not a
    /// grandfathered or private-use-only tag) of at most 35 characters, without a repeated variant or extension singleton. Validity against
    /// the IANA registry is not checked.</summary>
    public static bool IsWellFormed(string? tag)
    {
        if (string.IsNullOrEmpty(tag) || tag.Length > MaxLength) return false;
        if (RegularGrandfathered.Contains(tag)) return false;
        string[] parts = tag.Split('-');
        foreach (string p in parts) if (p.Length is 0 or > 8 || !p.All(char.IsAsciiLetterOrDigit)) return false;
        int i = 0;
        // language: 2–3 letters with up to three 3-letter extlangs, or 4–8 letters.
        if (!Alpha(parts[0]) || parts[0].Length < 2) return false;
        bool shortLanguage = parts[0].Length <= 3;
        i = 1;
        if (shortLanguage)
        {
            int extlangs = 0;
            while (i < parts.Length && extlangs < 3 && parts[i].Length == 3 && Alpha(parts[i])) { i++; extlangs++; }
        }
        if (i < parts.Length && parts[i].Length == 4 && Alpha(parts[i])) i++;                                   // script
        if (i < parts.Length && (parts[i].Length == 2 && Alpha(parts[i]) || parts[i].Length == 3 && Digit(parts[i]))) i++; // region
        var variants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (i < parts.Length && IsVariant(parts[i])) { if (!variants.Add(parts[i])) return false; i++; }
        var singletons = new HashSet<char>();
        while (i < parts.Length && parts[i].Length == 1 && char.ToLowerInvariant(parts[i][0]) != 'x')
        {
            if (!singletons.Add(char.ToLowerInvariant(parts[i][0]))) return false;
            i++;
            int start = i;
            while (i < parts.Length && parts[i].Length >= 2) i++;
            if (i == start) return false;
        }
        if (i < parts.Length && parts[i].Length == 1 && char.ToLowerInvariant(parts[i][0]) == 'x')
        {
            i++;
            if (i == parts.Length) return false;
            i = parts.Length; // private-use subtags: 1–8 alphanumerics each (checked above)
        }
        return i == parts.Length;
    }

    static bool Alpha(string s) => s.All(char.IsAsciiLetter);
    static bool Digit(string s) => s.All(char.IsAsciiDigit);
    static bool IsVariant(string s) => s.Length is >= 5 and <= 8 || s.Length == 4 && char.IsAsciiDigit(s[0]);

    /// <summary>True for <c>und</c> in any case (CharacterPack.md §6.2: not allowed as a variant language).</summary>
    public static bool IsUndetermined(string tag) => string.Equals(tag, "und", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tags are compared ignoring ASCII case only (§6.2): no Unicode case folding.</summary>
    public static bool AreEqual(string? a, string? b)
    {
        if (a == null || b == null) return a == b;
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i] && AsciiLower(a[i]) != AsciiLower(b[i])) return false;
        return true;
    }

    static char AsciiLower(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;

    /// <summary>The RFC 4647 §3.4 lookup of one preferred tag among <paramref name="available"/>: the tag itself, then repeatedly the tag
    /// with its last subtag removed (and a single-character subtag left at the end removed with it), compared ignoring case. A wildcard
    /// <c>*</c> and a range that shrinks to nothing match nothing. Returns the index of the match or −1.</summary>
    public static int Lookup(string preferred, IReadOnlyList<string> available)
    {
        if (string.IsNullOrEmpty(preferred) || preferred == "*") return -1;
        string range = preferred;
        while (true)
        {
            for (int k = 0; k < available.Count; k++) if (AreEqual(available[k], range)) return k;
            int dash = range.LastIndexOf('-');
            if (dash < 0) return -1;
            range = range[..dash];
            int previous = range.LastIndexOf('-');
            if (previous >= 0 && range.Length - previous - 1 == 1) range = range[..previous];
            // A malformed tag ("-", "-cs") shrinks to nothing: it matches no variant, in particular not a language-neutral one (§9).
            if (range.Length == 0) return -1;
        }
    }
}
