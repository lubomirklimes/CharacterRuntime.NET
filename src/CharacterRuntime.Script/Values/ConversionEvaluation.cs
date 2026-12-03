using System.Globalization;

namespace CharacterRuntime.Script.Values;

/// <summary>The evaluation of <see cref="ScriptConversions"/> and <see cref="ScriptFormatting.ToText"/> (CharacterScript.md §6.2,
/// §11.2, §11.3).</summary>
internal static class ConversionEvaluation
{
    static ScriptErrorException Error(int number) => new(number);

    /// <summary>§6.2 numeric conversion of a numeric value.</summary>
    public static ScriptValue ToNumeric(ScriptValue value, ScriptScalarType target)
    {
        if (!value.IsNumeric) throw new ArgumentException("Numeric conversion of a non-numeric value.", nameof(value));
        switch (target)
        {
            case ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long:
                if (value.IsInteger) return OperatorEvaluation.IntegerResult(target, value.IntegerValue);
                return OperatorEvaluation.IntegerResult(target, RoundToInteger(value.NumericValue));
            case ScriptScalarType.Single:
                return value.Type switch
                {
                    ScriptScalarType.Single => value,
                    ScriptScalarType.Double => FromDouble(value.AsDouble),
                    _ => ScriptValue.FromSingle((float)value.IntegerValue),      // correctly rounded (a Long may round, never overflows)
                };
            case ScriptScalarType.Double:
                return value.Type == ScriptScalarType.Double ? value : ScriptValue.FromDouble(value.NumericValue);   // exact
            default:
                throw new ArgumentException("Not a numeric type.", nameof(target));
        }
    }

    /// <summary>Banker's rounding of a Single or Double to an integer, clamped far outside every integer range (the caller's range
    /// check then raises error 6).</summary>
    static long RoundToInteger(double x)
    {
        double r = Math.Round(x, MidpointRounding.ToEven);           // IEEE roundToIntegralTiesToEven: exact
        if (r > 4294967296.0) return long.MaxValue;
        if (r < -4294967296.0) return long.MinValue;
        return (long)r;
    }

    /// <summary>The Single nearest to a Double; error 6 when it rounds beyond the largest finite Single; underflow is silent.</summary>
    public static ScriptValue FromDouble(double x)
    {
        float f = (float)x;                                           // IEEE conversion: round to nearest, ties to even
        return float.IsFinite(f) ? ScriptValue.FromSingle(f) : throw Error(ScriptErrors.Overflow);
    }

    /// <summary>§11.2 <c>CByte CInt CLng CSng CDbl CBool CStr</c> from any scalar.</summary>
    public static ScriptValue Explicit(ScriptValue value, ScriptScalarType target)
    {
        if (target == ScriptScalarType.String) return value.Type == ScriptScalarType.String ? value : ScriptValue.FromString(ToText(value));
        if (target == ScriptScalarType.Boolean)
        {
            return value.Type switch
            {
                ScriptScalarType.Boolean => value,
                ScriptScalarType.String => ScriptValue.FromBoolean(StringToBoolean(value.AsString)),
                _ => ScriptValue.FromBoolean(value.NumericValue != 0),
            };
        }
        return value.Type switch
        {
            ScriptScalarType.Boolean => ToNumeric(ScriptValue.FromInteger((short)(value.AsBoolean ? -1 : 0)), target),
            ScriptScalarType.String => ToNumeric(ScriptValue.FromDouble(ParseNumberString(value.AsString)), target),
            _ => ToNumeric(value, target),
        };
    }

    /// <summary>A number string's Double value; error 13 when the text is not a number string, error 6 when its value is outside the
    /// Double range (or an octal value does not fit 32 bits).</summary>
    public static double ParseNumberString(string text)
    {
        if (!NumberText.TryParseNumberString(text, out double v)) throw Error(ScriptErrors.TypeMismatch);
        return double.IsFinite(v) ? v : throw Error(ScriptErrors.Overflow);
    }

    /// <summary>§11.2 <c>CBool</c> of a String: "True"/"False" ignoring ASCII case, or a number string (≠ 0); blanks around the text
    /// are ignored as for number strings; error 13 otherwise. The match folds A–Z only (<see cref="System.Text.Ascii"/>): never
    /// Unicode or culture case folding, so no non-ASCII text ("fal\u017Fe", fullwidth or Cyrillic letters) matches, whatever the
    /// globalization mode.</summary>
    static bool StringToBoolean(string text)
    {
        var s = text.AsSpan().Trim(" \t");
        if (System.Text.Ascii.EqualsIgnoreCase(s, "True")) return true;
        if (System.Text.Ascii.EqualsIgnoreCase(s, "False")) return false;
        return ParseNumberString(text) != 0;
    }

    /// <summary>§11.2 <c>Val</c>.</summary>
    public static ScriptValue Val(string text)
    {
        double v = NumberText.Val(text);
        return double.IsFinite(v) ? ScriptValue.FromDouble(v) : throw Error(ScriptErrors.Overflow);
    }

    /// <summary><c>CStr</c> (§11.2, §11.3).</summary>
    public static string ToText(ScriptValue value) => value.Type switch
    {
        ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long => value.IntegerValue.ToString(CultureInfo.InvariantCulture),
        ScriptScalarType.Single => NumberText.FormatSingle(value.AsSingle),
        ScriptScalarType.Double => NumberText.FormatDouble(value.AsDouble),
        ScriptScalarType.Boolean => value.AsBoolean ? "True" : "False",
        ScriptScalarType.String => value.AsString,
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
}
