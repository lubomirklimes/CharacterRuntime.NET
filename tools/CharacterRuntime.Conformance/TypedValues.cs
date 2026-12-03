using System.Globalization;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance;

/// <summary>
/// Typed script values of the script suite (Conformance.md §12.3): <c>["Byte", n]</c>, <c>["Integer", n]</c>, <c>["Long", n]</c>,
/// <c>["Boolean", b]</c>, <c>["String", "…"]</c>, <c>["Single", "xxxxxxxx"]</c> and <c>["Double", "xxxxxxxxxxxxxxxx"]</c> (lowercase
/// hexadecimal of the IEEE bits, so the sign of zero is kept). A value in a fixture input that does not have this form is a fixture
/// error.
/// </summary>
public static class TypedValues
{
    /// <summary>The canonical form of a script value.</summary>
    public static List<object?> ToTyped(ScriptValue value) => value.Type switch
    {
        ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long => List(value.Type.ToString(), value.IntegerValue),
        ScriptScalarType.Boolean => List("Boolean", value.AsBoolean),
        ScriptScalarType.String => List("String", value.AsString),
        ScriptScalarType.Single => List("Single", BitConverter.SingleToUInt32Bits(value.AsSingle).ToString("x8", CultureInfo.InvariantCulture)),
        ScriptScalarType.Double => List("Double", BitConverter.DoubleToUInt64Bits(value.AsDouble).ToString("x16", CultureInfo.InvariantCulture)),
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>The script value of a typed fixture value.</summary>
    public static ScriptValue FromTyped(object? typed)
    {
        if (typed is not IReadOnlyList<object?> { Count: 2 } pair || pair[0] is not string type)
            throw Invalid("a typed value is a list [type, value]");
        object? v = pair[1];
        return type switch
        {
            "Byte" when v is long n && n is >= 0 and <= byte.MaxValue => ScriptValue.FromByte((byte)n),
            "Integer" when v is long n && n is >= short.MinValue and <= short.MaxValue => ScriptValue.FromInteger((short)n),
            "Long" when v is long n && n is >= int.MinValue and <= int.MaxValue => ScriptValue.FromLong((int)n),
            "Boolean" when v is bool b => ScriptValue.FromBoolean(b),
            "String" when v is string s => ScriptValue.FromString(s),
            "Single" when Bits(v, 8) is { } bits && float.IsFinite(BitConverter.UInt32BitsToSingle((uint)bits)) => ScriptValue.FromSingle(BitConverter.UInt32BitsToSingle((uint)bits)),
            "Double" when Bits(v, 16) is { } bits && double.IsFinite(BitConverter.UInt64BitsToDouble(bits)) => ScriptValue.FromDouble(BitConverter.UInt64BitsToDouble(bits)),
            _ => throw Invalid($"[\"{type}\", {Serialize(v)}] is not a typed value of CF §12.3"),
        };
    }

    /// <summary>Exactly <paramref name="digits"/> lowercase hexadecimal digits, or null.</summary>
    static ulong? Bits(object? value, int digits)
        => value is string s && s.Length == digits && s.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            ? ulong.Parse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) : null;

    static ConformanceException Invalid(string what) => new("fixture", "Invalid typed script value: " + what + ".");
}
