using System.Text;

namespace CharacterRuntime.Pack;

/// <summary>Value syntaxes of the manifest (CharacterPack.md §5–§6, §16).</summary>
internal static class ManifestSyntax
{
    /// <summary>Character, script and resource ids: <c>[a-z][a-z0-9-]{0,63}</c> (§6.2).</summary>
    public static bool IsId(string s)
    {
        if (s.Length is 0 or > 64 || s[0] is < 'a' or > 'z') return false;
        foreach (char c in s) if (!(c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')) return false;
        return true;
    }

    /// <summary>Package id: ids (§6.2) joined by <c>.</c>, at most 128 characters.</summary>
    public static bool IsPackageId(string s) => s.Length is > 0 and <= 128 && s.Split('.').All(IsId);

    /// <summary>A procedure or interface name of CharacterScript (CharacterScript.md §4.2): <c>[A-Za-z][A-Za-z0-9_]{0,254}</c>.</summary>
    public static bool IsScriptName(string s)
    {
        if (s.Length is 0 or > 255 || !char.IsAsciiLetter(s[0])) return false;
        foreach (char c in s) if (!(char.IsAsciiLetterOrDigit(c) || c == '_')) return false;
        return true;
    }

    /// <summary>64 lowercase hexadecimal digits (§11.1).</summary>
    public static bool IsSha256(string s) => s.Length == 64 && s.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>An ACS GUID in lowercase text form (8-4-4-4-12 hexadecimal digits, §5.3).</summary>
    public static bool IsGuid(string s)
    {
        if (s.Length != 36) return false;
        for (int i = 0; i < 36; i++)
        {
            bool dash = i is 8 or 13 or 18 or 23;
            if (dash ? s[i] != '-' : !(s[i] is (>= '0' and <= '9') or (>= 'a' and <= 'f'))) return false;
        }
        return true;
    }

    /// <summary>A SemVer 2.0.0 version (major.minor.patch with optional pre-release and build metadata; numeric identifiers without
    /// leading zeros; no empty identifiers), at most 64 characters.</summary>
    public static bool IsSemVer(string s)
    {
        if (s.Length is 0 or > 64) return false;
        string core = s, pre = "", build = "";
        int plus = s.IndexOf('+');
        if (plus >= 0) { build = s[(plus + 1)..]; core = s[..plus]; if (build.Length == 0) return false; }
        int dash = core.IndexOf('-');
        if (dash >= 0) { pre = core[(dash + 1)..]; core = core[..dash]; if (pre.Length == 0) return false; }
        string[] numbers = core.Split('.');
        if (numbers.Length != 3 || !numbers.All(IsNumeric)) return false;
        if (pre.Length > 0 && !pre.Split('.').All(id => IsIdentifier(id) && (!id.All(char.IsAsciiDigit) || IsNumeric(id)))) return false;
        if (build.Length > 0 && !build.Split('.').All(IsIdentifier)) return false;
        return true;
        static bool IsNumeric(string id) => id.Length > 0 && id.All(char.IsAsciiDigit) && (id.Length == 1 || id[0] != '0');
        static bool IsIdentifier(string id) => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
    }

    /// <summary>A URL of an author (§5.2; never fetched): <c>https://</c> followed by at least one character.</summary>
    public static bool IsHttpsUrl(string s) => s.StartsWith("https://", StringComparison.Ordinal) && s.Length > 8;

    /// <summary>Number of Unicode scalar values (the unit of the length limits of §5 and §16).</summary>
    public static int Length(string s)
    {
        int count = 0;
        foreach (Rune _ in s.EnumerateRunes()) count++;
        return count;
    }

    /// <summary>An SPDX license expression (SPDX 2.3 Annex D): license ids (<c>[A-Za-z0-9.-]+</c>, optionally followed by <c>+</c>),
    /// <c>LicenseRef-</c> and <c>DocumentRef-…:LicenseRef-…</c> references, <c>WITH</c> exceptions, <c>AND</c>, <c>OR</c> (all upper or all
    /// lower case) and parentheses. Ids are not checked against the SPDX list.</summary>
    public static bool IsSpdxExpression(string s)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (char c in s)
        {
            if (c is ' ' or '\t' or '(' or ')')
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
                if (c is '(' or ')') tokens.Add(c.ToString());
            }
            else current.Append(c);
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        int p = 0, depth = 0;
        return tokens.Count > 0 && Compound(tokens, ref p, ref depth) && p == tokens.Count;
    }

    static bool IsOperator(string t, string name) => t == name || t == name.ToLowerInvariant();
    static bool IsAnyOperator(string t) => IsOperator(t, "AND") || IsOperator(t, "OR") || IsOperator(t, "WITH");

    static bool Compound(List<string> t, ref int p, ref int depth)
    {
        if (!AndExpression(t, ref p, ref depth)) return false;
        while (p < t.Count && IsOperator(t[p], "OR")) { p++; if (!AndExpression(t, ref p, ref depth)) return false; }
        return true;
    }

    static bool AndExpression(List<string> t, ref int p, ref int depth)
    {
        if (!Primary(t, ref p, ref depth)) return false;
        while (p < t.Count && IsOperator(t[p], "AND")) { p++; if (!Primary(t, ref p, ref depth)) return false; }
        return true;
    }

    static bool Primary(List<string> t, ref int p, ref int depth)
    {
        if (p >= t.Count) return false;
        if (t[p] == "(")
        {
            if (++depth > 32) return false;
            p++;
            if (!Compound(t, ref p, ref depth) || p >= t.Count || t[p] != ")") return false;
            p++; depth--;
            return true;
        }
        if (!License(t[p])) return false;
        p++;
        if (p < t.Count && IsOperator(t[p], "WITH"))
        {
            p++;
            if (p >= t.Count || !IdString(t[p]) || IsAnyOperator(t[p])) return false;
            p++;
        }
        return true;
    }

    static bool License(string token)
    {
        if (IsAnyOperator(token) || token is "(" or ")") return false;
        if (token.StartsWith("DocumentRef-", StringComparison.Ordinal))
        {
            int colon = token.IndexOf(':');
            return colon > "DocumentRef-".Length && IdString(token["DocumentRef-".Length..colon])
                && token[(colon + 1)..].StartsWith("LicenseRef-", StringComparison.Ordinal) && IdString(token[(colon + 1 + "LicenseRef-".Length)..]);
        }
        if (token.StartsWith("LicenseRef-", StringComparison.Ordinal)) return IdString(token["LicenseRef-".Length..]);
        return IdString(token.EndsWith('+') ? token[..^1] : token);
    }

    static bool IdString(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');
}
