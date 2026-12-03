using System.Globalization;
using System.Text;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Values.V;
using T_ = CharacterRuntime.Script.ScriptScalarType;

namespace CharacterRuntime.Script.Tests.Values;

/// <summary>CharacterScript.md §6.2, §11.2 and the floating literals of §4.2.</summary>
public sealed class ConversionTests
{
    static ScriptValue N(ScriptValue v, T_ t) => ScriptConversions.ToNumeric(v, t);
    static ScriptValue X(ScriptValue v, T_ t) => ScriptConversions.Explicit(v, t);

    [Fact]
    public void IntegerTargetsUseBankersRoundingThenTheRangeCheck()
    {
        Same(I(2), N(D(2.5), T_.Integer));
        Same(I(4), N(D(3.5), T_.Integer));
        Same(I(-2), N(D(-2.5), T_.Integer));
        Same(B(0), N(D(-0.5), T_.Byte));
        Same(B(0), N(D(-0.0), T_.Byte));
        Same(B(254), N(D(254.5), T_.Byte));
        Error(6, () => N(D(255.5), T_.Byte));
        Error(6, () => N(D(-0.5000000000000001), T_.Byte));
        Same(I(-32768), N(D(-32768.5), T_.Integer));
        Error(6, () => N(D(-32769.5), T_.Integer));
        Same(I(32767), N(D(32767.49999999999), T_.Integer));
        Error(6, () => N(D(32767.5), T_.Integer));
        Same(L(int.MinValue), N(D(-2147483648.5), T_.Long));
        Error(6, () => N(D(2147483647.5), T_.Long));
        Error(6, () => N(D(1e300), T_.Long));
        Error(6, () => N(D(-1.7976931348623157E308), T_.Byte));
        Same(L(0), N(D(5e-324), T_.Long));
        Same(I(2), N(S(2.5f), T_.Integer));
        Same(B(255), N(I(255), T_.Byte));
        Error(6, () => N(I(256), T_.Byte));
        Error(6, () => N(I(-1), T_.Byte));
        Error(6, () => N(L(32768), T_.Integer));
        Same(I(-32768), N(L(-32768), T_.Integer));
        Same(L(255), N(B(255), T_.Long));
    }

    [Fact]
    public void SingleTargetsRoundOnceWithOverflowErrorAndSilentUnderflow()
    {
        Same(S(16777216f), N(L(16777217), T_.Single));                           // ties to even
        Same(S(16777220f), N(L(16777219), T_.Single));
        Same(S(-2147483648f), N(L(int.MinValue), T_.Single));
        Same(S(0.1f), N(D(0.1), T_.Single));
        Same(S(float.MaxValue), N(D(3.4028235677973362e38), T_.Single));        // just below the midpoint to 2^128
        Error(6, () => N(D(3.4028235677973366e38), T_.Single));                 // the midpoint itself rounds to 2^128 (even)
        Error(6, () => N(D(-1e39), T_.Single));
        Same(S(0f), N(D(1e-50), T_.Single));
        Same(S(-0f), N(D(-1e-50), T_.Single));
        Same(S(float.Epsilon), N(D(1.0e-45), T_.Single));                       // subnormal
        Same(S(0f), N(D(7.006492321624085e-46), T_.Single));                    // exactly half the smallest subnormal: to even (0)
        Same(S(-3), N(I(-3), T_.Single));
    }

    [Fact]
    public void DoubleTargetsAreExact()
    {
        Same(D(0.10000000149011612), N(S(0.1f), T_.Double));
        Same(D(-2147483648), N(L(int.MinValue), T_.Double));
        Same(D(-0.0), N(S(-0f), T_.Double));
        Same(D(255), N(B(255), T_.Double));
    }

