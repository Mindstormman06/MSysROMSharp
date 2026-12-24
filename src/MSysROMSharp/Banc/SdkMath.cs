namespace MSysROMSharp.Banc;

/// <summary>
/// sinf and cosf of the console's own library (nnSdk), which the game turns rotations into matrices with, and powf. Ports, as other
/// versions round some numbers differently: sinf 0x5ab310, cosf 0x5a58d0, both with the same polynomials and tables (0xb85250, 0xb85330); powf 0x5aac30.
/// </summary>
public static class SdkMath
{
    private const double TwoOverPi = 0.6366197723675814 /* 3fe45f306dc9c883 */, HalfPi = 1.5707963267948966 /* 3ff921fb54442d18 */;
    private static readonly double C1 = D(0xbfdffffffd0c621c), C2 = D(0x3fa55553e1068f19), C3 = D(0xbf56c087e89a359d), C4 = D(0x3ef99343027bf8c3),
        S0 = D(0xbfc555545995a603), S1 = D(0x3f81107605230bc4), S2 = D(0xbf2994eb3774cf24), Scale = D(0x3c1921fb54442d18);
    private static double D(ulong bits) => BitConverter.UInt64BitsToDouble(bits);
    // 2/pi, 32 bits at a time, 8 bits further each time
    private static readonly uint[] TwoOverPiBits = [0xa2, 0xa2f9, 0xa2f983, 0xa2f9836e, 0xf9836e4e, 0x836e4e44, 0x6e4e4415, 0x4e441529, 0x441529fc, 0x1529fc27, 0x29fc2757, 0xfc2757d1,
        0x2757d1f5, 0x57d1f534, 0xd1f534dd, 0xf534ddc0, 0x34ddc0db, 0xddc0db62, 0xc0db6295, 0xdb629599, 0x6295993c, 0x95993c43, 0x993c4390, 0x3c439041];

    public static float Sin(float f) => Calc(f, 0);
    public static float Cos(float f) => Calc(f, 1);

    // powf: 1 / c and 32 * log2(c) for 16 numbers c, and 2^(i / 32) without its exponent's share of i (0xb85128, 0xb86340)
    private static readonly double[] InverseC = [.. new ulong[] { 0x3ff661ec79f8f3be, 0x3ff571ed4aaf883d, 0x3ff49539f0f010b0, 0x3ff3c995b0b80385, 0x3ff30d190c8864a5, 0x3ff25e227b0b8ea0, 0x3ff1bb4a4a1a343f, 0x3ff12358f08ae5ba,
        0x3ff0953f419900a7, 0x3ff0000000000000, 0x3fee608cfd9a47ac, 0x3feca4b31f026aa0, 0x3feb2036576afce6, 0x3fe9c2d163a1aa2d, 0x3fe886e6037841ed, 0x3fe767dcf5534862 }.Select(D)];
    private static readonly double[] LogC = [.. new ulong[] { 0xc02efec65b963019, 0xc02b0b6832d4fca4, 0xc027418b0a1fb77b, 0xc0239de91a6dcf7b, 0xc0201d9bf3f2b631, 0xc0197c1d1b3b7af0, 0xc012f9e393af3c9f, 0xc00960cbbf788d5c,
        0xbffa6f9db6475fce, 0, 0x400338ca9f24f53d, 0x401476a9543891ba, 0x401e840b4ac4e4d2, 0x40240645f0c6651c, 0x40288e9c2c1b9ff8, 0x402ce0a44eb17bcc }.Select(D)];
    private static readonly ulong[] PowerOf2 = [0x3ff0000000000000, 0x3fefd9b0d3158574, 0x3fefb5586cf9890f, 0x3fef9301d0125b51, 0x3fef72b83c7d517b, 0x3fef54873168b9aa, 0x3fef387a6e756238, 0x3fef1e9df51fdee1,
        0x3fef06fe0a31b715, 0x3feef1a7373aa9cb, 0x3feedea64c123422, 0x3feece086061892d, 0x3feebfdad5362a27, 0x3feeb42b569d4f82, 0x3feeab07dd485429, 0x3feea47eb03a5585, 0x3feea09e667f3bcd, 0x3fee9f75e8ec5f74, 0x3feea11473eb0187,
        0x3feea589994cce13, 0x3feeace5422aa0db, 0x3feeb737b0cdc5e5, 0x3feec49182a3f090, 0x3feed503b23e255d, 0x3feee89f995ad3ad, 0x3feeff76f2fb5e47, 0x3fef199bdd85529c, 0x3fef3720dcef9069, 0x3fef5818dcfba487, 0x3fef7c97337b9b5f,
        0x3fefa4afa2a490da, 0x3fefd0765b6e4540];
    private static readonly double L0 = D(0x40227616c9496e0b), L1 = D(0xc0271969a075c67a), L2 = D(0x402ec70a6ca7badd), L3 = D(0xc037154748bef6c8), L4 = D(0x40471547652ab82b),
        E0 = D(0x3ebc6af84b912394), E1 = D(0x3f2ebfce50fac4f3), E2 = D(0x3f962e42ff0c52d6);

