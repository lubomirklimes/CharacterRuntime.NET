using System.Globalization;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Values.V;

namespace CharacterRuntime.Script.Tests.Values;

/// <summary>CharacterScript.md §11.3 (computed exactly; never platform formatting).</summary>
public sealed class FormattingTests
{
    static string Fd(double d) => ScriptFormatting.ToText(D(d));
    static string Fs(float f) => ScriptFormatting.ToText(S(f));

    [Theory]
    [InlineData(0.0, "0")] [InlineData(0.5, "0.5")] [InlineData(3.25, "3.25")] [InlineData(0.00001, "0.00001")]
    [InlineData(0.000012345, "0.000012345")] [InlineData(0.000001, "1E-06")] [InlineData(123456789012345.0, "123456789012345")]
    [InlineData(1E+15, "1E+15")] [InlineData(1.5E-07, "1.5E-07")] [InlineData(-2.5E+100, "-2.5E+100")] [InlineData(100.0, "100")]
    [InlineData(1e14, "100000000000000")] [InlineData(0.30000000000000004, "0.3")] [InlineData(1.0 / 3, "0.333333333333333")]
    [InlineData(2.0 / 3, "0.666666666666667")] [InlineData(-0.5, "-0.5")] [InlineData(4.9406564584124654E-324, "4.94065645841247E-324")]
    [InlineData(1.7976931348623157E308, "1.79769313486232E+308")] [InlineData(1e-100, "1E-100")] [InlineData(1e21, "1E+21")]
    [InlineData(1234567.0, "1234567")] [InlineData(0.1, "0.1")] [InlineData(0.10000000149011612, "0.100000001490116")]
    [InlineData(999999999999999.9, "1E+15")] [InlineData(999999999999999.4, "999999999999999")] [InlineData(9.999999999999999e-6, "0.00001")]
    [InlineData(100000000000002.5, "100000000000002")] [InlineData(100000000000003.5, "100000000000004")]
    [InlineData(9007199254740992.0, "9.00719925474099E+15")] [InlineData(-123.456, "-123.456")] [InlineData(1.5e300, "1.5E+300")]
    [InlineData(2.2250738585072014E-308, "2.2250738585072E-308")] [InlineData(12345678901234.5, "12345678901234.5")]
    [InlineData(9.99999999999999e-6, "9.99999999999999E-06")]
    public void Doubles(double value, string expected) => Assert.Equal(expected, Fd(value));

    [Theory]
    [InlineData(0f, "0")] [InlineData(0.1f, "0.1")] [InlineData(1234567f, "1234567")] [InlineData(12345678f, "1.234568E+07")]
    [InlineData(16777215f, "1.677722E+07")] [InlineData(16777205f, "1.67772E+07")] [InlineData(123456.7f, "123456.7")] [InlineData(3.4028235E+38f, "3.402823E+38")]
    [InlineData(1.401298E-45f, "1.401298E-45")] [InlineData(-1.5f, "-1.5")] [InlineData(0.00001f, "0.00001")] [InlineData(0.000001f, "1E-06")]
    [InlineData(9999999f, "9999999")] [InlineData(99999999f, "1E+08")] [InlineData(1.17549435E-38f, "1.175494E-38")] [InlineData(0.3f, "0.3")]
    [InlineData(2.5f, "2.5")] [InlineData(1e10f, "1E+10")]
    public void Singles(float value, string expected) => Assert.Equal(expected, Fs(value));

    [Fact]
    public void SpecificationExamples()
    {
        Assert.Equal("0", Fd(-0.0));
        Assert.Equal("0", Fs(-0f));
        Assert.Equal("0.1", ScriptFormatting.ToText(ScriptConversions.ToNumeric(D(0.1), ScriptScalarType.Single)));
        Assert.Equal("0.100000001490116", ScriptFormatting.ToText(ScriptConversions.ToNumeric(ScriptConversions.ToNumeric(D(0.1), ScriptScalarType.Single), ScriptScalarType.Double)));
        Assert.Equal("-32768", ScriptFormatting.ToText(I(-32768)));
        Assert.Equal("255", ScriptFormatting.ToText(B(255)));
        Assert.Equal("-2147483648", ScriptFormatting.ToText(L(int.MinValue)));
        Assert.Equal("True", ScriptFormatting.ToText(Bool(true)));
        Assert.Equal("a\"b", ScriptFormatting.ToText(T("a\"b")));
    }