    [Fact]
    public void ExplicitConversionsOfBooleansAndStrings()
    {
        Same(I(-1), X(Bool(true), T_.Integer));
        Same(L(0), X(Bool(false), T_.Long));
        Error(6, () => X(Bool(true), T_.Byte));
        Same(B(0), X(Bool(false), T_.Byte));
        Same(S(-1), X(Bool(true), T_.Single));
        Same(D(-1), X(Bool(true), T_.Double));
        Same(T("True"), X(Bool(true), T_.String));
        Same(T("False"), X(Bool(false), T_.String));
        Same(I(2), X(T("2.5"), T_.Integer));
        Same(I(4), X(T(" 3.5\t"), T_.Integer));
        Same(B(0), X(T("-0.5"), T_.Byte));
        Same(L(65535), X(T("&HFFFF"), T_.Long));
        Same(L(-1), X(T("&HFFFFFFFF"), T_.Long));
        Same(D(-1), X(T("&HFFFFFFFF"), T_.Double));
        Error(6, () => X(T("&HFFFFFFFF"), T_.Byte));
        Error(13, () => X(T("abc"), T_.Long));
        Error(13, () => X(T(""), T_.Double));
        Error(13, () => X(T("1,5"), T_.Double));
        Error(13, () => X(T("1 000"), T_.Double));
        Error(13, () => X(T("True"), T_.Integer));
        Error(6, () => X(T("1e400"), T_.Double));
        Error(6, () => X(T("&O77777777777"), T_.Long));                         // 11 octal digits above 32 bits
        Same(L(-1), X(T("&O37777777777"), T_.Long));
        Error(6, () => X(T("1e39"), T_.Single));
        Same(S(0f), X(T("1e-50"), T_.Single));
        Same(D(-0.0), X(T("-0"), T_.Double));
        Same(D(-0.0), X(T("-1e-400"), T_.Double));
        // CSng of a string rounds twice (nearest Double, then nearest Single): 1 + 2^-24 + tiny → Double 1 + 2^-24 → Single 1.
        Same(S(1f), X(T("1.0000000596046448"), T_.Single));
        Same(S(MathF.BitIncrement(1f)), N(D(1.0000000596046450), T_.Single));
        Same(T("x"), X(T("x"), T_.String));
        Same(T("-5"), X(I(-5), T_.String));
    }

    [Fact]
    public void CBoolRules()
    {
        Same(Bool(true), X(T("true"), T_.Boolean));
        Same(Bool(false), X(T(" FALSE "), T_.Boolean));
        Same(Bool(true), X(T("TrUe"), T_.Boolean));
        Same(Bool(false), X(T("0"), T_.Boolean));
        Same(Bool(false), X(T("-0.0e5"), T_.Boolean));
        Same(Bool(true), X(T("-0.5"), T_.Boolean));
        Same(Bool(true), X(T("&H8"), T_.Boolean));
        Error(13, () => X(T("yes"), T_.Boolean));
        Error(13, () => X(T("Truely"), T_.Boolean));
        Error(6, () => X(T("1e999"), T_.Boolean));
        Same(Bool(false), X(D(-0.0), T_.Boolean));
        Same(Bool(true), X(D(5e-324), T_.Boolean));
        Same(Bool(true), X(B(1), T_.Boolean));
        Same(Bool(false), X(S(0), T_.Boolean));
        Same(Bool(true), X(Bool(true), T_.Boolean));
    }

    /// <summary>§11.2: "True"/"False" match with ASCII case folding only, independent of the globalization mode: no text with a
    /// non-ASCII scalar matches (U+017F has the simple uppercase mapping "S"; fullwidth, Cyrillic and mathematical lookalikes), and
    /// only spaces and tabs are removed.</summary>
    [Theory]
    [InlineData("fal\u017Fe")] [InlineData("FAL\u017FE")] [InlineData("\uFF34RUE")] [InlineData("\uFF46\uFF41\uFF4C\uFF53\uFF45")]
    [InlineData("f\u0430lse")] [InlineData("TRU\u0415")] [InlineData("\U0001D42Drue")] [InlineData("tr\u1D1Ce")] [InlineData("\u00A0True")]
    [InlineData("True\n")] [InlineData("True\u0000")] [InlineData("\u212Arue")]
    public void CBoolRejectsNonAsciiCaseVariants(string text) => Error(13, () => X(T(text), T_.Boolean));

