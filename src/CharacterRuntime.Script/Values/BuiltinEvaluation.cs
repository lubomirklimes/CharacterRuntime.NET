using System.Globalization;
using System.Numerics;
using System.Text;

namespace CharacterRuntime.Script.Values;

/// <summary>The evaluation of the pure built-in functions (CharacterScript.md §11.1–§11.4). Arguments arrive with the parameter types
/// documented on <see cref="BuiltinFunction"/>; a violation is an internal error (<see cref="ArgumentException"/>).</summary>
internal static class BuiltinEvaluation
{
    /// <summary>The trigonometric argument limit of §11.4 (decision D-14).</summary>
    public const double TrigonometricLimit = 500000.0;

    static ScriptErrorException Error(int number) => new(number);
    static ScriptErrorException InvalidCall => new(ScriptErrors.InvalidProcedureCall);

    public static ScriptValue Evaluate(BuiltinFunction function, ReadOnlySpan<ScriptValue> a)
    {
        switch (function)
        {
            // §11.1 Strings
            case BuiltinFunction.Len: Count(a, 1); return Long(ScalarText.Length(a[0].AsString));
            case BuiltinFunction.Left: Count(a, 2); return Text(Left(a[0].AsString, a[1].AsLong));
            case BuiltinFunction.Right: Count(a, 2); return Text(Right(a[0].AsString, a[1].AsLong));
            case BuiltinFunction.Mid:
                if (a.Length is not (2 or 3)) throw new ArgumentException("Mid takes 2 or 3 arguments.");
                return Text(Mid(a[0].AsString, a[1].AsLong, a.Length == 3 ? a[2].AsLong : null));
            case BuiltinFunction.InStr: Count(a, 3); return Long(InStr(a[0].AsLong, a[1].AsString, a[2].AsString));
            case BuiltinFunction.InStrRev: Count(a, 3); return Long(InStrRev(a[0].AsString, a[1].AsString, a[2].AsLong));
            case BuiltinFunction.UCase: Count(a, 1); return Text(MapCase(a[0].AsString, upper: true));
            case BuiltinFunction.LCase: Count(a, 1); return Text(MapCase(a[0].AsString, upper: false));
            case BuiltinFunction.Trim: Count(a, 1); return Text(a[0].AsString.Trim(' '));
            case BuiltinFunction.LTrim: Count(a, 1); return Text(a[0].AsString.TrimStart(' '));
            case BuiltinFunction.RTrim: Count(a, 1); return Text(a[0].AsString.TrimEnd(' '));
            case BuiltinFunction.Space: Count(a, 1); return Text(Repeat(a[0].AsLong, " "));
            case BuiltinFunction.StringOfString:
            {
                Count(a, 2);
                int n = a[0].AsLong;
                string c = a[1].AsString;
                if (n < 0 || c.Length == 0) throw InvalidCall;
                return Text(Repeat(n, c.Substring(0, char.IsHighSurrogate(c[0]) ? 2 : 1)));
            }
            case BuiltinFunction.StringOfCode:
            {
                Count(a, 2);
                int n = a[0].AsLong;
                if (n < 0) throw InvalidCall;
                return Text(Repeat(n, Chr(a[1].AsLong)));
            }
            case BuiltinFunction.Replace: Count(a, 5); return Text(Replace(a[0].AsString, a[1].AsString, a[2].AsString, a[3].AsLong, a[4].AsLong));
            case BuiltinFunction.Asc:
            {
                Count(a, 1);
                string s = a[0].AsString;
                if (s.Length == 0) throw InvalidCall;
                return Long(char.IsHighSurrogate(s[0]) ? char.ConvertToUtf32(s[0], s[1]) : s[0]);
            }
            case BuiltinFunction.Chr: Count(a, 1); return Text(Chr(a[0].AsLong));

            // §11.2 Conversion and parsing
            case BuiltinFunction.Str:
            {
                Count(a, 1);
                if (!a[0].IsNumeric) throw new ArgumentException("Str takes a numeric argument.");
                string text = ConversionEvaluation.ToText(a[0]);
                return Text(a[0].NumericValue >= 0 ? " " + text : text);
            }
            case BuiltinFunction.Val: Count(a, 1); return ConversionEvaluation.Val(a[0].AsString);
            case BuiltinFunction.Hex: Count(a, 1); return Text(((uint)a[0].AsLong).ToString("X", CultureInfo.InvariantCulture));
            case BuiltinFunction.Oct: Count(a, 1); return Text(Octal((uint)a[0].AsLong));

            // §11.4 Mathematics
            case BuiltinFunction.Abs: Count(a, 1); return Abs(a[0]);
            case BuiltinFunction.Sgn:
            {
                Count(a, 1);
                double v = Numeric(a[0]);
                return ScriptValue.FromInteger((short)(v > 0 ? 1 : v < 0 ? -1 : 0));
            }
            case BuiltinFunction.Int: Count(a, 1); return Integral(a[0], floor: true);
            case BuiltinFunction.Fix: Count(a, 1); return Integral(a[0], floor: false);
            case BuiltinFunction.Round: Count(a, 2); return Round(a[0], a[1].AsLong);
            case BuiltinFunction.Sqr:
            {
                Count(a, 1);
                double x = a[0].AsDouble;
                if (x < 0) throw InvalidCall;
                return ScriptValue.FromDouble(Math.Sqrt(x));                       // IEEE 754 square root, correctly rounded
            }
            case BuiltinFunction.Sin: Count(a, 1); return ScriptValue.FromDouble(FdlibmPort.Sin(TrigonometricArgument(a[0])));
            case BuiltinFunction.Cos: Count(a, 1); return ScriptValue.FromDouble(FdlibmPort.Cos(TrigonometricArgument(a[0])));
            case BuiltinFunction.Tan: Count(a, 1); return ScriptValue.FromDouble(FdlibmPort.Tan(TrigonometricArgument(a[0])));
            case BuiltinFunction.Atn: Count(a, 1); return ScriptValue.FromDouble(FdlibmPort.Atan(a[0].AsDouble));
            case BuiltinFunction.Log:
            {
                Count(a, 1);
                double x = a[0].AsDouble;
                if (x <= 0) throw InvalidCall;
                return ScriptValue.FromDouble(FdlibmPort.Log(x));
            }
            case BuiltinFunction.Exp:
            {
                Count(a, 1);
                double r = FdlibmPort.Exp(a[0].AsDouble);
                return double.IsFinite(r) ? ScriptValue.FromDouble(r) : throw Error(ScriptErrors.Overflow);
            }
            default: throw new ArgumentOutOfRangeException(nameof(function));
        }
    }

