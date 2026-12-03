// A faithful C# translation of parts of fdlibm 5.3 (netlib, https://www.netlib.org/fdlibm/): s_sin.c, s_cos.c, s_tan.c, k_sin.c,
// k_cos.c, k_tan.c, e_rem_pio2.c (the paths without __kernel_rem_pio2: high word <= 0x413921fb, |x| < 1,647,100), s_atan.c, e_log.c, e_exp.c, e_pow.c, s_scalbn.c,
// s_copysign.c, s_fabs.c. The original notices, preserved as their licence requires:
//
// ====================================================
// Copyright (C) 1993 by Sun Microsystems, Inc. All rights reserved.
//
// Developed at SunSoft, a Sun Microsystems, Inc. business.
// Permission to use, copy, modify, and distribute this
// software is freely granted, provided that this notice
// is preserved.
// ====================================================
// (s_sin.c, s_cos.c, s_tan.c, k_sin.c, k_cos.c, e_rem_pio2.c, s_atan.c, e_log.c, s_scalbn.c, s_copysign.c, s_fabs.c)
//
// ====================================================
// Copyright (C) 2004 by Sun Microsystems, Inc. All rights reserved.
//
// Permission to use, copy, modify, and distribute this
// software is freely granted, provided that this notice
// is preserved.
// ====================================================
// (e_exp.c, e_pow.c; k_tan.c: "Copyright 2004 Sun Microsystems, Inc.  All Rights Reserved." with the same permission)
//
// Translation rules (CharacterScript.md §6.9, §11.4, decision D-14): every operation is an IEEE 754 binary64 operation with round
// to nearest in the order the C source states it, or exact bit manipulation of the high and low 32-bit words; no fused multiply-add,
// no extended precision, no platform mathematics except the correctly rounded Math.Sqrt (fdlibm's own sqrt is correctly rounded too).
// RyuJIT never contracts a*b+c into a fused multiply-add on its own; vectors/MathVectors.json of the conformance repository (made
// from the original C sources) is reproduced bit for bit by the tests.

namespace CharacterRuntime.Script.Values;

/// <summary>The fdlibm 5.3 port (CharacterScript.md §11.4, decision D-14). Inputs are finite; trigonometric arguments must satisfy
/// a high word ≤ 0x413921fb, i.e. |x| &lt; 1,647,100 (about 2^20·π/2; the language limits them to 500,000).</summary>
internal static class FdlibmPort
{
    // ── word access (fdlibm.h __HI / __LO) ──────────────────────────────────────────────────────────────────────────────────────
    static int Hi(double x) => (int)(BitConverter.DoubleToInt64Bits(x) >> 32);
    static uint Lo(double x) => (uint)BitConverter.DoubleToInt64Bits(x);
    static double WithHi(double x, int hi) => BitConverter.Int64BitsToDouble(((long)hi << 32) | Lo(x));
    static double WithLo(double x, uint lo) => BitConverter.Int64BitsToDouble((BitConverter.DoubleToInt64Bits(x) & unchecked((long)0xFFFFFFFF00000000)) | lo);
    static double FromWords(int hi, uint lo) => BitConverter.Int64BitsToDouble(((long)hi << 32) | lo);
    static double Fabs(double x) => WithHi(x, Hi(x) & 0x7fffffff);
    static double Copysign(double x, double y) => WithHi(x, (Hi(x) & 0x7fffffff) | (Hi(y) & unchecked((int)0x80000000)));

    // ── s_sin.c, s_cos.c, s_tan.c ───────────────────────────────────────────────────────────────────────────────────────────────
    public static double Sin(double x)
    {
        int ix = Hi(x) & 0x7fffffff;
        if (ix <= 0x3fe921fb) return KernelSin(x, 0.0, 0);
        if (ix >= 0x7ff00000) return x - x;
        int n = RemPio2(x, out double y0, out double y1);
        return (n & 3) switch
        {
            0 => KernelSin(y0, y1, 1),
            1 => KernelCos(y0, y1),
            2 => -KernelSin(y0, y1, 1),
            _ => -KernelCos(y0, y1),
        };
    }