    [Theory]
    [InlineData("TRUE", true)] [InlineData("tRuE", true)] [InlineData("False", false)] [InlineData("fALSE", false)] [InlineData("\t true\t  ", true)]
    public void CBoolAcceptsAsciiCaseVariants(string text, bool expected) => Same(Bool(expected), X(T(text), T_.Boolean));

    [Theory]
    [InlineData("12", 12.0)] [InlineData(" 12 ", 12.0)] [InlineData("\t-3.5e2\t", -350.0)] [InlineData("5.", 5.0)] [InlineData(".5", 0.5)]
    [InlineData("+.5", 0.5)] [InlineData("-.5E+1", -5.0)] [InlineData("1e0", 1.0)] [InlineData("007", 7.0)] [InlineData("0.000", 0.0)]
    [InlineData("&HFFFF", 65535.0)] [InlineData("&hffff", 65535.0)] [InlineData("&H7FFFFFFF", 2147483647.0)] [InlineData("&H80000000", -2147483648.0)]
    [InlineData("&O17", 15.0)] [InlineData("&o37777777777", -1.0)] [InlineData("&H0", 0.0)]
    [InlineData("4.9406564584124654E-324", 4.9406564584124654E-324)] [InlineData("2.4703282292062328E-324", 4.9406564584124654E-324)]
    [InlineData("2.4703282292062327E-324", 0.0)] [InlineData("1.7976931348623157E308", 1.7976931348623157E308)]
    [InlineData("1.7976931348623158E308", 1.7976931348623157E308)] [InlineData("0.1", 0.1)] [InlineData("9007199254740993", 9007199254740992.0)]
    [InlineData("9007199254740995", 9007199254740996.0)] [InlineData("1e-400", 0.0)]
    public void NumberStringsAreParsedToTheNearestDouble(string text, double expected)
    {
        Assert.True(ScriptConversions.TryParseNumberString(text, out double v));
        Assert.Equal(Bits(expected), Bits(v));
    }

    [Theory]
    [InlineData("")] [InlineData(" ")] [InlineData(".")] [InlineData("-")] [InlineData("+")] [InlineData("1e")] [InlineData("1e+")] [InlineData("e5")]
    [InlineData("&H")] [InlineData("&H123456789")] [InlineData("&O123456701234")] [InlineData("-&H1")] [InlineData("&HG")] [InlineData("&O8")]
    [InlineData("1.2.3")] [InlineData("1d2")] [InlineData("0x10")] [InlineData("1 2")] [InlineData("١")] [InlineData("１")] [InlineData("Infinity")]
    [InlineData("NaN")] [InlineData("--1")] [InlineData("1\n")] [InlineData("&")] [InlineData("1E5.0")]
    public void OtherTextIsNotANumberString(string text) => Assert.False(ScriptConversions.TryParseNumberString(text, out _));

    [Fact]
    public void OverflowingNumberStringsAreInfinite()
    {
        Assert.True(ScriptConversions.TryParseNumberString("1.7976931348623159E308", out double v));
        Assert.Equal(double.PositiveInfinity, v);
        Assert.True(ScriptConversions.TryParseNumberString("-1e99999999999", out v));
        Assert.Equal(double.NegativeInfinity, v);
        Assert.True(ScriptConversions.TryParseNumberString("0e99999999999", out v));
        Assert.Equal(0.0, v);
    }

    [Theory]
    [InlineData("12 34abc", 1234.0)] [InlineData("&HFFFF", 65535.0)] [InlineData("  -1.5e3xyz", -1500.0)] [InlineData("abc", 0.0)]
    [InlineData("1.5E", 1.5)] [InlineData("1.5E+", 1.5)] [InlineData("&H123456789", 305419896.0)] [InlineData("-", 0.0)] [InlineData("\r\n42\t", 42.0)]
    [InlineData("1d2", 1.0)] [InlineData("", 0.0)] [InlineData(".5.5", 0.5)] [InlineData("1 E 5", 100000.0)] [InlineData("&H F", 15.0)]
    [InlineData("-&H10", 0.0)] [InlineData("&O78", 7.0)] [InlineData("+3", 3.0)] [InlineData("12,5", 12.0)] [InlineData("&HFFFFFFFF", -1.0)]
    public void ValConvertsTheLongestNumberPrefix(string text, double expected) => Same(D(expected), ScriptConversions.Val(text));

