using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;

namespace CharacterRuntime.Pack;

/// <summary>A JSON value of the manifest profile (CharacterPack.md §5.1; the value model of Conformance.md §3.1): null, a boolean, an
/// integer, a string, a list or an object with unique keys in document order.</summary>
internal abstract class JValue
{
    public abstract JsonKind Kind { get; }
    public string KindName => Kind switch
    {
        JsonKind.Null => "null", JsonKind.Boolean => "a boolean", JsonKind.Integer => "an integer", JsonKind.String => "a string",
        JsonKind.Array => "an array", _ => "an object",
    };
}
internal enum JsonKind { Null, Boolean, Integer, String, Array, Object }
internal sealed class JNull : JValue { public static readonly JNull Instance = new(); public override JsonKind Kind => JsonKind.Null; }
internal sealed class JBoolean(bool value) : JValue { public bool Value { get; } = value; public override JsonKind Kind => JsonKind.Boolean; }
internal sealed class JInteger(long value) : JValue { public long Value { get; } = value; public override JsonKind Kind => JsonKind.Integer; }
internal sealed class JString(string value) : JValue { public string Value { get; } = value; public override JsonKind Kind => JsonKind.String; }
internal sealed class JArray(List<JValue> items) : JValue { public IReadOnlyList<JValue> Items { get; } = items; public override JsonKind Kind => JsonKind.Array; }
internal sealed class JObject(List<KeyValuePair<string, JValue>> members) : JValue
{
    readonly Dictionary<string, JValue> lookup = members.ToDictionary(m => m.Key, m => m.Value, StringComparer.Ordinal);
    /// <summary>Members in document order.</summary>
    public IReadOnlyList<KeyValuePair<string, JValue>> Members { get; } = members;
    public JValue? this[string key] => lookup.GetValueOrDefault(key);
    public override JsonKind Kind => JsonKind.Object;
}

/// <summary>Thrown by <see cref="StrictJson.Parse"/> (becomes <c>manifest-syntax</c>).</summary>
internal sealed class JsonSyntaxException(string message) : Exception(message);

/// <summary>The manifest's JSON reader (CharacterPack.md §5.1): RFC 8259 over strictly valid UTF-8 without a byte-order mark; nesting
/// depth at most <c>maxDepth</c> (an object or array at the top is depth 1); duplicate keys refused; numbers are integers in the 64-bit
/// signed range without fraction or exponent; <c>\u</c> escapes must form Unicode scalar values (no unpaired surrogate).</summary>
internal sealed class StrictJson
{
    readonly byte[] text;
    readonly int maxDepth;
    int pos;
    StrictJson(byte[] text, int maxDepth) { this.text = text; this.maxDepth = maxDepth; }