    public static double Cos(double x)
    {
        int ix = Hi(x) & 0x7fffffff;
        if (ix <= 0x3fe921fb) return KernelCos(x, 0.0);
        if (ix >= 0x7ff00000) return x - x;
        int n = RemPio2(x, out double y0, out double y1);
        return (n & 3) switch
        {
            0 => KernelCos(y0, y1),
            1 => -KernelSin(y0, y1, 1),
            2 => -KernelCos(y0, y1),
            _ => KernelSin(y0, y1, 1),
        };
    }

    public static double Tan(double x)
    {
        int ix = Hi(x) & 0x7fffffff;
        if (ix <= 0x3fe921fb) return KernelTan(x, 0.0, 1);
        if (ix >= 0x7ff00000) return x - x;
        int n = RemPio2(x, out double y0, out double y1);
        return KernelTan(y0, y1, 1 - ((n & 1) << 1));
    }

    // ── k_sin.c ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    const double Half = 5.00000000000000000000e-01;
    const double S1 = -1.66666666666666324348e-01, S2 = 8.33333333332248946124e-03, S3 = -1.98412698298579493134e-04,
        S4 = 2.75573137070700676789e-06, S5 = -2.50507602534068634195e-08, S6 = 1.58969099521155010221e-10;

    static double KernelSin(double x, double y, int iy)
    {
        int ix = Hi(x) & 0x7fffffff;
        if (ix < 0x3e400000) { if ((int)x == 0) return x; }
        double z = x * x;
        double v = z * x;
        double r = S2 + z * (S3 + z * (S4 + z * (S5 + z * S6)));
        if (iy == 0) return x + v * (S1 + z * r);
        return x - ((z * (Half * y - v * r) - y) - v * S1);
    }

    // ── k_cos.c ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    const double One = 1.00000000000000000000e+00;
    const double C1 = 4.16666666666666019037e-02, C2 = -1.38888888888741095749e-03, C3 = 2.48015872894767294178e-05,
        C4 = -2.75573143513906633035e-07, C5 = 2.08757232129817482790e-09, C6 = -1.13596475577881948265e-11;

    static double KernelCos(double x, double y)
    {
        int ix = Hi(x) & 0x7fffffff;
        if (ix < 0x3e400000) { if ((int)x == 0) return One; }
        double z = x * x;
        double r = z * (C1 + z * (C2 + z * (C3 + z * (C4 + z * (C5 + z * C6)))));
        if (ix < 0x3FD33333) return One - (0.5 * z - (z * r - x * y));
        double qx = ix > 0x3fe90000 ? 0.28125 : FromWords(ix - 0x00200000, 0);
        double hz = 0.5 * z - qx;
        double a = One - qx;
        return a - (hz - (z * r - x * y));
    }

    // ── k_tan.c ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    static readonly double[] T =
    [
        3.33333333333334091986e-01, 1.33333333333201242699e-01, 5.39682539762260521377e-02, 2.18694882948595424599e-02,
        8.86323982359930005737e-03, 3.59207910759131235356e-03, 1.45620945432529025516e-03, 5.88041240820264096874e-04,
        2.46463134818469906812e-04, 7.81794442939557092300e-05, 7.14072491382608190305e-05, -1.85586374855275456654e-05,
        2.59073051863633712884e-05,
    ];
    const double Pio4 = 7.85398163397448278999e-01, Pio4lo = 3.06161699786838301793e-17;

    static double KernelTan(double x, double y, int iy)
    {
        double z, r, v, w, s;
        int hx = Hi(x);
        int ix = hx & 0x7fffffff;
        if (ix < 0x3e300000)
        {
            if ((int)x == 0)
            {
                if (((ix | (int)Lo(x)) | (iy + 1)) == 0) return One / Fabs(x);
                if (iy == 1) return x;
                double a0, t0;
                z = w = x + y;
                z = WithLo(z, 0);
                v = y - (z - x);
                t0 = a0 = -One / w;
                t0 = WithLo(t0, 0);
                s = One + t0 * z;
                return t0 + a0 * (s + t0 * v);
            }
        }
        if (ix >= 0x3FE59428)
        {
            if (hx < 0) { x = -x; y = -y; }
            z = Pio4 - x;
            w = Pio4lo - y;
            x = z + w;
            y = 0.0;
        }
        z = x * x;
        w = z * z;
        r = T[1] + w * (T[3] + w * (T[5] + w * (T[7] + w * (T[9] + w * T[11]))));
        v = z * (T[2] + w * (T[4] + w * (T[6] + w * (T[8] + w * (T[10] + w * T[12])))));
        s = z * x;
        r = y + z * (s * (r + v) + y);
        r += T[0] * s;
        w = x + r;
        if (ix >= 0x3FE59428)
        {
            v = iy;
            return (1 - ((hx >> 30) & 2)) * (v - 2.0 * (x - (w * w / (w + v) - r)));
        }
        if (iy == 1) return w;
        double a, t;
        z = w;
        z = WithLo(z, 0);
        v = r - (z - x);
        t = a = -1.0 / w;
        t = WithLo(t, 0);
        s = 1.0 + t * z;
        return t + a * (s + t * v);
    }

