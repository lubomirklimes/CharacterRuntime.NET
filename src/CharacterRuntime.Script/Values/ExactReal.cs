using System.Numerics;

namespace CharacterRuntime.Script.Values;

/// <summary>Exact arithmetic on binary floating-point values (CharacterScript.md §6.9 class 1): decomposition of a binary32/binary64
/// value into an integer times a power of two, and correctly rounded conversion of an exact non-negative rational to binary32 or
/// binary64 (round to nearest, ties to even, with gradual underflow). Used by parsing (§4.2, §11.2), formatting (§11.3) and
/// <c>Round</c> (§11.4); never platform formatting or parsing.</summary>
internal static class ExactReal
{
    /// <summary>The IEEE formats: precision in bits, the exponent of the smallest subnormal ulp, the largest ulp exponent of a
    /// finite value.</summary>
    internal readonly record struct Format(int Precision, int MinUlpExponent, int MaxUlpExponent)
    {
        public static readonly Format Binary64 = new(53, -1074, 971);
        public static readonly Format Binary32 = new(24, -149, 104);
    }

    /// <summary>|x| = mantissa × 2^exponent for a finite double (mantissa 0 for ±0).</summary>
    public static (ulong Mantissa, int Exponent, bool Negative) Decompose(double x)
    {
        long bits = BitConverter.DoubleToInt64Bits(x);
        int biased = (int)((bits >> 52) & 0x7FF);
        ulong fraction = (ulong)bits & 0xFFFFFFFFFFFFFUL;
        if (biased == 0x7FF) throw new ArgumentOutOfRangeException(nameof(x), "Script values are finite.");
        return biased == 0 ? (fraction, -1074, bits < 0) : (fraction | (1UL << 52), biased - 1075, bits < 0);
    }

    /// <summary>The exact value of a finite double as the fraction numerator / denominator (denominator a power of two).</summary>
    public static (BigInteger Numerator, BigInteger Denominator, bool Negative) ToRational(double x)
    {
        var (m, e, negative) = Decompose(x);
        return e >= 0 ? (new BigInteger(m) << e, BigInteger.One, negative) : (new BigInteger(m), BigInteger.One << -e, negative);
    }

    /// <summary>Rounds numerator / denominator (numerator ≥ 0, denominator &gt; 0) to the format: returns the integer significand q
    /// (&lt; 2^precision) and exponent e with the rounded value q × 2^e, or <c>Overflow</c> when the rounded value exceeds the largest
    /// finite value (it rounds to infinity).</summary>
    public static (BigInteger Significand, int Exponent, bool Overflow) Round(BigInteger numerator, BigInteger denominator, Format format)
    {
        if (numerator.IsZero) return (BigInteger.Zero, 0, false);
        int p = format.Precision;
        long estimate = numerator.GetBitLength() - denominator.GetBitLength() - p;
        if (estimate > format.MaxUlpExponent + 2) return (BigInteger.Zero, 0, true);
        if (estimate < format.MinUlpExponent - 2) estimate = format.MinUlpExponent - 2;   // far below: becomes a subnormal ulp below
        int e = (int)estimate;
        var limit = BigInteger.One << p;
        BigInteger q = Quotient(numerator, denominator, e, out _);
        if (q >= limit) { e++; }
        else if (q < (limit >> 1) && e > format.MinUlpExponent) { e--; }
        if (e < format.MinUlpExponent) e = format.MinUlpExponent;
        q = Quotient(numerator, denominator, e, out int comparison);
        if (comparison > 0 || (comparison == 0 && !q.IsEven)) q += 1;
        if (q == limit) { q >>= 1; e++; }
        if (e > format.MaxUlpExponent) return (BigInteger.Zero, 0, true);
        return (q, e, false);
    }

    /// <summary>floor(n / (d × 2^e)) and the comparison of the remainder with half the divisor (−1, 0, 1).</summary>
    static BigInteger Quotient(BigInteger n, BigInteger d, int e, out int halfComparison)
    {
        if (e >= 0) d <<= e; else n <<= -e;
        var q = BigInteger.DivRem(n, d, out var r);
        halfComparison = (r << 1).CompareTo(d);
        return q;
    }

    /// <summary>The double nearest to ± numerator / denominator (ties to even); infinite when it rounds beyond the largest finite
    /// double. A zero result keeps the sign.</summary>
    public static double ToDouble(BigInteger numerator, BigInteger denominator, bool negative)
    {
        var (q, e, overflow) = Round(numerator, denominator, Format.Binary64);
        double magnitude;
        if (overflow) magnitude = double.PositiveInfinity;
        else if (q.IsZero) magnitude = 0.0;
        else
        {
            ulong significand = (ulong)q;
            magnitude = significand < (1UL << 52)
                ? BitConverter.Int64BitsToDouble((long)significand)                                    // subnormal: e = −1074
                : BitConverter.Int64BitsToDouble(((long)(e + 1075) << 52) | (long)(significand & 0xFFFFFFFFFFFFFUL));
        }
        return negative ? -magnitude : magnitude;
    }

    /// <summary>The binary32 value nearest to ± numerator / denominator (ties to even); infinite when it rounds beyond the largest
    /// finite Single. A zero result keeps the sign.</summary>
    public static float ToSingle(BigInteger numerator, BigInteger denominator, bool negative)
    {
        var (q, e, overflow) = Round(numerator, denominator, Format.Binary32);
        float magnitude;
        if (overflow) magnitude = float.PositiveInfinity;
        else if (q.IsZero) magnitude = 0f;
        else
        {
            uint significand = (uint)q;
            magnitude = significand < (1U << 23)
                ? BitConverter.Int32BitsToSingle((int)significand)
                : BitConverter.Int32BitsToSingle(((e + 150) << 23) | (int)(significand & 0x7FFFFFU));
        }
        return negative ? -magnitude : magnitude;
    }

    static readonly BigInteger[] SmallPowersOfTen = Enumerable.Range(0, 32).Select(i => BigInteger.Pow(10, i)).ToArray();

    /// <summary>10^n (n ≥ 0).</summary>
    public static BigInteger PowerOfTen(int n) => n < SmallPowersOfTen.Length ? SmallPowersOfTen[n] : BigInteger.Pow(10, n);
}
