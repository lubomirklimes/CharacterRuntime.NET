using System.Numerics;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Values.V;
using Op = CharacterRuntime.Script.Values.ScriptBinaryOperator;

namespace CharacterRuntime.Script.Tests.Values;

/// <summary>CharacterScript.md §6.3–§6.6.</summary>
public sealed class OperatorTests
{
    static ScriptValue A(Op op, ScriptValue a, ScriptValue b) => ScriptOperators.Arithmetic(op, a, b);

    [Fact]
    public void IntegerArithmeticIsExactAndRangeChecked()
    {
        Same(I(32767), A(Op.Add, I(32766), I(1)));
        Error(6, () => A(Op.Add, I(32767), I(1)));
        Error(6, () => A(Op.Multiply, I(200), I(200)));                 // §6.3: Integer × Integer is Integer (intermediate overflow)
        Same(I(-32768), A(Op.Subtract, I(-32767), I(1)));
        Error(6, () => A(Op.Subtract, I(-32768), I(1)));
        Same(L(int.MaxValue), A(Op.Add, L(int.MaxValue - 1), L(1)));
        Error(6, () => A(Op.Add, L(int.MaxValue), L(1)));
        Error(6, () => A(Op.Multiply, L(65536), L(32768)));
        Same(L(int.MinValue), A(Op.Multiply, L(65536), L(-32768)));
        Error(6, () => A(Op.Multiply, L(int.MinValue), L(-1)));
        Same(B(255), A(Op.Add, B(254), B(1)));
        Error(6, () => A(Op.Add, B(255), B(1)));
        Error(6, () => A(Op.Subtract, B(1), B(2)));                     // Byte arithmetic is unsigned
        Same(B(0), A(Op.Subtract, B(2), B(2)));
        Error(6, () => A(Op.Multiply, B(16), B(16)));
    }

    [Fact]
    public void IntegerDivisionTruncatesAndModTakesTheSignOfTheDividend()
    {
        Same(I(3), A(Op.IntegerDivide, I(7), I(2)));
        Same(I(-3), A(Op.IntegerDivide, I(-7), I(2)));
        Same(I(-3), A(Op.IntegerDivide, I(7), I(-2)));
        Same(I(-1), A(Op.Modulo, I(-7), I(3)));
        Same(I(1), A(Op.Modulo, I(7), I(-3)));
        Same(L(0), A(Op.Modulo, L(int.MinValue), L(-1)));
        Error(6, () => A(Op.IntegerDivide, L(int.MinValue), L(-1)));    // -2147483648 \ -1
        Error(6, () => A(Op.IntegerDivide, I(short.MinValue), I(-1)));
        Error(11, () => A(Op.IntegerDivide, L(5), L(0)));
        Error(11, () => A(Op.Modulo, B(5), B(0)));
        Error(11, () => A(Op.Modulo, I(0), I(0)));
        Same(B(2), A(Op.IntegerDivide, B(255), B(100)));
        Same(B(55), A(Op.Modulo, B(255), B(100)));
        // 7.5 \ 2 = 4 and 19 Mod 6.7 = 5: the binder converts the operands with Banker's rounding first (§6.3).
        Same(L(4), A(Op.IntegerDivide, ScriptConversions.ToNumeric(D(7.5), ScriptScalarType.Long), L(2)));
        Same(L(5), A(Op.Modulo, L(19), ScriptConversions.ToNumeric(D(6.7), ScriptScalarType.Long)));
    }

    [Fact]
    public void DivisionByZeroRules()
    {
        Error(11, () => A(Op.Divide, D(1), D(0)));
        Error(11, () => A(Op.Divide, D(-1), D(-0.0)));
        Error(6, () => A(Op.Divide, D(0), D(0)));                        // 0 / 0 (VB6 [U])
        Error(6, () => A(Op.Divide, D(-0.0), D(0)));
        Error(11, () => A(Op.Divide, S(1), S(0)));
        Error(6, () => A(Op.Divide, S(0), S(-0f)));
        Same(D(3.5), A(Op.Divide, D(7), D(2)));
        Same(D(-0.0), A(Op.Divide, D(0), D(-5)));
    }

