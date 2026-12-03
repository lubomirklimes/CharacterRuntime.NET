using System.Globalization;
using System.Text.Json;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Values.V;

namespace CharacterRuntime.Script.Tests.Values;

/// <summary>D-14 / V-2 for .NET: the fdlibm port reproduces vectors/MathVectors.json (made from the original fdlibm 5.3 C sources by
/// tools/math-vectors in the conformance repository) bit for bit, which also shows that the JIT contracts nothing into FMA.</summary>
public sealed class MathVectorTests
{
    static JsonElement Vectors() => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MathVectors.json"))).RootElement;
    static double Hex(string s) => FromBits(ulong.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("sin")] [InlineData("cos")] [InlineData("tan")] [InlineData("atan")] [InlineData("log")] [InlineData("exp")] [InlineData("pow")]
    public void ThePortReproducesEveryVectorBitForBit(string function)
    {
        var vectors = Vectors().GetProperty("functions").GetProperty(function).EnumerateArray().Select(e => e.GetString()!.Split(' ')).ToList();
        Assert.True(vectors.Count > 300);
        var mismatches = new List<string>();
        foreach (var v in vectors)
        {
            double x = Hex(v[0]);
            double r = function switch
            {
                "sin" => Fdlibm.Sin(x), "cos" => Fdlibm.Cos(x), "tan" => Fdlibm.Tan(x), "atan" => Fdlibm.Atan(x),
                "log" => Fdlibm.Log(x), "exp" => Fdlibm.Exp(x), _ => Fdlibm.Pow(x, Hex(v[1])),
            };
            if (Bits(r) != Bits(Hex(v[^1]))) mismatches.Add(string.Join(' ', v) + " got " + Bits(r).ToString("x16", CultureInfo.InvariantCulture));
        }
        Assert.Empty(mismatches);
    }

    [Fact]
    public void TheVectorsNameTheirPinnedSources()
    {
        var root = Vectors();
        Assert.Equal("characterscript-math-vectors/1", root.GetProperty("format").GetString());
        Assert.Equal("763b86baa63eb3518b43f7f3e44e5ed10992b62650f4a45c3a2ea6015e6d5122", root.GetProperty("sources").GetProperty("e_pow.c").GetString());
        Assert.Contains("fdlibm 5.3", root.GetProperty("algorithm").GetString());
    }

    [Fact]
    public void BuiltinsUseThePortAndMapItsResultsToErrors()
    {
        Assert.Equal(Fdlibm.Sin(1.0), Call(BuiltinFunction.Sin, D(1.0)).AsDouble);
        Assert.Equal(0x3feaed548f090ceeUL, Bits(Call(BuiltinFunction.Sin, D(1.0)).AsDouble));
        Assert.Equal(Fdlibm.Sin(500000.0), Call(BuiltinFunction.Sin, D(500000.0)).AsDouble);
        Error(5, () => Call(BuiltinFunction.Sin, D(500000.00000000006)));
        Error(5, () => Call(BuiltinFunction.Cos, D(-500001)));
        Error(5, () => Call(BuiltinFunction.Tan, D(1e300)));
        Error(5, () => Call(BuiltinFunction.Log, D(0.0)));
        Error(5, () => Call(BuiltinFunction.Log, D(-0.0)));
        Error(5, () => Call(BuiltinFunction.Log, D(-1)));
        Error(5, () => Call(BuiltinFunction.Sqr, D(-1e-300)));
        Same(D(-0.0), Call(BuiltinFunction.Sqr, D(-0.0)));
        Assert.Equal(3.0, Call(BuiltinFunction.Sqr, D(9)).AsDouble);
        // Exp: finite up to the fdlibm overflow threshold, error 6 above it; underflow gives a subnormal or 0.
        double threshold = 7.09782712893383973096e+02;
        Assert.Equal(1.7976931348622732e308, Call(BuiltinFunction.Exp, D(threshold)).AsDouble);
        Error(6, () => Call(BuiltinFunction.Exp, D(Math.BitIncrement(threshold))));
        Assert.Equal(0.0, Call(BuiltinFunction.Exp, D(-746)).AsDouble);
        Assert.True(Call(BuiltinFunction.Exp, D(-740)).AsDouble is > 0 and < 2.2250738585072014E-308);
        Assert.Equal(1.0, Call(BuiltinFunction.Exp, D(0)).AsDouble);
        Assert.Equal(Fdlibm.Atan(1e300), Call(BuiltinFunction.Atn, D(1e300)).AsDouble);
    }

    [Fact]
    public void TanNeverOverflowsAtTheClosestApproachToAMultipleOfHalfPi()
    {
        // tools/math-vectors --claims: the double nearest 29·π/2 is the closest approach for |x| ≤ 500,000 (|x − 29·π/2| ≈ 6.19e−19).
        double x = 45.553093477052;
        double t = Call(BuiltinFunction.Tan, D(x)).AsDouble;
        Assert.True(double.IsFinite(t) && Math.Abs(t) > 1e18);
    }

    [Fact]
    public void LargeArgumentsOutsideTheMediumRangeAreNotPartOfThePort()
    {
        // fdlibm's medium-range test is "high word <= 0x413921fb", i.e. |x| < 1,647,100 ≈ 2^20·π/2 (its comment says 2^19·(π/2)).
        Assert.True(double.IsFinite(Fdlibm.Sin(1647099.9999999998)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fdlibm.Sin(1647100.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fdlibm.Cos(-1e300));
    }
}