    static void Count(ReadOnlySpan<ScriptValue> a, int n)
    {
        if (a.Length != n) throw new ArgumentException($"The built-in takes {n} argument(s), not {a.Length}.");
    }

    static ScriptValue Long(int v) => ScriptValue.FromLong(v);
    static ScriptValue Text(string s) => ScriptValue.FromString(s);
    static double Numeric(ScriptValue v) => v.IsNumeric ? v.NumericValue : throw new ArgumentException("A numeric argument is required.");

    // ── §11.1 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    static string Left(string s, int n)
    {
        if (n < 0) throw InvalidCall;
        return ScalarText.Substring(s, 0, n);
    }

    static string Right(string s, int n)
    {
        if (n < 0) throw InvalidCall;
        int length = ScalarText.Length(s);
        return n >= length ? s : ScalarText.Substring(s, length - n, n);
    }

    static string Mid(string s, int start, int? length)
    {
        if (start < 1 || length < 0) throw InvalidCall;
        int total = ScalarText.Length(s);
        if (start > total) return "";
        return ScalarText.Substring(s, start - 1, length ?? total);
    }

    static int InStr(int start, string s, string find)
    {
        if (start < 1) throw InvalidCall;
        if (s.Length == 0) return 0;
        if (start > ScalarText.Length(s)) return 0;
        if (find.Length == 0) return start;
        int offset = s.IndexOf(find, ScalarText.Offset(s, start - 1), StringComparison.Ordinal);
        return offset < 0 ? 0 : ScalarText.ScalarIndex(s, offset) + 1;
    }

    static int InStrRev(string s, string find, int start)
    {
        if (start != -1 && start < 1) throw InvalidCall;
        if (s.Length == 0) return 0;
        int length = ScalarText.Length(s);
        if (start == -1) start = length;
        if (start > length) return 0;
        if (find.Length == 0) return start;
        // The occurrence must end at or before the scalar `start`: search in the first `start` scalars.
        int end = ScalarText.Offset(s, start);
        if (find.Length > end) return 0;
        int offset = s.LastIndexOf(find, end - 1, end, StringComparison.Ordinal);
        return offset < 0 ? 0 : ScalarText.ScalarIndex(s, offset) + 1;
    }