    private static readonly double PerExp = D(0x40471547652b82fe), PowLimit = D(0x40afffffffd1d571);

    /// <summary>powf (0x5aac30), for an x that is not below 0.</summary>
    internal static float Pow(float x, float y)
    {
        if (float.IsSubnormal(x)) x = 0; if (float.IsSubnormal(y)) y = 0;
        if (y == 1) return x; if (y == -1) return (GameFloat)1 / x; if (y == 0 || x == 1) return 1; if (float.IsNaN(x) || float.IsNaN(y)) return x + y; if (x < 0) throw new ArgumentOutOfRangeException(nameof(x));
        if (float.IsInfinity(y)) return x < 1 == y > 0 ? 0 : float.PositiveInfinity; if (x == 0 || float.IsInfinity(x)) return x == 0 == y > 0 ? 0 : float.PositiveInfinity;
        uint bits = BitConverter.SingleToUInt32Bits(x), t = bits - 0x3f330000, top = t & 0xff800000; int i = (int)(t >> 19 & 15), k = (int)top >> 18;
        double r = BitConverter.UInt32BitsToSingle(bits - top) * InverseC[i] - 1, y0 = LogC[i] + k, r2 = r * r, log = (L0 * r + L1) * (r2 * r2) + ((L2 * r + L3) * r2 + (L4 * r + y0));
        double e = y * log; return e > PowLimit ? float.PositiveInfinity : e <= -4800 ? 0 : PowerOf2By32(e, false);
    }

    /// <summary>expf (0x5a67d0).</summary>
    internal static float Exp(float x) => float.IsNaN(x) ? x : x > 88.72283172607422f ? float.PositiveInfinity : x < -103.97207641601562f ? 0 : PowerOf2By32(PerExp * x, true);

    // 2^(e / 32), added up in the order of each of the two
    private static float PowerOf2By32(double e, bool exp)
    {
        double n = Math.Round(e, MidpointRounding.AwayFromZero), r = e - n; long whole = (long)n; double p = exp ? E1 + E0 * r : E0 * r + E1;
        return FlushToZero(r * r * p + (E2 * r + 1), BitConverter.UInt64BitsToDouble(PowerOf2[whole & 31] + ((ulong)whole << 47)));
        static float FlushToZero(double a, double b) { double v = a * b; return Math.Abs(v) < 1.17549435082228750797e-38 ? 0 : (float)v; }
    }

    private static float Calc(float f, int cos)
    {
        uint bits = BitConverter.SingleToUInt32Bits(f), e = bits >> 20 & 0x7ff; double x = f, x2 = x * x;
        if (e <= 0x3f3)       // below pi/4
        {
            if (e <= 0x397) return cos == 0 ? f : 1;
            return cos == 0 ? (float)((x2 * x * S0 + x) + x2 * (x2 * x) * (S1 + x2 * S2)) : (float)(x2 * (x2 * x2) * (C3 + x2 * C4) + ((1 + x2 * C1) + x2 * x2 * C2));
        }
        if (e <= 0x42e)       // below 120
        {
            double q = Math.Round(x * TwoOverPi, MidpointRounding.AwayFromZero); int n = (int)q; x -= q * HalfPi; x2 = x * x;
            if (((n ^ cos) & 1) == 0)
            {
                double s = Sign(n) * x, k = s * x2; return (float)(x2 * k * (S1 + x2 * S2) + (s + k * S0));
            }
            return CosPart(x2, (n & 2) != 0);
        }
        if (e > 0x7f7) return float.NaN;
        {
            uint m = (bits & 0x7fffff | 0x800000) << (int)(bits >> 23 & 7); int i = (int)(bits >> 26 & 15);
            ulong r = ((ulong)(m * TwoOverPiBits[i]) << 32 | (ulong)m * TwoOverPiBits[i + 8] >> 32) + (ulong)m * TwoOverPiBits[i + 4], q = r + (1ul << 61) >> 62;
            x = (long)(r - (q << 62)) * Scale; x2 = x * x; int n = (int)q + (int)(bits >> 31); x *= Sign(n);
            if ((((int)q ^ cos) & 1) == 0) { double k = x * x2; return (float)((k * S0 + x) + k * x2 * (S1 + x2 * S2)); }
            double x4 = x2 * x2; return (n & 2) == 0 ? (float)(x2 * x4 * (C3 + x2 * C4) + ((1 + x2 * C1) + x4 * C2)) : (float)(x2 * x4 * (-C3 + x2 * -C4) + ((-1 + x2 * -C1) + x4 * -C2));
        }

        static double Sign(int n) => (n & 3) is 0 or 3 ? 1 : -1;
        static float CosPart(double x2, bool negative)
        {
            double k = x2 * x2;
            return negative ? (float)(x2 * k * (-C3 + x2 * -C4) + ((-1 + x2 * -C1) + k * -C2)) : (float)(x2 * k * (C3 + x2 * C4) + ((1 + x2 * C1) + k * C2));
        }
    }
}