    public static JValue Parse(byte[] utf8, int maxDepth)
    {
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) throw new JsonSyntaxException("The manifest starts with a byte-order mark.");
        if (!Utf8.IsValid(utf8)) throw new JsonSyntaxException("The manifest is not valid UTF-8.");
        var parser = new StrictJson(utf8, maxDepth);
        parser.SkipWhitespace();
        var value = parser.ReadValue(0);
        parser.SkipWhitespace();
        if (parser.pos != utf8.Length) throw parser.Error("Unexpected data after the JSON value");
        return value;
    }

    JsonSyntaxException Error(string message) => new($"{message} at byte {pos.ToString(CultureInfo.InvariantCulture)}.");
    void SkipWhitespace() { while (pos < text.Length && text[pos] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r') pos++; }
    byte Peek() => pos < text.Length ? text[pos] : throw Error("Unexpected end of the JSON text");

    JValue ReadValue(int depth)
    {
        switch (Peek())
        {
            case (byte)'{': return ReadObject(depth + 1);
            case (byte)'[': return ReadArray(depth + 1);
            case (byte)'"': return new JString(ReadString());
            case (byte)'t': Literal("true"u8); return new JBoolean(true);
            case (byte)'f': Literal("false"u8); return new JBoolean(false);
            case (byte)'n': Literal("null"u8); return JNull.Instance;
            case (byte)'-' or (>= (byte)'0' and <= (byte)'9'): return ReadInteger();
            default: throw Error("Unexpected character");
        }
    }

    void Literal(ReadOnlySpan<byte> word)
    {
        if (!text.AsSpan(pos).StartsWith(word)) throw Error("Invalid literal");
        pos += word.Length;
    }

    JObject ReadObject(int depth)
    {
        if (depth > maxDepth) throw Error($"Nesting deeper than {maxDepth.ToString(CultureInfo.InvariantCulture)}");
        pos++;
        var members = new List<KeyValuePair<string, JValue>>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        SkipWhitespace();
        if (Peek() == '}') { pos++; return new JObject(members); }
        while (true)
        {
            SkipWhitespace();
            if (Peek() != '"') throw Error("Expected a member name");
            int keyAt = pos;
            string key = ReadString();
            if (!keys.Add(key)) { pos = keyAt; throw Error($"Duplicate key \"{key}\""); }
            SkipWhitespace();
            if (Peek() != ':') throw Error("Expected ':'");
            pos++;
            SkipWhitespace();
            members.Add(new(key, ReadValue(depth)));
            SkipWhitespace();
            byte c = Peek(); pos++;
            if (c == '}') return new JObject(members);
            if (c != ',') { pos--; throw Error("Expected ',' or '}'"); }
        }
    }

    JArray ReadArray(int depth)
    {
        if (depth > maxDepth) throw Error($"Nesting deeper than {maxDepth.ToString(CultureInfo.InvariantCulture)}");
        pos++;
        var items = new List<JValue>();
        SkipWhitespace();
        if (Peek() == ']') { pos++; return new JArray(items); }
        while (true)
        {
            SkipWhitespace();
            items.Add(ReadValue(depth));
            SkipWhitespace();
            byte c = Peek(); pos++;
            if (c == ']') return new JArray(items);
            if (c != ',') { pos--; throw Error("Expected ',' or ']'"); }
        }
    }

    JInteger ReadInteger()
    {
        int start = pos;
        if (text[pos] == '-') pos++;
        if (pos >= text.Length || text[pos] is < (byte)'0' or > (byte)'9') throw Error("Invalid number");
        if (text[pos] == '0') pos++;
        else while (pos < text.Length && text[pos] is >= (byte)'0' and <= (byte)'9') pos++;
        if (pos < text.Length && text[pos] is (byte)'.' or (byte)'e' or (byte)'E') throw Error("A number has a fraction or exponent (manifest numbers are integers)");
        if (pos < text.Length && text[pos] is >= (byte)'0' and <= (byte)'9') throw Error("A number has a leading zero");
        if (!long.TryParse(text.AsSpan(start, pos - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
            throw Error("An integer is outside the 64-bit signed range");
        return new JInteger(value);
    }

    string ReadString()
    {
        pos++;
        var result = new StringBuilder();
        while (true)
        {
            byte c = Peek();
            if (c == '"') { pos++; return result.ToString(); }
            if (c < 0x20) throw Error("A control character inside a string");
            if (c != '\\')
            {
                int start = pos;
                while (pos < text.Length && text[pos] != '"' && text[pos] != '\\' && text[pos] >= 0x20) pos++;
                result.Append(Encoding.UTF8.GetString(text, start, pos - start));
                continue;
            }
            pos++;
            byte e = Peek(); pos++;
            switch (e)
            {
                case (byte)'"': result.Append('"'); break;
                case (byte)'\\': result.Append('\\'); break;
                case (byte)'/': result.Append('/'); break;
                case (byte)'b': result.Append('\b'); break;
                case (byte)'f': result.Append('\f'); break;
                case (byte)'n': result.Append('\n'); break;
                case (byte)'r': result.Append('\r'); break;
                case (byte)'t': result.Append('\t'); break;
                case (byte)'u':
                    char unit = ReadHex4();
                    if (char.IsHighSurrogate(unit))
                    {
                        if (!text.AsSpan(pos).StartsWith("\\u"u8)) throw Error("An unpaired surrogate escape");
                        pos += 2;
                        char low = ReadHex4();
                        if (!char.IsLowSurrogate(low)) throw Error("An unpaired surrogate escape");
                        result.Append(unit).Append(low);
                    }
                    else if (char.IsLowSurrogate(unit)) throw Error("An unpaired surrogate escape");
                    else result.Append(unit);
                    break;
                default: pos--; throw Error("Invalid escape");
            }
        }
    }

    char ReadHex4()
    {
        if (pos + 4 > text.Length) throw Error("Truncated \\u escape");
        int value = 0;
        for (int i = 0; i < 4; i++)
        {
            int d = HexDigit(text[pos + i]);
            if (d < 0) throw Error("Invalid \\u escape");
            value = value * 16 + d;
        }
        pos += 4;
        return (char)value;
    }

    static int HexDigit(byte c) => c switch
    {
        >= (byte)'0' and <= (byte)'9' => c - '0', >= (byte)'a' and <= (byte)'f' => c - 'a' + 10, >= (byte)'A' and <= (byte)'F' => c - 'A' + 10, _ => -1,
    };
}

/// <summary>The content check of <c>application/json</c> resources (CharacterPack.md §8): valid UTF-8 and the RFC 8259 grammar, nothing
/// more (any number form, duplicate keys and surrogate escapes are grammatical; no byte-order mark, which RFC 8259 §8.1 forbids writers to
/// add). Iterative, so any nesting depth is checked in bounded stack space.</summary>
internal static class Rfc8259
{
    public static bool IsValid(ReadOnlySpan<byte> s)
    {
        if (s.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) || !Utf8.IsValid(s)) return false;
        var stack = new List<bool>(); // true = object
        int p = 0;
        Ws(s, ref p);
        // State machine: expect a value, then after each value either ',' (then a value or member) or a closing bracket.
        while (true)
        {
            if (!Value(s, ref p, stack, out bool opened)) return false;
            if (opened)
            {
                Ws(s, ref p);
                bool obj = stack[^1];
                if (p < s.Length && s[p] == (obj ? (byte)'}' : (byte)']')) { p++; stack.RemoveAt(stack.Count - 1); }
                else
                {
                    if (obj && !Key(s, ref p)) return false;
                    continue;
                }
            }
            // After a complete value: close containers or continue with ','.
            while (true)
            {
                Ws(s, ref p);
                if (stack.Count == 0) return p == s.Length;
                if (p >= s.Length) return false;
                bool obj = stack[^1];
                if (s[p] == ',') { p++; if (obj && !Key(s, ref p)) return false; break; }
                if (s[p] == (obj ? (byte)'}' : (byte)']')) { p++; stack.RemoveAt(stack.Count - 1); continue; }
                return false;
            }
        }
    }

    static void Ws(ReadOnlySpan<byte> s, ref int p) { while (p < s.Length && s[p] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r') p++; }

    static bool Key(ReadOnlySpan<byte> s, ref int p)
    {
        Ws(s, ref p);
        if (p >= s.Length || s[p] != '"' || !String(s, ref p)) return false;
        Ws(s, ref p);
        if (p >= s.Length || s[p] != ':') return false;
        p++;
        return true;
    }

    /// <summary>Reads one scalar value, or the opening bracket of a container (pushed; <paramref name="opened"/>).</summary>
    static bool Value(ReadOnlySpan<byte> s, ref int p, List<bool> stack, out bool opened)
    {
        opened = false;
        Ws(s, ref p);
        if (p >= s.Length) return false;
        switch (s[p])
        {
            case (byte)'{': p++; stack.Add(true); opened = true; return true;
            case (byte)'[': p++; stack.Add(false); opened = true; return true;
            case (byte)'"': return String(s, ref p);
            case (byte)'t': return Word(s, ref p, "true"u8);
            case (byte)'f': return Word(s, ref p, "false"u8);
            case (byte)'n': return Word(s, ref p, "null"u8);
            default: return Number(s, ref p);
        }
    }

    static bool Word(ReadOnlySpan<byte> s, ref int p, ReadOnlySpan<byte> word)
    {
        if (!s[p..].StartsWith(word)) return false;
        p += word.Length;
        return true;
    }

    static bool Digits(ReadOnlySpan<byte> s, ref int p)
    {
        int start = p;
        while (p < s.Length && s[p] is >= (byte)'0' and <= (byte)'9') p++;
        return p > start;
    }

    static bool Number(ReadOnlySpan<byte> s, ref int p)
    {
        if (p < s.Length && s[p] == '-') p++;
        if (p >= s.Length) return false;
        if (s[p] == '0') p++;
        else if (s[p] is >= (byte)'1' and <= (byte)'9') Digits(s, ref p);
        else return false;
        if (p < s.Length && s[p] == '.') { p++; if (!Digits(s, ref p)) return false; }
        if (p < s.Length && s[p] is (byte)'e' or (byte)'E')
        {
            p++;
            if (p < s.Length && s[p] is (byte)'+' or (byte)'-') p++;
            if (!Digits(s, ref p)) return false;
        }
        return true;
    }

    static bool String(ReadOnlySpan<byte> s, ref int p)
    {
        p++;
        while (p < s.Length)
        {
            byte c = s[p++];
            if (c == '"') return true;
            if (c < 0x20) return false;
            if (c != '\\') continue;
            if (p >= s.Length) return false;
            byte e = s[p++];
            if (e is (byte)'"' or (byte)'\\' or (byte)'/' or (byte)'b' or (byte)'f' or (byte)'n' or (byte)'r' or (byte)'t') continue;
            if (e != 'u' || p + 4 > s.Length) return false;
            for (int i = 0; i < 4; i++) if (!Uri.IsHexDigit((char)s[p + i])) return false;
            p += 4;
        }
        return false;
    }
}

/// <summary>The canonical serialization of Conformance.md §3.2 (UTF-8, no whitespace, members sorted by ordinal UTF-16 key order,
/// integers in plain decimal, only the mandatory string escapes with <c>\u00xx</c> in lowercase) and the package digest of
/// CharacterPack.md §11.2.</summary>
internal static class CanonicalJson
{
    public static byte[] Serialize(JValue value)
    {
        var text = new StringBuilder();
        Write(text, value);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>SHA-256 of the canonical serialization, 64 lowercase hexadecimal digits.</summary>
    public static string Digest(JValue value) => Convert.ToHexStringLower(SHA256.HashData(Serialize(value)));

    static void Write(StringBuilder text, JValue value)
    {
        switch (value)
        {
            case JNull: text.Append("null"); break;
            case JBoolean b: text.Append(b.Value ? "true" : "false"); break;
            case JInteger i: text.Append(i.Value.ToString(CultureInfo.InvariantCulture)); break;
            case JString s: WriteString(text, s.Value); break;
            case JArray a:
                text.Append('[');
                for (int k = 0; k < a.Items.Count; k++) { if (k > 0) text.Append(','); Write(text, a.Items[k]); }
                text.Append(']');
                break;
            case JObject o:
                text.Append('{');
                bool first = true;
                foreach (var member in o.Members.OrderBy(m => m.Key, StringComparer.Ordinal))
                {
                    if (!first) text.Append(',');
                    first = false;
                    WriteString(text, member.Key);
                    text.Append(':');
                    Write(text, member.Value);
                }
                text.Append('}');
                break;
        }
    }

    static void WriteString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char c in value)
        {
            if (c == '"') text.Append("\\\"");
            else if (c == '\\') text.Append("\\\\");
            else if (c < 0x20) text.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
            else text.Append(c);
        }
        text.Append('"');
    }
}