    [Fact]
    public void ValOverflowIsError6()
    {
        Error(6, () => ScriptConversions.Val("1e999"));
        Error(6, () => ScriptConversions.Val("&O77777777777"));
        Same(D(-0.0), ScriptConversions.Val("-0"));
        Same(D(0.0), ScriptConversions.Val("1e-999"));
    }

    [Theory]
    [InlineData("1.5", 1.5)] [InlineData(".5", 0.5)] [InlineData("2.", 2.0)] [InlineData("1E3", 1000.0)] [InlineData("1.5E-3", 0.0015)]
    [InlineData("1e3", 1000.0)] [InlineData("2147483648", 2147483648.0)] [InlineData("1E308", 1E308)] [InlineData("1E-400", 0.0)]
    [InlineData("0.1", 0.1)] [InlineData("123456789012345678901234567890", 1.2345678901234568E+29)]
    public void FloatLiteralsAreCorrectlyRounded(string text, double expected)
    {
        Assert.True(ScriptFormatting.TryParseFloatLiteral(text, out double v));
        Assert.Equal(Bits(expected), Bits(v));
    }

    [Theory]
    [InlineData("1E309")] [InlineData("1.7976931348623159E308")] [InlineData("+1")] [InlineData("-1")] [InlineData("&H10")] [InlineData("1_0")]
    [InlineData("")] [InlineData(".")] [InlineData("1E")] [InlineData(" 1")]
    public void InvalidOrInfiniteFloatLiteralsAreRejected(string text) => Assert.False(ScriptFormatting.TryParseFloatLiteral(text, out _));

    /// <summary>Correct rounding cross-checked against .NET's IEEE-compliant double.Parse on random decimal texts (many digits,
    /// halfway cases, subnormal and huge exponents).</summary>
    [Fact]
    public void ParsingAgreesWithACorrectlyRoundingReferenceOnRandomTexts()
    {
        var rng = new Random(7);
        for (int i = 0; i < 20000; i++)
        {
            string text;
            if (i % 4 == 0)
            {
                // the exact decimal expansion of a midpoint between two adjacent doubles, possibly perturbed in the last digit
                double d = FromBits((ulong)rng.NextInt64(1, 0x7FEFFFFFFFFFFFFF));
                var (num, den, _) = ExactReal.ToRational(d);
                var (num2, den2, _) = ExactReal.ToRational(Math.BitIncrement(d));
                var mid = (num * den2 + num2 * den);
                var midDen = 2 * den * den2;
                text = ExactDecimal(mid, midDen, rng.Next(3) - 1);
            }
            else
            {
                var sb = new StringBuilder();
                int digits = rng.Next(1, 30);
                for (int k = 0; k < digits; k++) sb.Append((char)('0' + rng.Next(10)));
                if (rng.Next(2) == 0) sb.Insert(rng.Next(sb.Length + 1), '.');
                if (sb.ToString() == ".") sb.Append('5');
                sb.Append('E').Append(rng.Next(-360, 330).ToString(CultureInfo.InvariantCulture));
                text = sb.ToString();
            }
            Assert.True(ScriptConversions.TryParseNumberString(text, out double v), text);
            double expected = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            Assert.True(Bits(expected) == Bits(v), $"{text}: {v:R} vs {expected:R}");
        }
    }

    /// <summary>The exact decimal text of num/den (den a power of two 2^k: num/2^k = num·5^k × 10^−k), with the last digit adjusted
    /// by <paramref name="nudge"/>.</summary>
    static string ExactDecimal(System.Numerics.BigInteger num, System.Numerics.BigInteger den, int nudge)
    {
        int k = (int)den.GetBitLength() - 1;
        Assert.Equal(System.Numerics.BigInteger.One << k, den);
        var digits = (num * System.Numerics.BigInteger.Pow(5, k) + nudge).ToString(CultureInfo.InvariantCulture);
        return digits + "E-" + k.ToString(CultureInfo.InvariantCulture);
    }
}