    // ── e_rem_pio2.c (high word <= 0x413921fb: |x| < 1,647,100, about 2^20*pi/2; fdlibm 5.3's comment says 2^19*(pi/2)) ─────────
    static readonly int[] Npio2Hw =
    [
        0x3FF921FB, 0x400921FB, 0x4012D97C, 0x401921FB, 0x401F6A7A, 0x4022D97C, 0x4025FDBB, 0x402921FB, 0x402C463A, 0x402F6A7A,
        0x4031475C, 0x4032D97C, 0x40346B9C, 0x4035FDBB, 0x40378FDB, 0x403921FB, 0x403AB41B, 0x403C463A, 0x403DD85A, 0x403F6A7A,
        0x40407E4C, 0x4041475C, 0x4042106C, 0x4042D97C, 0x4043A28C, 0x40446B9C, 0x404534AC, 0x4045FDBB, 0x4046C6CB, 0x40478FDB,
        0x404858EB, 0x404921FB,
    ];
    const double Invpio2 = 6.36619772367581382433e-01, Pio2_1 = 1.57079632673412561417e+00, Pio2_1t = 6.07710050650619224932e-11,
        Pio2_2 = 6.07710050630396597660e-11, Pio2_2t = 2.02226624879595063154e-21, Pio2_3 = 2.02226624871116645580e-21,
        Pio2_3t = 8.47842766036889956997e-32;

    /// <summary>__ieee754_rem_pio2 for |x| &lt; 1,647,100 (the "medium size" test <c>ix &lt;= 0x413921fb</c>, about 2^20·π/2):
    /// x − n·π/2 = y0 + y1. Larger arguments need __kernel_rem_pio2, which is not part of the language (the callers limit arguments
    /// to 500,000).</summary>
    static int RemPio2(double x, out double y0, out double y1)
    {
        double z, w, t, r, fn;
        int hx = Hi(x);
        int ix = hx & 0x7fffffff;
        if (ix <= 0x3fe921fb) { y0 = x; y1 = 0; return 0; }
        if (ix < 0x4002d97c)
        {
            if (hx > 0)
            {
                z = x - Pio2_1;
                if (ix != 0x3ff921fb) { y0 = z - Pio2_1t; y1 = (z - y0) - Pio2_1t; }
                else { z -= Pio2_2; y0 = z - Pio2_2t; y1 = (z - y0) - Pio2_2t; }
                return 1;
            }
            z = x + Pio2_1;
            if (ix != 0x3ff921fb) { y0 = z + Pio2_1t; y1 = (z - y0) + Pio2_1t; }
            else { z += Pio2_2; y0 = z + Pio2_2t; y1 = (z - y0) + Pio2_2t; }
            return -1;
        }
        if (ix > 0x413921fb) throw new ArgumentOutOfRangeException(nameof(x), "The argument is outside the medium-range reduction (|x| < 1,647,100).");
        t = Fabs(x);
        int n = (int)(t * Invpio2 + Half);
        fn = n;
        r = t - fn * Pio2_1;
        w = fn * Pio2_1t;
        if (n < 32 && ix != Npio2Hw[n - 1])
        {
            y0 = r - w;
        }
        else
        {
            int j = ix >> 20;
            y0 = r - w;
            int i = j - ((Hi(y0) >> 20) & 0x7ff);
            if (i > 16)
            {
                t = r;
                w = fn * Pio2_2;
                r = t - w;
                w = fn * Pio2_2t - ((t - r) - w);
                y0 = r - w;
                i = j - ((Hi(y0) >> 20) & 0x7ff);
                if (i > 49)
                {
                    t = r;
                    w = fn * Pio2_3;
                    r = t - w;
                    w = fn * Pio2_3t - ((t - r) - w);
                    y0 = r - w;
                }
            }
        }
        y1 = (r - y0) - w;
        if (hx < 0) { y0 = -y0; y1 = -y1; return -n; }
        return n;
    }

