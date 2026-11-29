using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The canonical value model and serialization of conformance traces (conformance/specifications/Conformance.md §3). A value is null, a
/// boolean, an integer (<see cref="long"/>), a string, a list or an object (string keys). There are no floating-point numbers: every
/// quantity is an integer in a stated unit, so the serialization is identical in every language and culture.
/// </summary>
/// <remarks>Canonical form: UTF-8 without a byte-order mark, no insignificant whitespace, object members sorted by key in ordinal
/// (UTF-16 code unit) order, integers in decimal without a leading plus sign or leading zeros, strings with only the mandatory escapes
/// (<c>\"</c>, <c>\\</c>, and <c>\u00xx</c> in lowercase hexadecimal for U+0000–U+001F). Hash: SHA-256 of those bytes, lowercase
/// hexadecimal.</remarks>
public static class Canonical
{
    /// <summary>An object value from its members (later duplicates are an error).</summary>
    public static SortedDictionary<string, object?> Obj(params (string Key, object? Value)[] members)
    {
        var result = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in members) result.Add(key, value);
        return result;
    }
    /// <summary>A list value.</summary>
    public static List<object?> List(params object?[] items) => [.. items];
    public static List<object?> ListOf<T>(IEnumerable<T> items) => items.Select(i => (object?)i).ToList();

    /// <summary>The canonical rounding of a real quantity to an integer: ⌊x + 0.5⌋ (round half up). Not-finite values are refused,
    /// and so is a value half-way between two integers (within 10⁻³): its rounding would depend on the last bits of a floating-point
    /// computation, so fixtures must not contain one (the generator and every runner report it instead of rounding it).</summary>
    public static long Round(double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > 9.0e15) throw new ConformanceException("non-finite", "A trace quantity is not a finite number in the integer range.");
        double fraction = value - Math.Floor(value);
        if (Math.Abs(fraction - 0.5) < 1e-3) throw new ConformanceException("rounding-tie", "A trace quantity lies half-way between two integers; the fixture must avoid it.");
        return (long)Math.Floor(value + 0.5);
    }
    /// <summary>A real quantity in thousandths of its unit: ⌊x × 1000 + 0.5⌋. Every time (milliseconds → microseconds), position
    /// (logical units) and scale of a trace is written this way, so that fractional values need no floating-point text.</summary>
    public static long Milli(double value) => Round(value * 1000);

    /// <summary>The canonical serialization (see the remarks of <see cref="Canonical"/>).</summary>
    public static string Serialize(object? value) { var text = new StringBuilder(); Write(text, value, -1, 0); return text.ToString(); }
    /// <summary>A readable form for fixture files: the same member order and escapes, indented; a value whose canonical form is at most
    /// <paramref name="lineWidth"/> characters stays on one line. Parsing it gives the same value (and therefore the same hash).</summary>
    public static string Pretty(object? value, int lineWidth = 150) { var text = new StringBuilder(); Write(text, value, lineWidth, 0); text.Append('\n'); return text.ToString(); }
    /// <summary>SHA-256 of the canonical serialization, lowercase hexadecimal.</summary>
    public static string Hash(object? value) => Sha256(Encoding.UTF8.GetBytes(Serialize(value)));
    /// <summary>SHA-256 of bytes, lowercase hexadecimal.</summary>
    public static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    static void Write(StringBuilder text, object? value, int lineWidth, int depth)
    {
        switch (value)
        {
            case null: text.Append("null"); return;
            case bool b: text.Append(b ? "true" : "false"); return;
            case string s: WriteString(text, s); return;
            case long or int or short or byte or sbyte or ushort or uint:
                text.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); return;
            case IReadOnlyDictionary<string, object?> map: WriteObject(text, map, lineWidth, depth); return;
            case IEnumerable<object?> list: WriteList(text, list.ToList(), lineWidth, depth); return;
            default: throw new ConformanceException("value-type", $"A canonical value cannot be a {value.GetType().Name} (floating-point numbers are not allowed).");
        }
    }
    static bool Inline(object? value, int lineWidth) => lineWidth < 0 || value is null or bool or string or long or int || Serialize(value).Length <= lineWidth;
    static void WriteObject(StringBuilder text, IReadOnlyDictionary<string, object?> map, int lineWidth, int depth)
    {
        var keys = map.Keys.Order(StringComparer.Ordinal).ToArray();
        bool inline = Inline(map, lineWidth);
        text.Append('{');
        for (int i = 0; i < keys.Length; i++)
        {
            if (i > 0) text.Append(',');
            if (!inline) text.Append('\n').Append(' ', (depth + 1) * 1); else if (i > 0 && lineWidth >= 0) text.Append(' ');
            WriteString(text, keys[i]); text.Append(':'); if (lineWidth >= 0) text.Append(' ');
            Write(text, map[keys[i]], inline && lineWidth >= 0 ? int.MaxValue : lineWidth, depth + 1);
        }
        if (!inline && keys.Length > 0) text.Append('\n').Append(' ', depth);
        text.Append('}');
    }
    static void WriteList(StringBuilder text, List<object?> list, int lineWidth, int depth)
    {
        bool inline = Inline(list, lineWidth);
        text.Append('[');
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0) text.Append(',');
            if (!inline) text.Append('\n').Append(' ', (depth + 1) * 1); else if (i > 0 && lineWidth >= 0) text.Append(' ');
            Write(text, list[i], inline && lineWidth >= 0 ? int.MaxValue : lineWidth, depth + 1);
        }
        if (!inline && list.Count > 0) text.Append('\n').Append(' ', depth);
        text.Append(']');
    }
    static void WriteString(StringBuilder text, string value)
    {
        text.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsSurrogate(c))
            {
                if (!char.IsHighSurrogate(c) || i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                    throw new ConformanceException("value-string", "A canonical string cannot contain an unpaired surrogate.");
                text.Append(c).Append(value[++i]); continue;
            }
            if (c == '"') text.Append("\\\"");
            else if (c == '\\') text.Append("\\\\");
            else if (c < 0x20) text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else text.Append(c);
        }
        text.Append('"');
    }

    /// <summary>Parses JSON text into the value model. A number that is not an integer is refused.</summary>
    public static object? Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
        return FromElement(document.RootElement);
    }
    public static object? Parse(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) utf8 = utf8[3..];
        return Parse(Encoding.UTF8.GetString(utf8));
    }
    static object? FromElement(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.TryGetInt64(out long n) && !e.GetRawText().Contains('.') && !e.GetRawText().Contains('e') && !e.GetRawText().Contains('E')
            ? n : throw new ConformanceException("value-type", "Numbers in conformance files are integers."),
        JsonValueKind.Array => e.EnumerateArray().Select(FromElement).ToList(),
        JsonValueKind.Object => ToObject(e),
        _ => throw new ConformanceException("value-type", "Unsupported JSON value."),
    };
    static SortedDictionary<string, object?> ToObject(JsonElement e)
    {
        var map = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var member in e.EnumerateObject())
            if (!map.TryAdd(member.Name, FromElement(member.Value))) throw new ConformanceException("value-type", "Duplicate object member: " + member.Name);
        return map;
    }

    /// <summary>The path of the first difference between two values (for reports), or null when they are equal.</summary>
    public static string? FirstDifference(object? expected, object? actual, string path = "$")
    {
        if (expected is IReadOnlyDictionary<string, object?> a && actual is IReadOnlyDictionary<string, object?> b)
        {
            foreach (string key in a.Keys.Union(b.Keys).Order(StringComparer.Ordinal))
            {
                if (!a.ContainsKey(key)) return $"{path}.{key}: unexpected member {Short(b[key])}";
                if (!b.ContainsKey(key)) return $"{path}.{key}: missing member (expected {Short(a[key])})";
                if (FirstDifference(a[key], b[key], path + "." + key) is { } d) return d;
            }
            return null;
        }
        if (expected is IEnumerable<object?> la && expected is not string && actual is IEnumerable<object?> lb && actual is not string)
        {
            var x = la.ToList(); var y = lb.ToList();
            for (int i = 0; i < Math.Min(x.Count, y.Count); i++)
                if (FirstDifference(x[i], y[i], $"{path}[{i}]") is { } d) return d;
            return x.Count == y.Count ? null : x.Count > y.Count ? $"{path}[{y.Count}]: missing item (expected {Short(x[y.Count])}); {x.Count} expected, {y.Count} actual"
                : $"{path}[{x.Count}]: unexpected item {Short(y[x.Count])}; {x.Count} expected, {y.Count} actual";
        }
        return Serialize(expected) == Serialize(actual) ? null : $"{path}: expected {Short(expected)}, actual {Short(actual)}";
    }
    static string Short(object? value) { string s = Serialize(value); return s.Length <= 200 ? s : s[..200] + "…"; }
}

/// <summary>A problem of the conformance infrastructure itself (a malformed fixture, an input that does not match its hash): never an
/// expected fixture outcome.</summary>
public sealed class ConformanceException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