    [Fact]
    public void FloatingResultsOverflowToErrorAndUnderflowSilently()
    {
        Error(6, () => A(Op.Multiply, D(1e308), D(10)));
        Error(6, () => A(Op.Add, D(double.MaxValue), D(double.MaxValue)));
        Error(6, () => A(Op.Divide, D(1e300), D(1e-300)));
        Error(6, () => A(Op.Multiply, S(3e38f), S(2)));
        Error(6, () => A(Op.Divide, S(1), S(1e-45f)));
        Same(D(4.9406564584124654E-324), A(Op.Divide, D(double.Epsilon), D(1.5)));    // rounds to the smallest subnormal
        Same(D(0), A(Op.Multiply, D(1e-200), D(1e-200)));
        Same(D(-0.0), A(Op.Multiply, D(-1e-200), D(1e-200)));
        Same(S(0), A(Op.Multiply, S(1e-30f), S(1e-30f)));
        Same(S(float.Epsilon * 2), A(Op.Divide, S(float.Epsilon * 3), S(2)));        // 1.5 × the smallest subnormal: tie, to even
        Same(D(-0.0), A(Op.Add, D(-0.0), D(-0.0)));
        Same(D(0.0), A(Op.Add, D(-0.0), D(0.0)));
        Same(D(0.30000000000000004), A(Op.Add, D(0.1), D(0.2)));
        // The largest finite Single plus half an ulp rounds to infinity: error 6.
        Error(6, () => A(Op.Add, S(float.MaxValue), S(1.0141205e31f)));
        Same(S(float.MaxValue), A(Op.Add, S(float.MaxValue), S(1e31f)));
    }

    /// <summary>§6.3 claim: rounding the binary64 result of + − × ÷ (and √) of two binary32 values once to binary32 gives the
    /// correctly rounded binary32 value of the exact result. Checked against exact rational arithmetic on random operands, including
    /// subnormal, tie-prone and overflowing results.</summary>
    [Fact]
    public void SingleArithmeticIsTheCorrectlyRoundedExactResult()
    {
        var rng = new Random(20261202);
        int checkedCount = 0;
        for (int i = 0; i < 40000; i++)
        {
            float a = RandomSingle(rng, i), b = RandomSingle(rng, i + 1);
            foreach (var op in new[] { Op.Add, Op.Subtract, Op.Multiply, Op.Divide })
            {
                if (op == Op.Divide && b == 0) continue;
                var (an, ad, aNeg) = ExactReal.ToRational(a);
                var (bn, bd, bNeg) = ExactReal.ToRational(b);
                BigInteger x = aNeg ? -an : an, y = bNeg ? -bn : bn;
                BigInteger num, den;
                switch (op)
                {
                    case Op.Add: num = x * bd + y * ad; den = ad * bd; break;
                    case Op.Subtract: num = x * bd - y * ad; den = ad * bd; break;
                    case Op.Multiply: num = x * y; den = ad * bd; break;
                    default: num = x * bd; den = ad * y; break;
                }
                if (den.Sign < 0) { num = -num; den = -den; }
                if (num.IsZero) continue;                                      // the sign of zero is IEEE's, not part of the claim
                float exact = ExactReal.ToSingle(BigInteger.Abs(num), den, num.Sign < 0);
                float viaDouble = (float)(op switch { Op.Add => (double)a + b, Op.Subtract => (double)a - b, Op.Multiply => (double)a * b, _ => (double)a / b });
                Assert.Equal(Bits(exact), Bits(viaDouble));
                if (float.IsFinite(exact)) Same(S(exact), A(op, S(a), S(b)));
                else Error(6, () => A(op, S(a), S(b)));
                checkedCount++;
            }
            if (a > 0)
            {
                float root = (float)Math.Sqrt(a);                               // √ via binary64, rounded once
                // root is correct iff (root − ½ulp)² < a < (root + ½ulp)² (ties cannot occur for square roots of binary32 values).
                var (rn, rd, _) = ExactReal.ToRational(root);
                float up = MathF.BitIncrement(root), down = MathF.BitDecrement(root);
                var (un, ud, _) = ExactReal.ToRational(up);
                var (dn, dd, _) = ExactReal.ToRational(down);
                var (an, ad, _) = ExactReal.ToRational(a);
                // midpoints m = (r + neighbour) / 2: compare m² with a exactly.
                BigInteger hiN = rn * ud + un * rd, hiD = 2 * rd * ud, loN = rn * dd + dn * rd, loD = 2 * rd * dd;
                Assert.True(loN * loN * ad < an * loD * loD || root == float.Epsilon);
                Assert.True(an * hiD * hiD < hiN * hiN * ad);
            }
        }
        Assert.True(checkedCount > 100000);
    }