    // ── s_atan.c ────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    static readonly double[] AtanHi = [4.63647609000806093515e-01, 7.85398163397448278999e-01, 9.82793723247329054082e-01, 1.57079632679489655800e+00];
    static readonly double[] AtanLo = [2.26987774529616870924e-17, 3.06161699786838301793e-17, 1.39033110312309984516e-17, 6.12323399573676603587e-17];
    static readonly double[] AT =
    [
        3.33333333333329318027e-01, -1.99999999998764832476e-01, 1.42857142725034663711e-01, -1.11111104054623557880e-01,
        9.09088713343650656196e-02, -7.69187620504482999495e-02, 6.66107313738753120669e-02, -5.83357013379057348645e-02,
        4.97687799461593236017e-02, -3.65315727442169155270e-02, 1.62858201153657823623e-02,
    ];
    const double Huge = 1.0e300;

    public static double Atan(double x)
    {
        double w, s1, s2, z;
        int id;
        int hx = Hi(x);
        int ix = hx & 0x7fffffff;
        if (ix >= 0x44100000)
        {
            if (ix > 0x7ff00000 || (ix == 0x7ff00000 && Lo(x) != 0)) return x + x;
            return hx > 0 ? AtanHi[3] + AtanLo[3] : -AtanHi[3] - AtanLo[3];
        }
        if (ix < 0x3fdc0000)
        {
            if (ix < 0x3e200000) { if (Huge + x > One) return x; }
            id = -1;
        }
        else
        {
            x = Fabs(x);
            if (ix < 0x3ff30000)
            {
                if (ix < 0x3fe60000) { id = 0; x = (2.0 * x - One) / (2.0 + x); }
                else { id = 1; x = (x - One) / (x + One); }
            }
            else
            {
                if (ix < 0x40038000) { id = 2; x = (x - 1.5) / (One + 1.5 * x); }
                else { id = 3; x = -1.0 / x; }
            }
        }
        z = x * x;
        w = z * z;
        s1 = z * (AT[0] + w * (AT[2] + w * (AT[4] + w * (AT[6] + w * (AT[8] + w * AT[10])))));
        s2 = w * (AT[1] + w * (AT[3] + w * (AT[5] + w * (AT[7] + w * AT[9]))));
        if (id < 0) return x - x * (s1 + s2);
        z = AtanHi[id] - ((x * (s1 + s2) - AtanLo[id]) - x);
        return hx < 0 ? -z : z;
    }

    // ── e_log.c ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    const double Ln2Hi = 6.93147180369123816490e-01, Ln2Lo = 1.90821492927058770002e-10, Two54 = 1.80143985094819840000e+16,
        Lg1 = 6.666666666666735130e-01, Lg2 = 3.999999999940941908e-01, Lg3 = 2.857142874366239149e-01, Lg4 = 2.222219843214978396e-01,
        Lg5 = 1.818357216161805012e-01, Lg6 = 1.531383769920937332e-01, Lg7 = 1.479819860511658591e-01;
    const double Zero = 0.0;