    /// <summary>The rounding of rule 2 agrees with .NET's exact "E" formatting (IEEE-correct since .NET Core 3.0) on random values
    /// that are not exact decimal ties; the switching rule is then checked on the exponent.</summary>
    [Fact]
    public void SignificantDigitsAgreeWithAnExactReference()
    {
        var rng = new Random(11);
        for (int i = 0; i < 20000; i++)
        {
            double d = FromBits((ulong)rng.NextInt64(1, 0x7FEFFFFFFFFFFFFF));
            if (i % 3 == 0) d = rng.NextDouble() * Math.Pow(10, rng.Next(-8, 18));
            if (d == 0) continue;
            string reference = d.ToString("E14", CultureInfo.InvariantCulture);           // d.dddddddddddddde±xxx
            var (num, den, _) = ExactReal.ToRational(d);
            var (digits, exponent) = NumberText.RoundToSignificantDigits(num, den, 15);
            string mantissa = reference[..16].Replace(".", "").TrimEnd('0');
            int refExponent = int.Parse(reference[17..], CultureInfo.InvariantCulture);
            if (IsTie(num, den, 15)) continue;
            Assert.Equal(mantissa, digits);
            Assert.Equal(refExponent, exponent);
            string text = Fd(d);
            if (exponent >= -5 && exponent < 15) Assert.DoesNotContain("E", text);
            else Assert.Contains(exponent < 0 ? "E-" : "E+", text);
            Assert.True(Math.Abs(d - double.Parse(text, CultureInfo.InvariantCulture)) <= Math.Abs(d) * 1e-14, text);
        }
        for (int i = 0; i < 20000; i++)
        {
            float f = BitConverter.Int32BitsToSingle(rng.Next(1, 0x7F7FFFFF));
            string reference = f.ToString("E6", CultureInfo.InvariantCulture);
            var (num, den, _) = ExactReal.ToRational(f);
            if (IsTie(num, den, 7)) continue;
            var (digits, exponent) = NumberText.RoundToSignificantDigits(num, den, 7);
            Assert.Equal(reference[..8].Replace(".", "").TrimEnd('0'), digits);
            Assert.Equal(int.Parse(reference[9..], CultureInfo.InvariantCulture), exponent);
        }
    }

    static bool IsTie(System.Numerics.BigInteger num, System.Numerics.BigInteger den, int precision)
    {
        // A tie at P digits: num/den × 10^(P−1−k) has fractional part exactly 1/2.
        string exact = ExactDigits(num, den);
        return exact.Length > precision && exact[precision] == '5' && exact[(precision + 1)..].TrimEnd('0').Length == 0;
    }

    static string ExactDigits(System.Numerics.BigInteger num, System.Numerics.BigInteger den)
    {
        int k = (int)den.GetBitLength() - 1;                                  // den = 2^k
        return (num * System.Numerics.BigInteger.Pow(5, k)).ToString(CultureInfo.InvariantCulture).TrimEnd('0');
    }

    [Fact]
    public void StrAddsTheSignPosition()
    {
        Assert.Equal(" 5", Call(BuiltinFunction.Str, I(5)).AsString);
        Assert.Equal("-5", Call(BuiltinFunction.Str, L(-5)).AsString);
        Assert.Equal(" 0", Call(BuiltinFunction.Str, D(-0.0)).AsString);
        Assert.Equal(" 0.1", Call(BuiltinFunction.Str, S(0.1f)).AsString);
        Assert.Equal("-1.5E-07", Call(BuiltinFunction.Str, D(-1.5e-7)).AsString);
        Assert.Equal(" 255", Call(BuiltinFunction.Str, B(255)).AsString);
    }

    [Fact]
    public void HexAndOctAreThe32BitTwosComplement()
    {
        Assert.Equal("FFFFFFFF", Call(BuiltinFunction.Hex, L(-1)).AsString);
        Assert.Equal("0", Call(BuiltinFunction.Hex, L(0)).AsString);
        Assert.Equal("FF", Call(BuiltinFunction.Hex, L(255)).AsString);
        Assert.Equal("80000000", Call(BuiltinFunction.Hex, L(int.MinValue)).AsString);
        Assert.Equal("37777777777", Call(BuiltinFunction.Oct, L(-1)).AsString);
        Assert.Equal("0", Call(BuiltinFunction.Oct, L(0)).AsString);
        Assert.Equal("10", Call(BuiltinFunction.Oct, L(8)).AsString);
        Assert.Equal("20000000000", Call(BuiltinFunction.Oct, L(int.MinValue)).AsString);
    }
}