    static float RandomSingle(Random rng, int i)
    {
        switch (i % 5)
        {
            case 0: return BitConverter.Int32BitsToSingle(rng.Next() & 0x7F7FFFFF) * (rng.Next(2) == 0 ? 1 : -1);   // any finite
            case 1: return BitConverter.Int32BitsToSingle(rng.Next(0x00000001, 0x01000000)) * (rng.Next(2) == 0 ? 1 : -1); // tiny
            case 2: return (float)rng.Next(-100000, 100000) / (1 << rng.Next(0, 20));
            case 3: return BitConverter.Int32BitsToSingle(0x3F800000 + rng.Next(0, 1 << 23));                        // [1, 2)
            default: return BitConverter.Int32BitsToSingle(rng.Next(0x7E000000, 0x7F7FFFFF));                        // huge
        }
    }

    [Fact]
    public void PowerFollowsTheSpecialCasesAndFdlibm()
    {
        static ScriptValue P(double a, double b) => ScriptOperators.Power(D(a), D(b));
        Same(D(1), P(0, 0));
        Same(D(1), P(-5, -0.0));
        Same(D(0), P(0, 3));
        Same(D(-0.0), P(-0.0, 3));                                       // fdlibm: −0 ^ odd integer = −0
        Same(D(0), P(-0.0, 2));
        Same(D(0), P(0, 0.5));
        Error(5, () => P(0, -1));
        Error(5, () => P(-0.0, -2));
        Error(5, () => P(-8, 1.0 / 3));
        Error(5, () => P(-2, 0.5));
        Same(D(-8), P(-2, 3));
        Same(D(16), P(-2, 4));
        Same(D(-0.125), P(-2, -3));
        Same(D(1024), P(2, 10));
        Same(D(1E+15), P(10, 15));
        Same(D(4.9406564584124654E-324), P(2, -1074));
        Same(D(0), P(2, -1076));                                          // underflow: no error
        Error(6, () => P(2, 1024));
        Error(6, () => P(-10, 309));
        Error(6, () => P(1e-300, -2));
        Same(D(Fdlibm.Pow(1.5, 0.3)), P(1.5, 0.3));
        Same(D(3), P(9, 0.5));
    }

    [Fact]
    public void NegationKeepsTheTypeAndChecksTheMinimum()
    {
        Same(I(-5), ScriptOperators.Negate(I(5)));
        Same(I(-32767), ScriptOperators.Negate(I(32767)));
        Error(6, () => ScriptOperators.Negate(I(-32768)));
        Error(6, () => ScriptOperators.Negate(L(int.MinValue)));
        Same(L(-int.MaxValue), ScriptOperators.Negate(L(int.MaxValue)));
        Same(S(-0f), ScriptOperators.Negate(S(0)));
        Same(D(-0.0), ScriptOperators.Negate(D(0)));
        Same(D(5e-324), ScriptOperators.Negate(D(-5e-324)));
        Assert.Throws<ArgumentException>(() => ScriptOperators.Negate(B(1)));    // the binder widens Byte to Integer
    }

    [Fact]
    public void ConcatenationIsLimitedTo65536Scalars()
    {
        Same(T("ab"), ScriptOperators.Concatenate(T("a"), T("b")));
        string half = new('x', 32768);
        Assert.Equal(65536, ScriptOperators.Concatenate(T(half), T(half)).AsString.Length);
        Error(14, () => ScriptOperators.Concatenate(T(half), T(half + "y")));
        // Scalars, not UTF-16 units: 65,536 supplementary scalars are 131,072 code units and still fit.
        string emoji = string.Concat(Enumerable.Repeat("\U0001F600", 32768));
        Assert.Equal(131072, ScriptOperators.Concatenate(T(emoji), T(emoji)).AsString.Length);
        Error(14, () => ScriptOperators.Concatenate(T(emoji + "a"), T(emoji)));
    }