    public static double Log(double x)
    {
        double hfsq, f, s, z, R, w, t1, t2, dk;
        int k, hx, i, j;
        uint lx;
        hx = Hi(x);
        lx = Lo(x);
        k = 0;
        if (hx < 0x00100000)
        {
            if (((uint)(hx & 0x7fffffff) | lx) == 0) return -Two54 / Zero;
            if (hx < 0) return (x - x) / Zero;
            k -= 54; x *= Two54;
            hx = Hi(x);
        }
        if (hx >= 0x7ff00000) return x + x;
        k += (hx >> 20) - 1023;
        hx &= 0x000fffff;
        i = (hx + 0x95f64) & 0x100000;
        x = WithHi(x, hx | (i ^ 0x3ff00000));
        k += i >> 20;
        f = x - 1.0;
        if ((0x000fffff & (2 + hx)) < 3)
        {
            if (f == Zero)
            {
                if (k == 0) return Zero;
                dk = k;
                return dk * Ln2Hi + dk * Ln2Lo;
            }
            R = f * f * (0.5 - 0.33333333333333333 * f);
            if (k == 0) return f - R;
            dk = k;
            return dk * Ln2Hi - ((R - dk * Ln2Lo) - f);
        }
        s = f / (2.0 + f);
        dk = k;
        z = s * s;
        i = hx - 0x6147a;
        w = z * z;
        j = 0x6b851 - hx;
        t1 = w * (Lg2 + w * (Lg4 + w * Lg6));
        t2 = z * (Lg1 + w * (Lg3 + w * (Lg5 + w * Lg7)));
        i |= j;
        R = t2 + t1;
        if (i > 0)
        {
            hfsq = 0.5 * f * f;
            if (k == 0) return f - (hfsq - s * (hfsq + R));
            return dk * Ln2Hi - ((hfsq - (s * (hfsq + R) + dk * Ln2Lo)) - f);
        }
        if (k == 0) return f - s * (f - R);
        return dk * Ln2Hi - ((s * (f - R) - dk * Ln2Lo) - f);
    }

    // ── e_exp.c ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    static readonly double[] HalF = [0.5, -0.5];
    static readonly double[] Ln2HI = [6.93147180369123816490e-01, -6.93147180369123816490e-01];
    static readonly double[] Ln2LO = [1.90821492927058770002e-10, -1.90821492927058770002e-10];
    const double Twom1000 = 9.33263618503218878990e-302, OThreshold = 7.09782712893383973096e+02, UThreshold = -7.45133219101941108420e+02,
        Invln2 = 1.44269504088896338700e+00, P1 = 1.66666666666666019037e-01, P2 = -2.77777777770155933842e-03,
        P3 = 6.61375632143793436117e-05, P4 = -1.65339022054652515390e-06, P5 = 4.13813679705723846039e-08;

    public static double Exp(double x)
    {
        double y, hi = 0.0, lo = 0.0, c, t;
        int k = 0, xsb;
        uint hx = (uint)Hi(x);
        xsb = (int)((hx >> 31) & 1);
        hx &= 0x7fffffff;
        if (hx >= 0x40862E42)
        {
            if (hx >= 0x7ff00000)
            {
                if (((hx & 0xfffff) | Lo(x)) != 0) return x + x;
                return xsb == 0 ? x : 0.0;
            }
            if (x > OThreshold) return Huge * Huge;
            if (x < UThreshold) return Twom1000 * Twom1000;
        }
        if (hx > 0x3fd62e42)
        {
            if (hx < 0x3FF0A2B2)
            {
                hi = x - Ln2HI[xsb]; lo = Ln2LO[xsb]; k = 1 - xsb - xsb;
            }
            else
            {
                k = (int)(Invln2 * x + HalF[xsb]);
                t = k;
                hi = x - t * Ln2HI[0];
                lo = t * Ln2LO[0];
            }
            x = hi - lo;
        }
        else if (hx < 0x3e300000)
        {
            if (Huge + x > One) return One + x;
        }
        else k = 0;
        t = x * x;
        c = x - t * (P1 + t * (P2 + t * (P3 + t * (P4 + t * P5))));
        if (k == 0) return One - ((x * c) / (c - 2.0) - x);
        y = One - ((lo - (x * c) / (2.0 - c)) - hi);
        if (k >= -1021) return WithHi(y, Hi(y) + (k << 20));
        y = WithHi(y, Hi(y) + ((k + 1000) << 20));
        return y * Twom1000;
    }

    // ── e_pow.c ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    static readonly double[] Bp = [1.0, 1.5];
    static readonly double[] DpH = [0.0, 5.84962487220764160156e-01];
    static readonly double[] DpL = [0.0, 1.35003920212974897128e-08];
    const double Two = 2.0, Two53 = 9007199254740992.0, Tiny = 1.0e-300,
        L1 = 5.99999999999994648725e-01, L2 = 4.28571428578550184252e-01, L3 = 3.33333329818377432918e-01,
        L4 = 2.72728123808534006489e-01, L5 = 2.30660745775561754067e-01, L6 = 2.06975017800338417784e-01,
        Lg2Pow = 6.93147180559945286227e-01, Lg2H = 6.93147182464599609375e-01, Lg2L = -1.90465429995776804525e-09,
        Ovt = 8.0085662595372944372e-0017, Cp = 9.61796693925975554329e-01, CpH = 9.61796700954437255859e-01,
        CpL = -7.02846165095275826516e-09, Ivln2 = 1.44269504088896338700e+00, Ivln2H = 1.44269502162933349609e+00,
        Ivln2L = 1.92596299112661746887e-08;

