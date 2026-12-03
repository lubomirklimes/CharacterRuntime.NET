using System.Globalization;

namespace CharacterRuntime.Script;

/// <summary>The scalar types of CharacterScript (CharacterScript.md §6.1), in numeric rank order for the numeric ones.</summary>
public enum ScriptScalarType : byte { Byte, Integer, Long, Single, Double, Boolean, String }

/// <summary>
/// One scalar value with its language-level type (CharacterScript.md §6.1). Immutable. Byte, Integer and Long keep their exact
/// integer; Single keeps its binary32 value (stored exactly), Double its binary64 value; neither is ever NaN or infinite. Strings are
/// sequences of Unicode scalar values (well-formed UTF-16 in .NET: no unpaired surrogates) of at most 65,536 scalars.
/// Arithmetic, conversion and formatting are in <see cref="ScriptOperators"/>, <see cref="ScriptConversions"/> and
/// <see cref="ScriptFormatting"/>: this type never converts implicitly.
/// </summary>
public readonly struct ScriptValue : IEquatable<ScriptValue>
{
    readonly long integer;   // Byte, Integer, Long; Boolean as 0 / 1
    readonly double real;    // Single (a binary32 value widened exactly), Double
    readonly string? text;   // String

    ScriptValue(ScriptScalarType type, long integer, double real, string? text)
    { Type = type; this.integer = integer; this.real = real; this.text = text; }

    public ScriptScalarType Type { get; }

    public static ScriptValue FromByte(byte value) => new(ScriptScalarType.Byte, value, 0, null);
    public static ScriptValue FromInteger(short value) => new(ScriptScalarType.Integer, value, 0, null);
    public static ScriptValue FromLong(int value) => new(ScriptScalarType.Long, value, 0, null);
    /// <summary>A Single; NaN and infinities are rejected (they are never script values).</summary>
    public static ScriptValue FromSingle(float value) => float.IsFinite(value) ? new(ScriptScalarType.Single, 0, value, null) : throw new ArgumentOutOfRangeException(nameof(value), "Single values are finite.");
    /// <summary>A Double; NaN and infinities are rejected (they are never script values).</summary>
    public static ScriptValue FromDouble(double value) => double.IsFinite(value) ? new(ScriptScalarType.Double, 0, value, null) : throw new ArgumentOutOfRangeException(nameof(value), "Double values are finite.");
    public static ScriptValue FromBoolean(bool value) => new(ScriptScalarType.Boolean, value ? 1 : 0, 0, null);
    /// <summary>A String. The text must be well-formed UTF-16 (no unpaired surrogate); the length limit is checked by the interpreter (error 14).</summary>
    public static ScriptValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) { i++; continue; }
            if (char.IsSurrogate(c)) throw new ArgumentException("Strings are sequences of Unicode scalar values (no unpaired surrogates).", nameof(value));
        }
        return new(ScriptScalarType.String, 0, 0, value);
    }
    /// <summary>The default value of a scalar type (§5.1): 0, False or "".</summary>
    public static ScriptValue Default(ScriptScalarType type) => type switch
    {
        ScriptScalarType.Byte => FromByte(0), ScriptScalarType.Integer => FromInteger(0), ScriptScalarType.Long => FromLong(0),
        ScriptScalarType.Single => FromSingle(0), ScriptScalarType.Double => FromDouble(0), ScriptScalarType.Boolean => FromBoolean(false),
        ScriptScalarType.String => new(ScriptScalarType.String, 0, 0, ""), _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public bool IsNumeric => Type <= ScriptScalarType.Double;
    public bool IsInteger => Type <= ScriptScalarType.Long;

    public byte AsByte => Type == ScriptScalarType.Byte ? (byte)integer : throw Wrong(ScriptScalarType.Byte);
    public short AsInteger => Type == ScriptScalarType.Integer ? (short)integer : throw Wrong(ScriptScalarType.Integer);
    public int AsLong => Type == ScriptScalarType.Long ? (int)integer : throw Wrong(ScriptScalarType.Long);
    public float AsSingle => Type == ScriptScalarType.Single ? (float)real : throw Wrong(ScriptScalarType.Single);
    public double AsDouble => Type == ScriptScalarType.Double ? real : throw Wrong(ScriptScalarType.Double);
    public bool AsBoolean => Type == ScriptScalarType.Boolean ? integer != 0 : throw Wrong(ScriptScalarType.Boolean);
    public string AsString => Type == ScriptScalarType.String ? text! : throw Wrong(ScriptScalarType.String);

    /// <summary>The exact integer of a Byte, Integer or Long value.</summary>
    public long IntegerValue => IsInteger ? integer : throw new InvalidOperationException($"A {Type} value has no integer representation.");
    /// <summary>The exact value of any numeric value as a Double (every Byte, Integer, Long and Single converts exactly, §6.5).</summary>
    public double NumericValue => Type switch
    {
        ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long => integer,
        ScriptScalarType.Single or ScriptScalarType.Double => real,
        _ => throw new InvalidOperationException($"A {Type} value is not numeric."),
    };

    InvalidOperationException Wrong(ScriptScalarType expected) => new($"The value is {Type}, not {expected}.");

    /// <summary>Identity of type and bits (Single and Double compare their bit patterns, so −0 differs from 0 here). This is not the
    /// language's <c>=</c>, which is in <see cref="ScriptOperators"/>.</summary>
    public bool Equals(ScriptValue other) => Type == other.Type && Type switch
    {
        ScriptScalarType.Single => BitConverter.SingleToInt32Bits((float)real) == BitConverter.SingleToInt32Bits((float)other.real),
        ScriptScalarType.Double => BitConverter.DoubleToInt64Bits(real) == BitConverter.DoubleToInt64Bits(other.real),
        ScriptScalarType.String => string.Equals(text, other.text, StringComparison.Ordinal),
        _ => integer == other.integer,
    };
    public override bool Equals(object? obj) => obj is ScriptValue v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(Type, integer, BitConverter.DoubleToInt64Bits(real), text);
    public static bool operator ==(ScriptValue a, ScriptValue b) => a.Equals(b);
    public static bool operator !=(ScriptValue a, ScriptValue b) => !a.Equals(b);

    /// <summary>A diagnostic rendering (type and value, invariant culture; Single and Double as round-trip text). Not the language's
    /// <c>CStr</c>.</summary>
    public override string ToString() => Type switch
    {
        ScriptScalarType.String => $"String \"{text}\"",
        ScriptScalarType.Boolean => integer != 0 ? "Boolean True" : "Boolean False",
        ScriptScalarType.Single => "Single " + ((float)real).ToString("R", CultureInfo.InvariantCulture),
        ScriptScalarType.Double => "Double " + real.ToString("R", CultureInfo.InvariantCulture),
        _ => $"{Type} {integer.ToString(CultureInfo.InvariantCulture)}",
    };
}
