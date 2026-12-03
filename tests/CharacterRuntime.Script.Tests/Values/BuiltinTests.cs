using System.Text.Json;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Values.V;
using F = CharacterRuntime.Script.Values.BuiltinFunction;

namespace CharacterRuntime.Script.Tests.Values;

/// <summary>CharacterScript.md §11.1, §11.4, §11.5.</summary>
public sealed class BuiltinTests
{
    const string Smile = "\U0001F600";
    static string Str(F f, params ScriptValue[] a) => Call(f, a).AsString;
    static int Lng(F f, params ScriptValue[] a) => Call(f, a).AsLong;

    [Fact]
    public void LengthsAndSubstringsCountScalarValues()
    {
        Assert.Equal(0, Lng(F.Len, T("")));
        Assert.Equal(3, Lng(F.Len, T("a" + Smile + "b")));
        Assert.Equal("a" + Smile, Str(F.Left, T("a" + Smile + "b"), L(2)));
        Assert.Equal("abc", Str(F.Left, T("abc"), L(5)));
        Assert.Equal("", Str(F.Left, T("abc"), L(0)));
        Error(5, () => Call(F.Left, T("abc"), L(-1)));
        Assert.Equal(Smile + "b", Str(F.Right, T("a" + Smile + "b"), L(2)));
        Assert.Equal("abc", Str(F.Right, T("abc"), L(10)));
        Assert.Equal("", Str(F.Right, T("abc"), L(0)));
        Error(5, () => Call(F.Right, T("abc"), L(-1)));
        Assert.Equal(Smile + "b", Str(F.Mid, T("a" + Smile + "bc"), L(2), L(2)));
        Assert.Equal("bc", Str(F.Mid, T("abc"), L(2)));
        Assert.Equal("", Str(F.Mid, T("abc"), L(4)));
        Assert.Equal("", Str(F.Mid, T("abc"), L(2), L(0)));
        Assert.Equal("bc", Str(F.Mid, T("abc"), L(2), L(100)));
        Error(5, () => Call(F.Mid, T("abc"), L(0)));
        Error(5, () => Call(F.Mid, T("abc"), L(1), L(-1)));
        Error(5, () => Call(F.Mid, T(""), L(0), L(1)));
    }

    [Fact]
    public void InStrAndInStrRev()
    {
        Assert.Equal(3, Lng(F.InStr, L(1), T("abcabc"), T("c")));
        Assert.Equal(6, Lng(F.InStr, L(4), T("abcabc"), T("c")));
        Assert.Equal(0, Lng(F.InStr, L(1), T("abcabc"), T("C")));             // binary comparison
        Assert.Equal(0, Lng(F.InStr, L(1), T(""), T("")));
        Assert.Equal(0, Lng(F.InStr, L(5), T("abc"), T("")));
        Assert.Equal(2, Lng(F.InStr, L(2), T("abc"), T("")));
        Assert.Equal(2, Lng(F.InStr, L(1), T(Smile + "x" + Smile + "x"), T("x")));
        Assert.Equal(4, Lng(F.InStr, L(3), T(Smile + "x" + Smile + "x"), T("x")));
        Assert.Equal(3, Lng(F.InStr, L(2), T(Smile + "x" + Smile + "x"), T(Smile)));
        Error(5, () => Call(F.InStr, L(0), T("abc"), T("a")));
        Error(5, () => Call(F.InStr, L(0), T(""), T("a")));
        Assert.Equal(6, Lng(F.InStrRev, T("abcabc"), T("c"), L(-1)));
        Assert.Equal(3, Lng(F.InStrRev, T("abcabc"), T("c"), L(5)));
        Assert.Equal(0, Lng(F.InStrRev, T("abcabc"), T("bc"), L(2)));
        Assert.Equal(2, Lng(F.InStrRev, T("abcabc"), T("bc"), L(3)));
        Assert.Equal(3, Lng(F.InStrRev, T("abc"), T(""), L(-1)));
        Assert.Equal(2, Lng(F.InStrRev, T("abc"), T(""), L(2)));
        Assert.Equal(0, Lng(F.InStrRev, T(""), T("a"), L(-1)));
        Assert.Equal(0, Lng(F.InStrRev, T("abc"), T("a"), L(4)));
        Assert.Equal(3, Lng(F.InStrRev, T(Smile + "x" + Smile + "x"), T(Smile), L(-1)));
        Assert.Equal(1, Lng(F.InStrRev, T(Smile + "x" + Smile + "x"), T(Smile), L(2)));
        Error(5, () => Call(F.InStrRev, T("abc"), T("a"), L(0)));
        Error(5, () => Call(F.InStrRev, T("abc"), T("a"), L(-2)));
    }