    public static double Pow(double x, double y)
    {
        double z, ax, zH, zL, pH, pL;
        double y1, t1, t2, r, s, t, u, v, w;
        int i, j, k, yisint, n;
        int hx, hy, ix, iy;
        uint lx, ly;

        hx = Hi(x); lx = Lo(x);
        hy = Hi(y); ly = Lo(y);
        ix = hx & 0x7fffffff; iy = hy & 0x7fffffff;

        if (((uint)iy | ly) == 0) return One;

        if (ix > 0x7ff00000 || ((ix == 0x7ff00000) && (lx != 0)) || iy > 0x7ff00000 || ((iy == 0x7ff00000) && (ly != 0)))
            return x + y;

        yisint = 0;
        if (hx < 0)
        {
            if (iy >= 0x43400000) yisint = 2;
            else if (iy >= 0x3ff00000)
            {
                k = (iy >> 20) - 0x3ff;
                if (k > 20)
                {
                    j = (int)(ly >> (52 - k));
                    if (((uint)j << (52 - k)) == ly) yisint = 2 - (j & 1);
                }
                else if (ly == 0)
                {
                    j = iy >> (20 - k);
                    if ((j << (20 - k)) == iy) yisint = 2 - (j & 1);
                }
            }
        }

        if (ly == 0)
        {
            if (iy == 0x7ff00000)
            {
                if (((ix - 0x3ff00000) | (int)lx) == 0) return y - y;
                if (ix >= 0x3ff00000) return hy >= 0 ? y : Zero;
                return hy < 0 ? -y : Zero;
            }
            if (iy == 0x3ff00000) return hy < 0 ? One / x : x;
            if (hy == 0x40000000) return x * x;
            if (hy == 0x3fe00000)
            {
                if (hx >= 0) return Math.Sqrt(x);
            }
        }

        ax = Fabs(x);
        if (lx == 0)
        {
            if (ix == 0x7ff00000 || ix == 0 || ix == 0x3ff00000)
            {
                z = ax;
                if (hy < 0) z = One / z;
                if (hx < 0)
                {
                    if (((ix - 0x3ff00000) | yisint) == 0) z = (z - z) / (z - z);
                    else if (yisint == 1) z = -z;
                }
                return z;
            }
        }

        n = (hx >> 31) + 1;

        if ((n | yisint) == 0) return (x - x) / (x - x);

        s = One;
        if ((n | (yisint - 1)) == 0) s = -One;

        if (iy > 0x41e00000)
        {
            if (iy > 0x43f00000)
            {
                if (ix <= 0x3fefffff) return hy < 0 ? Huge * Huge : Tiny * Tiny;
                if (ix >= 0x3ff00000) return hy > 0 ? Huge * Huge : Tiny * Tiny;
            }
            if (ix < 0x3fefffff) return hy < 0 ? s * Huge * Huge : s * Tiny * Tiny;
            if (ix > 0x3ff00000) return hy > 0 ? s * Huge * Huge : s * Tiny * Tiny;
            t = ax - One;
            w = (t * t) * (0.5 - t * (0.3333333333333333333333 - t * 0.25));
            u = Ivln2H * t;
            v = t * Ivln2L - w * Ivln2;
            t1 = u + v;
            t1 = WithLo(t1, 0);
            t2 = v - (t1 - u);
        }
        else
        {
            double ss, s2, sH, sL, tH, tL;
            n = 0;
            if (ix < 0x00100000) { ax *= Two53; n -= 53; ix = Hi(ax); }
            n += (ix >> 20) - 0x3ff;
            j = ix & 0x000fffff;
            ix = j | 0x3ff00000;
            if (j <= 0x3988E) k = 0;
            else if (j < 0xBB67A) k = 1;
            else { k = 0; n += 1; ix -= 0x00100000; }
            ax = WithHi(ax, ix);

            u = ax - Bp[k];
            v = One / (ax + Bp[k]);
            ss = u * v;
            sH = ss;
            sH = WithLo(sH, 0);
            tH = FromWords(((ix >> 1) | 0x20000000) + 0x00080000 + (k << 18), 0);
            tL = ax - (tH - Bp[k]);
            sL = v * ((u - sH * tH) - sH * tL);
            s2 = ss * ss;
            r = s2 * s2 * (L1 + s2 * (L2 + s2 * (L3 + s2 * (L4 + s2 * (L5 + s2 * L6)))));
            r += sL * (sH + ss);
            s2 = sH * sH;
            tH = 3.0 + s2 + r;
            tH = WithLo(tH, 0);
            tL = r - ((tH - 3.0) - s2);
            u = sH * tH;
            v = sL * tH + tL * ss;
            pH = u + v;
            pH = WithLo(pH, 0);
            pL = v - (pH - u);
            zH = CpH * pH;
            zL = CpL * pH + pL * Cp + DpL[k];
            t = n;
            t1 = ((zH + zL) + DpH[k]) + t;
            t1 = WithLo(t1, 0);
            t2 = zL - (((t1 - t) - DpH[k]) - zH);
        }

        y1 = y;
        y1 = WithLo(y1, 0);
        pL = (y - y1) * t1 + y * t2;
        pH = y1 * t1;
        z = pL + pH;
        j = Hi(z);
        i = (int)Lo(z);
        if (j >= 0x40900000)
        {
            if (((j - 0x40900000) | i) != 0) return s * Huge * Huge;
            if (pL + Ovt > z - pH) return s * Huge * Huge;
        }
        else if ((j & 0x7fffffff) >= 0x4090cc00)
        {
            if (((j - unchecked((int)0xc090cc00)) | i) != 0) return s * Tiny * Tiny;
            if (pL <= z - pH) return s * Tiny * Tiny;
        }

        i = j & 0x7fffffff;
        k = (i >> 20) - 0x3ff;
        n = 0;
        if (i > 0x3fe00000)
        {
            n = j + (0x00100000 >> (k + 1));
            k = ((n & 0x7fffffff) >> 20) - 0x3ff;
            t = FromWords(n & ~(0x000fffff >> k), 0);
            n = ((n & 0x000fffff) | 0x00100000) >> (20 - k);
            if (j < 0) n = -n;
            pH -= t;
        }
        t = pL + pH;
        t = WithLo(t, 0);
        u = t * Lg2H;
        v = (pL - (t - pH)) * Lg2Pow + t * Lg2L;
        z = u + v;
        w = v - (z - u);
        t = z * z;
        t1 = z - t * (P1 + t * (P2 + t * (P3 + t * (P4 + t * P5))));
        r = (z * t1) / (t1 - Two) - (w + z * w);
        z = One - (r - z);
        j = Hi(z);
        j += n << 20;
        if ((j >> 20) <= 0) z = Scalbn(z, n);
        else z = WithHi(z, Hi(z) + (n << 20));
        return s * z;
    }

    // ── s_scalbn.c ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    const double Twom54 = 5.55111512312578270212e-17;

    static double Scalbn(double x, int n)
    {
        int k, hx, lx;
        hx = Hi(x);
        lx = (int)Lo(x);
        k = (hx & 0x7ff00000) >> 20;
        if (k == 0)
        {
            if ((lx | (hx & 0x7fffffff)) == 0) return x;
            x *= Two54;
            hx = Hi(x);
            k = ((hx & 0x7ff00000) >> 20) - 54;
            if (n < -50000) return Tiny * x;
        }
        if (k == 0x7ff) return x + x;
        k += n;
        if (k > 0x7fe) return Huge * Copysign(Huge, x);
        if (k > 0) return WithHi(x, (hx & unchecked((int)0x800fffff)) | (k << 20));
        if (k <= -54)
        {
            if (n > 50000) return Huge * Copysign(Huge, x);
            return Tiny * Copysign(Tiny, x);
        }
        k += 54;
        x = WithHi(x, (hx & unchecked((int)0x800fffff)) | (k << 20));
        return x * Twom54;
    }
}
