using System.Globalization;
using System.Numerics;
using System.Text;

namespace CharacterRuntime.Script.Values;

/// <summary>Exact decimal formatting (CharacterScript.md §11.3) and correctly rounded parsing of floating literals (§4.2) and number
/// strings (§11.2). Everything is computed with integer arithmetic on the exact binary value; platform formatting and parsing are
/// never used.</summary>
internal static class NumberText
{
    // ── formatting (§11.3) ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A Double with 15 significant digits by the rules of §11.3.</summary>
    public static string FormatDouble(double value) => Format(value, 15);

    /// <summary>A Single with 7 significant digits by the rules of §11.3 (the exact binary32 value, not its Double rendering).</summary>
    public static string FormatSingle(float value) => Format(value, 7);

    static string Format(double value, int precision)
    {
        if (value == 0) return "0";                                    // rule 1: 0 and −0
        var (num, den, negative) = ExactReal.ToRational(value);
        var (digits, exponent) = RoundToSignificantDigits(num, den, precision);
        var sb = new StringBuilder(32);
        if (negative) sb.Append('-');                                  // rule 5
        if (exponent >= -5 && exponent < precision)                    // rule 3: plain notation
        {
            if (exponent < 0)
            {
                sb.Append("0.").Append('0', -exponent - 1).Append(digits);
            }
            else if (digits.Length <= exponent + 1)
            {
                sb.Append(digits).Append('0', exponent + 1 - digits.Length);
            }
            else
            {
                sb.Append(digits, 0, exponent + 1).Append('.').Append(digits, exponent + 1, digits.Length - exponent - 1);
            }
        }
        else                                                           // rule 4: scientific notation
        {
            sb.Append(digits[0]);
            if (digits.Length > 1) sb.Append('.').Append(digits, 1, digits.Length - 1);
            sb.Append('E').Append(exponent < 0 ? '-' : '+');
            int magnitude = Math.Abs(exponent);
            if (magnitude < 10) sb.Append('0');
            sb.Append(magnitude.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Rule 2: the exact positive value num/den rounded to <paramref name="precision"/> significant decimal digits, half to
    /// even: the digits without trailing zeros and the decimal exponent e of the first digit (value = d₁.d₂… × 10^e).</summary>
    internal static (string Digits, int Exponent) RoundToSignificantDigits(BigInteger num, BigInteger den, int precision)
    {
        int k = DecimalExponent(num, den);
        int shift = precision - 1 - k;
        BigInteger n = num, d = den;
        if (shift >= 0) n *= ExactReal.PowerOfTen(shift); else d *= ExactReal.PowerOfTen(-shift);
        var q = BigInteger.DivRem(n, d, out var r);
        int half = (r << 1).CompareTo(d);
        if (half > 0 || (half == 0 && !q.IsEven)) q += 1;
        if (q == ExactReal.PowerOfTen(precision)) { q = ExactReal.PowerOfTen(precision - 1); k++; }
        string digits = q.ToString(CultureInfo.InvariantCulture).TrimEnd('0');
        return (digits, k);
    }

    /// <summary>floor(log10(num/den)) for a positive rational, exactly.</summary>
    static int DecimalExponent(BigInteger num, BigInteger den)
    {
        long binary = num.GetBitLength() - den.GetBitLength();          // value in [2^(binary−1), 2^(binary+1))
        int k = (int)Math.Floor((binary - 1) * 0.30102999566398119521);
        while (!AtLeastPowerOfTen(num, den, k)) k--;
        while (AtLeastPowerOfTen(num, den, k + 1)) k++;
        return k;
    }

    static bool AtLeastPowerOfTen(BigInteger num, BigInteger den, int k) =>
        k >= 0 ? num >= den * ExactReal.PowerOfTen(k) : num * ExactReal.PowerOfTen(-k) >= den;

    // ── parsing ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The scanned form of a number: decimal (digits, a decimal point position, an exponent) or a 32-bit hex/octal value.</summary>
    internal readonly record struct NumberSyntax(int Length, bool Negative, bool Radix, long RadixValue, int MantissaStart, int MantissaEnd, int PointIndex, int ExponentStart, int ExponentEnd);

    /// <summary>The length of the longest prefix of <paramref name="s"/> (from <paramref name="start"/>) that is a number string of
    /// §11.2 without surrounding blanks: <c>[+|-] digits [. [digits]] | [+|-] . digits</c>, then optionally <c>E|e [+|-] digits</c>;
    /// or <c>&amp;H</c> with 1–8 hexadecimal digits; or <c>&amp;O</c> with 1–11 octal digits (letters in either case). 0 when no
    /// prefix is a number.</summary>
    internal static NumberSyntax Scan(ReadOnlySpan<char> s, bool allowSign)
    {
        int i = 0;
        if (s.Length >= 2 && s[0] == '&' && (s[1] is 'H' or 'h' or 'O' or 'o'))
        {
            bool hex = s[1] is 'H' or 'h';
            int max = hex ? 8 : 11, j = 2;
            long v = 0;
            while (j < s.Length && j - 2 < max && DigitValue(s[j], hex ? 16 : 8) is int d and >= 0) { v = v * (hex ? 16 : 8) + d; j++; }
            return j == 2 ? default : new NumberSyntax(j, false, true, v, 0, 0, 0, 0, 0);
        }
        bool negative = false;
        if (allowSign && i < s.Length && s[i] is '+' or '-') { negative = s[i] == '-'; i++; }
        int mantissaStart = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        int intDigits = i - mantissaStart, point = -1, fractionDigits = 0;
        if (i < s.Length && s[i] == '.')
        {
            int afterPoint = i + 1, j = afterPoint;
            while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
            fractionDigits = j - afterPoint;
            if (intDigits + fractionDigits > 0) { point = i; i = j; }
        }
        if (intDigits + fractionDigits == 0) return default;
        int mantissaEnd = i, exponentStart = 0, exponentEnd = 0;
        if (i < s.Length && s[i] is 'E' or 'e')
        {
            int j = i + 1;
            if (j < s.Length && s[j] is '+' or '-') j++;
            int digitsStart = j;
            while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
            if (j > digitsStart) { exponentStart = i + 1; exponentEnd = j; i = j; }
        }
        return new NumberSyntax(i, negative, false, 0, mantissaStart, mantissaEnd, point, exponentStart, exponentEnd);
    }

    static int DigitValue(char c, int radix)
    {
        int d = c is >= '0' and <= '9' ? c - '0' : c is >= 'A' and <= 'F' ? c - 'A' + 10 : c is >= 'a' and <= 'f' ? c - 'a' + 10 : -1;
        return d < radix ? d : -1;
    }

    /// <summary>The value of a scanned number: decimal text correctly rounded to the nearest Double (ties to even; ±∞ when it rounds
    /// beyond the largest finite Double; a zero keeps the written sign); hexadecimal and octal as 32-bit two's complement (±∞ for an
    /// octal value above &amp;O37777777777, which does not fit 32 bits).</summary>
    internal static double Value(ReadOnlySpan<char> s, NumberSyntax n)
    {
        if (n.Radix) return n.RadixValue > uint.MaxValue ? double.PositiveInfinity : (int)(uint)n.RadixValue;
        // Significant digits and the decimal exponent of value = M × 10^E.
        var digits = new StringBuilder(n.MantissaEnd - n.MantissaStart);
        int fractionDigits = 0;
        bool afterPoint = false;
        for (int i = n.MantissaStart; i < n.MantissaEnd; i++)
        {
            if (s[i] == '.') { afterPoint = true; continue; }
            if (digits.Length == 0 && s[i] == '0') { if (afterPoint) fractionDigits++; continue; }   // leading zeros
            digits.Append(s[i]);
            if (afterPoint) fractionDigits++;
        }
        long exponent = 0;
        if (n.ExponentEnd > n.ExponentStart)
        {
            int i = n.ExponentStart;
            bool negativeExponent = s[i] == '-';
            if (s[i] is '+' or '-') i++;
            for (; i < n.ExponentEnd; i++) exponent = Math.Min(exponent * 10 + (s[i] - '0'), 100_000_000);   // saturates
            if (negativeExponent) exponent = -exponent;
        }
        if (digits.Length == 0) return n.Negative ? -0.0 : 0.0;
        long e = exponent - fractionDigits;
        long magnitude = e + digits.Length;                            // value in [10^(magnitude−1), 10^magnitude)
        if (magnitude > 310) return n.Negative ? double.NegativeInfinity : double.PositiveInfinity;
        if (magnitude < -330) return n.Negative ? -0.0 : 0.0;
        var m = BigInteger.Parse(digits.ToString(), NumberStyles.None, CultureInfo.InvariantCulture);
        return e >= 0
            ? ExactReal.ToDouble(m * ExactReal.PowerOfTen((int)e), BigInteger.One, n.Negative)
            : ExactReal.ToDouble(m, ExactReal.PowerOfTen((int)-e), n.Negative);
    }

    /// <summary>A whole number string (§11.2: leading and trailing spaces and tabs removed first); false when the text is not one.</summary>
    public static bool TryParseNumberString(string text, out double value)
    {
        var s = text.AsSpan().Trim(" \t");
        var n = Scan(s, allowSign: true);
        if (n.Length == 0 || n.Length != s.Length) { value = 0; return false; }
        value = Value(s, n);
        return true;
    }

    /// <summary><c>Val</c> (§11.2): spaces, tabs, CR and LF are removed, then the longest number-string prefix is converted (0 when
    /// there is none).</summary>
    public static double Val(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) if (c is not (' ' or '\t' or '\r' or '\n')) sb.Append(c);
        string compact = sb.ToString();
        var n = Scan(compact, allowSign: true);
        return n.Length == 0 ? 0.0 : Value(compact, n);
    }

    /// <summary>A floating literal's text (§4.2): digits with a <c>.</c> and/or an exponent, no sign; plain digits are accepted too
    /// (decimal integer literals above the Long range). False when the text is not such a literal or rounds to infinity.</summary>
    public static bool TryParseFloatLiteral(string text, out double value)
    {
        var n = Scan(text, allowSign: false);
        if (n.Length == 0 || n.Length != text.Length || n.Radix) { value = 0; return false; }
        value = Value(text, n);
        return double.IsFinite(value);
    }
}