    [Fact]
    public void CaseMappingIsUnicodeSimpleCaseMapping()
    {
        Assert.Equal(15.1, double.Parse(UnicodeCaseMapping.UnicodeVersion[..4], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("ABCSS", Str(F.UCase, T("abcSS")));
        Assert.Equal("ABCß", Str(F.UCase, T("abcß")));                         // no simple uppercase for ß
        Assert.Equal("ß", Str(F.LCase, T("ẞ")));                           // capital sharp s → ß
        Assert.Equal("Ǆ", Str(F.UCase, T("ǅ")));                     // titlecase digraph Dž
        Assert.Equal("ǆ", Str(F.LCase, T("ǅ")));
        Assert.Equal("I", Str(F.UCase, T("ı")));                          // dotless i
        Assert.Equal("i", Str(F.LCase, T("İ")));                          // simple mapping of İ is i
        Assert.Equal("I", Str(F.UCase, T("i")));                               // never locale-dependent (no Turkish rule)
        Assert.Equal("ΣΣ", Str(F.UCase, T("σς")));         // σ and final ς
        Assert.Equal("σ", Str(F.LCase, T("Σ")));                     // no final-sigma context
        Assert.Equal("Ι", Str(F.UCase, T("ͅ")));
        Assert.Equal("ᾈ", Str(F.UCase, T("ᾀ")));
        Assert.Equal("ᾀ", Str(F.LCase, T("ᾈ")));
        Assert.Equal("Ꭰ", Str(F.UCase, T("ꭰ")));                     // Cherokee
        Assert.Equal("ꭰ", Str(F.LCase, T("Ꭰ")));
        Assert.Equal("Ა", Str(F.UCase, T("ა")));                     // Georgian Mtavruli (Unicode 11)
        Assert.Equal("ꟁ", Str(F.LCase, T("Ꟁ")));                     // Unicode 14
        Assert.Equal("ﬀŉ", Str(F.UCase, T("ﬀŉ")));         // only full (special) mappings: unchanged
        Assert.Equal("\U00010400", Str(F.UCase, T("\U00010428")));             // Deseret, non-BMP
        Assert.Equal("\U00010428", Str(F.LCase, T("\U00010400")));
        Assert.Equal("\U0001E900", Str(F.UCase, T("\U0001E922")));             // Adlam
        Assert.Equal("x" + Smile + "y1", Str(F.LCase, T("X" + Smile + "Y1")));
        Assert.Equal("ÀÉÎÕÜ", Str(F.UCase, T("àéîõü")));
        Assert.Equal("ÿ", Str(F.LCase, T("Ÿ")));
        Assert.Equal("Ÿ", Str(F.UCase, T("ÿ")));
        Assert.Equal("￿\U0010FFFF", Str(F.UCase, T("￿\U0010FFFF")));
    }

    [Fact]
    public void TrimSpaceStringAndLimits()
    {
        Assert.Equal("a b", Str(F.Trim, T("  a b  ")));
        Assert.Equal("\ta\t", Str(F.Trim, T("\ta\t")));                        // U+0020 only
        Assert.Equal("a  ", Str(F.LTrim, T("  a  ")));
        Assert.Equal("  a", Str(F.RTrim, T("  a  ")));
        Assert.Equal("   ", Str(F.Space, L(3)));
        Assert.Equal("", Str(F.Space, L(0)));
        Assert.Equal(65536, Str(F.Space, L(65536)).Length);
        Error(14, () => Call(F.Space, L(65537)));
        Error(5, () => Call(F.Space, L(-1)));
        Assert.Equal("aaa", Str(F.StringOfString, L(3), T("ab")));
        Assert.Equal(Smile + Smile, Str(F.StringOfString, L(2), T(Smile + "x")));
        Assert.Equal(65536, Lng(F.Len, T(Str(F.StringOfString, L(65536), T(Smile)))));
        Error(14, () => Call(F.StringOfString, L(65537), T("a")));
        Error(5, () => Call(F.StringOfString, L(1), T("")));
        Error(5, () => Call(F.StringOfString, L(-1), T("a")));
        Assert.Equal("AA", Str(F.StringOfCode, L(2), L(65)));
        Assert.Equal(Smile + Smile, Str(F.StringOfCode, L(2), L(0x1F600)));
        Assert.Equal("", Str(F.StringOfCode, L(0), L(65)));
        Error(5, () => Call(F.StringOfCode, L(1), L(0xD800)));
        Error(5, () => Call(F.StringOfCode, L(1), L(0x110000)));
        Error(5, () => Call(F.StringOfCode, L(-1), L(65)));
    }

    [Fact]
    public void ReplaceFollowsVb6()
    {
        Assert.Equal("aXcaXc", Str(F.Replace, T("abcabc"), T("b"), T("X"), L(1), L(-1)));
        Assert.Equal("caXc", Str(F.Replace, T("abcabc"), T("b"), T("X"), L(3), L(-1)));       // the result begins at start
        Assert.Equal("aXcabc", Str(F.Replace, T("abcabc"), T("b"), T("X"), L(1), L(1)));
        Assert.Equal("bcabc", Str(F.Replace, T("abcabc"), T(""), T("X"), L(2), L(-1)));
        Assert.Equal("abcabc", Str(F.Replace, T("abcabc"), T("b"), T("X"), L(1), L(0)));
        Assert.Equal("", Str(F.Replace, T("abc"), T("b"), T("X"), L(4), L(-1)));
        Assert.Equal("ba", Str(F.Replace, T("aaa"), T("aa"), T("b"), L(1), L(-1)));            // non-overlapping, left to right
        Assert.Equal("a" + Smile + "c", Str(F.Replace, T("abc"), T("b"), T(Smile), L(1), L(-1)));
        Assert.Equal("x", Str(F.Replace, T(Smile + "x"), T(Smile), T(""), L(1), L(-1)));
        Error(5, () => Call(F.Replace, T("abc"), T("b"), T("X"), L(0), L(-1)));
        Error(5, () => Call(F.Replace, T("abc"), T("b"), T("X"), L(1), L(-2)));
        Error(14, () => Call(F.Replace, T(new string('a', 40000)), T("a"), T("bb"), L(1), L(-1)));
        Assert.Equal(65536, Str(F.Replace, T(new string('a', 32768)), T("a"), T("bb"), L(1), L(-1)).Length);
    }

    [Fact]
    public void AscAndChrUseCodePoints()
    {
        Assert.Equal(65, Lng(F.Asc, T("ABC")));
        Assert.Equal(0x1F600, Lng(F.Asc, T(Smile + "a")));
        Assert.Equal(0, Lng(F.Asc, T("\0")));
        Error(5, () => Call(F.Asc, T("")));
        Assert.Equal("A", Str(F.Chr, L(65)));
        Assert.Equal("\0", Str(F.Chr, L(0)));
        Assert.Equal("\U0010FFFF", Str(F.Chr, L(0x10FFFF)));
        Assert.Equal("￾", Str(F.Chr, L(0xFFFE)));
        Error(5, () => Call(F.Chr, L(-1)));
        Error(5, () => Call(F.Chr, L(0xDC00)));
        Error(5, () => Call(F.Chr, L(0x110000)));
    }

    [Fact]
    public void AbsSgnIntFixKeepTheirTypes()
    {
        Error(6, () => Call(F.Abs, I(-32768)));
        Error(6, () => Call(F.Abs, L(int.MinValue)));
        Same(I(32767), Call(F.Abs, I(-32767)));
        Same(B(5), Call(F.Abs, B(5)));
        Same(D(0.0), Call(F.Abs, D(-0.0)));
        Same(S(1.5f), Call(F.Abs, S(-1.5f)));
        Same(I(0), Call(F.Sgn, D(-0.0)));
        Same(I(-1), Call(F.Sgn, L(-5)));
        Same(I(1), Call(F.Sgn, S(float.Epsilon)));
        Same(I(0), Call(F.Sgn, B(0)));
        Same(D(-100), Call(F.Int, D(-99.8)));
        Same(D(-99), Call(F.Fix, D(-99.8)));
        Same(S(-1f), Call(F.Int, S(-0.5f)));
        Same(D(-0.0), Call(F.Fix, D(-0.5)));
        Same(D(-0.0), Call(F.Int, D(-0.0)));
        Same(I(5), Call(F.Int, I(5)));
        Same(L(-7), Call(F.Fix, L(-7)));
        Same(D(1e300), Call(F.Int, D(1e300)));
        Same(D(4503599627370495), Call(F.Int, D(4503599627370495.5)));
    }

    [Fact]
    public void RoundIsExactOnTheBinaryValue()
    {
        Same(D(2), Call(F.Round, D(2.5), L(0)));
        Same(D(4), Call(F.Round, D(3.5), L(0)));
        Same(D(-2), Call(F.Round, D(-2.5), L(0)));
        Same(D(0.12), Call(F.Round, D(0.125), L(2)));
        Same(D(2.67), Call(F.Round, D(2.675), L(2)));                          // 2.675 is stored as 2.67499…
        Same(D(1), Call(F.Round, D(1.005), L(2)));
        Same(D(0.28), Call(F.Round, D(0.285), L(2)));
        Same(D(0.3), Call(F.Round, D(0.1 + 0.2), L(15)));
        Same(D(-0.0), Call(F.Round, D(-0.4), L(0)));                           // a zero result keeps the sign of x
        Same(D(0.0), Call(F.Round, D(4.9406564584124654E-324), L(15)));
        Same(D(double.MaxValue), Call(F.Round, D(double.MaxValue), L(15)));
        Same(D(1e300), Call(F.Round, D(1e300), L(15)));
        Same(D(123456.123457), Call(F.Round, D(123456.1234567), L(6)));
        Same(I(7), Call(F.Round, I(7), L(3)));
        Same(S(2f), Call(F.Round, S(2.5f), L(0)));
        Same(S(0.12f), Call(F.Round, S(0.125f), L(2)));
        Same(S(0.1f), Call(F.Round, S(0.1f), L(7)));
        Error(5, () => Call(F.Round, D(1), L(16)));
        Error(5, () => Call(F.Round, D(1), L(-1)));
        Error(5, () => Call(F.Round, L(1), L(16)));
    }

    [Fact]
    public void ArgumentCountsAreContracts()
    {
        Assert.Throws<ArgumentException>(() => Call(F.Len));
        Assert.Throws<ArgumentException>(() => Call(F.Mid, T("a")));
        Assert.Throws<InvalidOperationException>(() => Call(F.Len, L(1)));
    }

    // ── §11.5 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    static JsonElement RandomVectors() => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "RandomVectors.json"))).RootElement.GetProperty("random");

    [Fact]
    public void TheGeneratorIsTheRuntimeGenerator()
    {
        var v = RandomVectors();
        ulong state = 0;
        foreach (var expected in v.GetProperty("splitmix64FromZero").EnumerateArray())
            Assert.Equal(ulong.Parse(expected.GetString()!, System.Globalization.CultureInfo.InvariantCulture), ScriptRandom.SplitMix64(ref state));
        foreach (var seed in v.GetProperty("seeds").EnumerateArray())
        {
            long s = long.Parse(seed.GetProperty("seed").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            var g = new ScriptRandom(s);
            var st = g.State;
            Assert.Equal(seed.GetProperty("state").EnumerateArray().Select(e => e.GetUInt32()), new[] { st.Item1, st.Item2, st.Item3, st.Item4 });
            var words = seed.GetProperty("nextUInt32").EnumerateArray().Select(e => e.GetUInt32()).ToList();
            Assert.Equal(words, Enumerable.Range(0, words.Count).Select(_ => g.NextUInt32()));
            g.Reseed(s);                                                    // Randomize seed restarts the same sequence
            foreach (uint u in words) Same(S((u >> 8) / 16777216f), g.NextSingle());
        }
    }

    /// <summary>§11.5 <c>Int(Rnd * n)</c>: the Single product (Single × Integer is Single, §6.3) never reaches n, so the result is
    /// in 0 … n − 1 for every one of the 2^24 values of <c>Rnd</c>; every bucket stays within 2 of 2^24 ÷ n. The specification's
    /// sentence that the rounding "never crosses an integer boundary" is false (reported): from n = 6 on, a few products round up to
    /// the next integer, e.g. m = 13,981,013: 6m ÷ 2^24 = 4.99999988… rounds to the Single 5.</summary>
    [Fact]
    public void IntOfRndTimesSmallIntegersStaysInRangeAndNearlyUniform()
    {
        foreach (int n in new[] { 1, 2, 3, 6, 7, 10, 37, 100 })
        {
            var counts = new long[n + 1];
            for (int m = 0; m < 1 << 24; m++)
            {
                float product = (float)((double)(m / 16777216f) * n);          // ScriptOperators.Arithmetic for Single operands
                counts[(int)MathF.Floor(product)]++;
            }
            Assert.Equal(0, counts[n]);
            Assert.All(counts[..n], c => Assert.True(Math.Abs(c - 16777216.0 / n) < 2, $"n = {n}: {c}"));
        }
        // The counterexample to "never crosses an integer boundary".
        Same(S(5f), ScriptOperators.Arithmetic(ScriptBinaryOperator.Multiply, S(13981013 / 16777216f), S(6)));
        Same(S(5.9999995f), ScriptOperators.Arithmetic(ScriptBinaryOperator.Multiply, S(16777215 / 16777216f), S(6)));
    }

    [Fact]
    public void RndIsASingleInTheUnitIntervalWith24Bits()
    {
        var g = new ScriptRandom(0);
        // seed 0: first words 3737715805, 2584255861 (Runtime.md §3)
        Same(S((3737715805u >> 8) / 16777216f), g.NextSingle());
        Same(S((2584255861u >> 8) / 16777216f), g.NextSingle());
        for (int i = 0; i < 10000; i++)
        {
            float r = g.NextSingle().AsSingle;
            Assert.True(r is >= 0f and < 1f);
            Assert.Equal(r, (float)Math.Round(r * 16777216.0) / 16777216f);
        }
        var a = new ScriptRandom(-1);
        var b = new ScriptRandom(42);
        b.Reseed(-1);
        for (int i = 0; i < 100; i++) Same(a.NextSingle(), b.NextSingle());
    }
}