    static string MapCase(string s, bool upper)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            int c = s[i];
            if (char.IsHighSurrogate(s[i])) { c = char.ConvertToUtf32(s[i], s[i + 1]); i++; }
            int m = upper ? UnicodeCaseMapping.ToUpper(c) : UnicodeCaseMapping.ToLower(c);
            if (m <= 0xFFFF) sb.Append((char)m); else sb.Append(char.ConvertFromUtf32(m));
        }
        return sb.ToString();
    }

    /// <summary><c>n</c> copies of a one-scalar string; error 5 for n &lt; 0, error 14 above 65,536 scalars.</summary>
    static string Repeat(int n, string scalar)
    {
        if (n < 0) throw InvalidCall;
        ScalarText.CheckLength(n);
        if (scalar.Length == 1) return new string(scalar[0], n);
        var sb = new StringBuilder(n * scalar.Length);
        for (int i = 0; i < n; i++) sb.Append(scalar);
        return sb.ToString();
    }

    static string Chr(int code)
    {
        if (code < 0 || code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF)) throw InvalidCall;
        return char.ConvertFromUtf32(code);
    }

    static string Replace(string s, string find, string replacement, int start, int count)
    {
        if (start < 1 || count < -1) throw InvalidCall;
        int total = ScalarText.Length(s);
        if (start > total) return "";
        string rest = ScalarText.Substring(s, start - 1, total);
        if (find.Length == 0 || count == 0) return rest;
        long resultLength = ScalarText.Length(rest);
        int findLength = ScalarText.Length(find), replacementLength = ScalarText.Length(replacement);
        var sb = new StringBuilder(rest.Length);
        int position = 0, done = 0;
        while (count == -1 || done < count)
        {
            int hit = rest.IndexOf(find, position, StringComparison.Ordinal);
            if (hit < 0) break;
            resultLength += replacementLength - findLength;
            ScalarText.CheckLength(resultLength);
            sb.Append(rest, position, hit - position).Append(replacement);
            position = hit + find.Length;
            done++;
        }
        sb.Append(rest, position, rest.Length - position);
        return sb.ToString();
    }

    // ── §11.2 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    static string Octal(uint v)
    {
        if (v == 0) return "0";
        Span<char> buffer = stackalloc char[11];
        int i = buffer.Length;
        for (; v != 0; v >>= 3) buffer[--i] = (char)('0' + (v & 7));
        return new string(buffer[i..]);
    }

    // ── §11.4 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    static ScriptValue Abs(ScriptValue x) => x.Type switch
    {
        ScriptScalarType.Byte => x,
        ScriptScalarType.Integer or ScriptScalarType.Long => OperatorEvaluation.IntegerResult(x.Type, Math.Abs(x.IntegerValue)),
        ScriptScalarType.Single => ScriptValue.FromSingle(MathF.Abs(x.AsSingle)),
        ScriptScalarType.Double => ScriptValue.FromDouble(Math.Abs(x.AsDouble)),
        _ => throw new ArgumentException("Abs takes a numeric argument."),
    };

    static ScriptValue Integral(ScriptValue x, bool floor) => x.Type switch
    {
        ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long => x,
        ScriptScalarType.Single => ScriptValue.FromSingle(floor ? MathF.Floor(x.AsSingle) : MathF.Truncate(x.AsSingle)),
        ScriptScalarType.Double => ScriptValue.FromDouble(floor ? Math.Floor(x.AsDouble) : Math.Truncate(x.AsDouble)),
        _ => throw new ArgumentException("Int and Fix take a numeric argument."),
    };

    /// <summary>§11.4 <c>Round(x, digits)</c>: the exact x × 10^digits rounded half to even, then the value of the result type nearest
    /// to that integer ÷ 10^digits. A zero result keeps the sign of x (as <c>Int</c> and <c>Fix</c> do).</summary>
    static ScriptValue Round(ScriptValue x, int digits)
    {
        if (digits < 0 || digits > 15) throw InvalidCall;
        if (x.IsInteger) return x;
        if (!x.IsNumeric) throw new ArgumentException("Round takes a numeric argument.");
        double v = x.NumericValue;
        if (v == 0) return x;
        var (num, den, negative) = ExactReal.ToRational(v);
        var scale = ExactReal.PowerOfTen(digits);
        var q = BigInteger.DivRem(num * scale, den, out var r);
        int half = (r << 1).CompareTo(den);
        if (half > 0 || (half == 0 && !q.IsEven)) q += 1;
        return x.Type == ScriptScalarType.Single
            ? ScriptValue.FromSingle(ExactReal.ToSingle(q, scale, negative))
            : ScriptValue.FromDouble(ExactReal.ToDouble(q, scale, negative));
    }

    static double TrigonometricArgument(ScriptValue x)
    {
        double v = x.AsDouble;
        return Math.Abs(v) <= TrigonometricLimit ? v : throw InvalidCall;
    }
}