    [Fact]
    public void ComparisonsAreExact()
    {
        static bool C(Op op, ScriptValue a, ScriptValue b) => ScriptOperators.Compare(op, a, b).AsBoolean;
        Assert.True(C(Op.Equal, D(-0.0), D(0)));
        Assert.False(C(Op.Less, D(-0.0), D(0)));
        Assert.False(C(Op.Equal, D(ScriptConversions.ToNumeric(D(0.1), ScriptScalarType.Single).NumericValue), D(0.1)));   // CSng(0.1) = 0.1 is False
        Assert.True(C(Op.Less, D(0.1), D(ScriptConversions.ToNumeric(D(0.1), ScriptScalarType.Single).NumericValue)));
        Assert.True(C(Op.Equal, L(16777217), D(16777217)));
        Assert.True(C(Op.Greater, D(5e-324), D(0)));
        Assert.True(C(Op.LessOrEqual, D(-1.7976931348623157E308), D(-1.7976931348623157E308)));
        Assert.True(C(Op.GreaterOrEqual, D(2), D(1)));
        Assert.True(C(Op.NotEqual, D(1), D(2)));
        // Strings: by scalar value; a proper prefix is smaller; U+10000 > U+FFFF although its UTF-16 code units are smaller.
        Assert.True(C(Op.Less, T("ab"), T("abc")));
        Assert.True(C(Op.Less, T(""), T("a")));
        Assert.True(C(Op.Less, T("B"), T("a")));
        Assert.True(C(Op.Greater, T("\U00010000"), T("￿")));
        Assert.True(C(Op.Less, T(""), T("\U0001F600")));
        Assert.True(C(Op.Equal, T("\U0001F600x"), T("\U0001F600x")));
        Assert.True(C(Op.Equal, Bool(true), Bool(true)));
        Assert.True(C(Op.NotEqual, Bool(true), Bool(false)));
        Assert.Throws<ArgumentException>(() => C(Op.Less, Bool(true), Bool(false)));
        Assert.Throws<ArgumentException>(() => C(Op.Equal, Bool(true), L(-1)));
    }

    [Fact]
    public void LogicalOperatorsAreBitwiseInTheOperandType()
    {
        static ScriptValue G(Op op, ScriptValue a, ScriptValue b) => ScriptOperators.Logical(op, a, b);
        Same(Bool(false), G(Op.And, Bool(true), Bool(false)));
        Same(Bool(true), G(Op.Or, Bool(true), Bool(false)));
        Same(Bool(true), G(Op.Xor, Bool(true), Bool(false)));
        Same(Bool(false), G(Op.Eqv, Bool(true), Bool(false)));
        Same(Bool(true), G(Op.Imp, Bool(false), Bool(false)));
        Same(Bool(false), G(Op.Imp, Bool(true), Bool(false)));
        Same(B(0x0F), G(Op.And, B(0xFF), B(0x0F)));
        Same(B(0x0F), G(Op.Eqv, B(0xFF), B(0x0F)));                     // ~(a ^ b) within 8 bits
        Same(B(0xFF), G(Op.Eqv, B(0x0F), B(0x0F)));
        Same(B(0x0F), G(Op.Imp, B(0xF0), B(0x0F)));
        Same(I(-1), G(Op.Or, I(-32768), I(32767)));
        Same(I(-6), G(Op.Eqv, I(5), I(0)));
        Same(L(int.MinValue), G(Op.And, L(int.MinValue), L(-1)));
        Same(L(-1), G(Op.Imp, L(0), L(0)));
        Same(L(6), G(Op.Xor, L(5), L(3)));
        Assert.Throws<ArgumentException>(() => G(Op.And, L(1), I(1)));
    }

    [Fact]
    public void NotFollowsVb6()
    {
        Same(I(-11), ScriptOperators.Not(I(10)));
        Same(B(245), ScriptOperators.Not(B(10)));
        Same(B(0), ScriptOperators.Not(B(255)));
        Same(I(32767), ScriptOperators.Not(I(-32768)));
        Same(L(int.MinValue), ScriptOperators.Not(L(int.MaxValue)));
        Same(Bool(false), ScriptOperators.Not(Bool(true)));
    }

    [Fact]
    public void OperandsOfTheWrongTypeAreContractViolations()
    {
        Assert.Throws<ArgumentException>(() => A(Op.Add, I(1), L(1)));
        Assert.Throws<ArgumentException>(() => A(Op.Divide, L(1), L(1)));
        Assert.Throws<ArgumentException>(() => A(Op.Modulo, D(1), D(1)));
        Assert.Throws<ArgumentException>(() => ScriptOperators.Power(L(2), D(1)));
    }
}
