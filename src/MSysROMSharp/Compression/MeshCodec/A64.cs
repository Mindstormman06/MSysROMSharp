using System.Runtime.InteropServices;

namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// Integer and SIMD helpers for the lifted AArch64 code in <c>McLifted.g.cs</c>. Each one follows
/// the Arm ARM pseudocode for the instruction it is named after.
/// </summary>
internal static unsafe class A64
{
    public static ulong PackNzcv(bool n, bool z, bool c, bool v)
        => (n ? 8UL : 0) | (z ? 4UL : 0) | (c ? 2UL : 0) | (v ? 1UL : 0);

    public static void UnpackNzcv(ulong f, out bool n, out bool z, out bool c, out bool v)
    {
        n = (f & 8) != 0; z = (f & 4) != 0; c = (f & 2) != 0; v = (f & 1) != 0;
    }

    /// <summary>SDIV (32-bit): rounds toward zero; x/0 = 0; INT_MIN/-1 = INT_MIN.</summary>
    public static uint SDiv32(uint a, uint b)
    {
        int x = (int)a, y = (int)b;
        if (y == 0) return 0;
        if (x == int.MinValue && y == -1) return a;
        return (uint)(x / y);
    }

    /// <summary>SDIV (64-bit).</summary>
    public static ulong SDiv64(ulong a, ulong b)
    {
        long x = (long)a, y = (long)b;
        if (y == 0) return 0;
        if (x == long.MinValue && y == -1) return a;
        return (ulong)(x / y);
    }

    public static uint Rbit32(uint x)
    {
        uint r = 0;
        for (int i = 0; i < 32; i++) r |= ((x >> i) & 1) << (31 - i);
        return r;
    }

    public static ulong Rbit64(ulong x)
    {
        ulong r = 0;
        for (int i = 0; i < 64; i++) r |= ((x >> i) & 1) << (63 - i);
        return r;
    }

    private static uint Lane(ulong lo, ulong hi, int i) => (uint)((i < 2 ? lo : hi) >> (32 * (i & 1)));

    private static void Vec(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes, Func<uint, uint, uint> op)
    {
        uint r0 = op(Lane(al, ah, 0), Lane(bl, bh, 0));
        uint r1 = op(Lane(al, ah, 1), Lane(bl, bh, 1));
        ulong lo = r0 | (ulong)r1 << 32, hi = 0;
        if (lanes == 4)
        {
            uint r2 = op(Lane(al, ah, 2), Lane(bl, bh, 2));
            uint r3 = op(Lane(al, ah, 3), Lane(bl, bh, 3));
            hi = r2 | (ulong)r3 << 32;
        }
        dl = lo; dh = hi; // the 2S form clears the upper 64 bits
    }

    /// <summary>FADD (vector, 2S/4S).</summary>
    public static void VAdd(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.Add);
    /// <summary>FSUB (vector, 2S/4S).</summary>
    public static void VSub(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.Sub);
    /// <summary>FMUL (vector, 2S/4S).</summary>
    public static void VMul(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.Mul);
    public static void VDiv(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.Div);
    public static void VNMul(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.NMul);
    public static void VMax(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.Max);
    public static void VMaxNm(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.MaxNm);
    public static void VMin(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.Min);
    public static void VMinNm(ref ulong dl, ref ulong dh, ulong al, ulong ah, ulong bl, ulong bh, int lanes) => Vec(ref dl, ref dh, al, ah, bl, bh, lanes, Fp.MinNm);

    /// <summary>FCVTL Vd.4S, Vn.4H: widens the four halves in the low 64 bits.</summary>
    public static void Fcvtl(ref ulong dl, ref ulong dh, ulong s)
    {
        uint a = Fp.CvtHS((ushort)s), b = Fp.CvtHS((ushort)(s >> 16));
        uint c = Fp.CvtHS((ushort)(s >> 32)), d = Fp.CvtHS((ushort)(s >> 48));
        dl = a | (ulong)b << 32;
        dh = c | (ulong)d << 32;
    }

    /// <summary>FCVTN Vd.4H, Vn.4S: narrows four singles into the low 64 bits and clears the upper 64.</summary>
    public static void Fcvtn(ref ulong dl, ref ulong dh, ulong sl, ulong sh)
    {
        ulong a = Fp.CvtSH((uint)sl), b = Fp.CvtSH((uint)(sl >> 32));
        ulong c = Fp.CvtSH((uint)sh), d = Fp.CvtSH((uint)(sh >> 32));
        dl = a | b << 16 | c << 32 | d << 48;
        dh = 0;
    }

    /// <summary>SSHLL Vd.4S, Vn.4H, #shift (SXTL when shift is 0).</summary>
    public static void Sshll4s(ref ulong dl, ref ulong dh, ulong s, int shift)
    {
        uint a = (uint)((int)(short)s << shift), b = (uint)((int)(short)(s >> 16) << shift);
        uint c = (uint)((int)(short)(s >> 32) << shift), d = (uint)((int)(short)(s >> 48) << shift);
        dl = a | (ulong)b << 32;
        dh = c | (ulong)d << 32;
    }

    /// <summary>
    /// Copies constant data into native memory that is never freed (the lifted code addresses it as raw pointers),
    /// then stores real pointers at <paramref name="relocs"/> ({offset of the pointer, offset it points to} pairs).
    /// </summary>
    public static byte* Pin(ReadOnlySpan<byte> data, ReadOnlySpan<int> relocs)
    {
        byte* p = (byte*)NativeMemory.AlignedAlloc((nuint)data.Length, 0x1000);
        data.CopyTo(new Span<byte>(p, data.Length));
        for (int i = 0; i < relocs.Length; i += 2) *(ulong*)(p + relocs[i]) = (ulong)(p + relocs[i + 1]);
        return p;
    }
}

/// <summary>
/// Single/half precision arithmetic as the Switch CPU performs it while nn::mc runs:
/// nn::mc::SetFPUState (0x7100095e50, called from nn::mc::InitializeStackAllocator 0x7100083030) sets
/// FPCR = (FPCR &amp; 0xfc3fffff) | 0x03000000, i.e. FZ = 1 (flush denormals to zero), DN = 1 (default NaN),
/// RMode = round to nearest even. FZ16 is not set (the Cortex-A57 has no FZ16 bit), so half-precision
/// values in FCVT are never flushed. Inputs and outputs are raw IEEE bit patterns.
/// Flush-to-zero follows the Arm ARM <c>FPRound</c>: a result is flushed when its <em>unrounded</em>
/// magnitude is below 2^-126.
/// </summary>
internal static class Fp
{
    private const uint DefaultNaN = 0x7FC00000;
    private const ushort DefaultNaN16 = 0x7E00;
    private const double MinNormal = 1.1754943508222875e-38; // 2^-126

    private static float F(uint a) => BitConverter.UInt32BitsToSingle(a);
    private static uint B(float f) => BitConverter.SingleToUInt32Bits(f);
    private static bool IsNaN(uint a) => (a & 0x7fffffff) > 0x7f800000;
    private static bool IsQNaN(uint a) => IsNaN(a) && (a & 0x00400000) != 0;
    private static bool IsZero(uint a) => (a & 0x7fffffff) == 0;
    private static bool IsInf(uint a) => (a & 0x7fffffff) == 0x7f800000;

    /// <summary>FZ on an input: a denormal becomes a zero of the same sign.</summary>
    private static uint Flush(uint a) => (a & 0x7f800000) == 0 ? a & 0x80000000 : a;

    private static uint Result(float r, double exact)
    {
        uint b = B(r);
        if (IsNaN(b)) return DefaultNaN;
        if (exact != 0 && Math.Abs(exact) < MinNormal) return exact < 0 ? 0x80000000 : 0;
        return b;
    }

    public static uint Add(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return DefaultNaN;
        // Two normal singles: the double sum is exact whenever it can be below 2^-126.
        return Result(F(a) + F(b), (double)F(a) + F(b));
    }

    public static uint Sub(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return DefaultNaN;
        return Result(F(a) - F(b), (double)F(a) - F(b));
    }

    public static uint Mul(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return DefaultNaN;
        return Result(F(a) * F(b), (double)F(a) * F(b)); // 24x24-bit product: exact in double
    }

    /// <summary>FNMUL = FPNeg(FPMul(a, b)): the negation comes after rounding and after NaN defaulting.</summary>
    public static uint NMul(uint a, uint b) => Mul(a, b) ^ 0x80000000;

    public static uint Div(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return DefaultNaN;
        float r = F(a) / F(b);
        uint rb = B(r);
        if (IsNaN(rb)) return DefaultNaN;
        if (!IsZero(a) && !IsInf(rb) && !IsZero(b) && !IsInf(b) && Math.Abs((double)F(a)) < Math.Abs((double)F(b)) * MinNormal)
            return (a ^ b) & 0x80000000;
        return rb;
    }

    public static uint Sqrt(uint a)
    {
        a = Flush(a);
        if (IsNaN(a)) return DefaultNaN;
        if (IsZero(a)) return a;
        if ((a & 0x80000000) != 0) return DefaultNaN;
        return B(MathF.Sqrt(F(a))); // never tiny for a normal input
    }

    /// <summary>FNEG / FABS do not process NaNs or flush.</summary>
    public static uint Neg(uint a) => a ^ 0x80000000;
    public static uint Abs(uint a) => a & 0x7fffffff;

    public static uint Max(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return DefaultNaN;
        if (IsZero(a) && IsZero(b)) return a & b; // +0 unless both are -0
        return F(a) > F(b) ? a : b;
    }

    public static uint Min(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return DefaultNaN;
        if (IsZero(a) && IsZero(b)) return a | b; // -0 if either is -0
        return F(a) < F(b) ? a : b;
    }

    /// <summary>FMAXNM: a single quiet NaN loses to a number; anything else NaN gives the default NaN.</summary>
    public static uint MaxNm(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsQNaN(a) && !IsNaN(b)) return b;
        if (IsQNaN(b) && !IsNaN(a)) return a;
        return Max(a, b);
    }

    public static uint MinNm(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsQNaN(a) && !IsNaN(b)) return b;
        if (IsQNaN(b) && !IsNaN(a)) return a;
        return Min(a, b);
    }

    /// <summary>FCMP: returns NZCV (unordered 0011, equal 0110, less 1000, greater 0010).</summary>
    public static int Cmp(uint a, uint b)
    {
        a = Flush(a); b = Flush(b);
        if (IsNaN(a) || IsNaN(b)) return 0b0011;
        float x = F(a), y = F(b);
        if (x == y) return 0b0110;
        return x < y ? 0b1000 : 0b0010;
    }

    /// <summary>FRINTI: round to integral with the FPCR mode (nearest even); a zero keeps the input sign.</summary>
    public static uint RintI(uint a)
    {
        a = Flush(a);
        if (IsNaN(a)) return DefaultNaN;
        float x = F(a);
        if (IsInf(a) || MathF.Abs(x) >= 8388608f) return a;
        float r = MathF.Round(x, MidpointRounding.ToEven);
        uint rb = B(r);
        if (IsZero(rb)) return a & 0x80000000;
        return rb;
    }
    public static uint RintN(uint a) => RintI(a);

    private static double Integral(uint a) => F(Flush(a));

    /// <summary>FCVTNS: nearest-even to int32, saturating; NaN gives 0.</summary>
    public static int CvtNS(uint a)
    {
        if (IsNaN(a)) return 0;
        double r = Math.Round(Integral(a), MidpointRounding.ToEven);
        if (r >= 2147483647.0) return int.MaxValue;
        if (r <= -2147483648.0) return int.MinValue;
        return (int)r;
    }

    /// <summary>FCVTZU: toward zero to uint32, saturating; NaN gives 0.</summary>
    public static uint CvtZU(uint a)
    {
        if (IsNaN(a)) return 0;
        double r = Math.Truncate(Integral(a));
        if (r <= 0) return 0;
        if (r >= 4294967295.0) return uint.MaxValue;
        return (uint)r;
    }

    /// <summary>FCVTZS: toward zero to int32, saturating; NaN gives 0.</summary>
    public static int CvtZS(uint a)
    {
        if (IsNaN(a)) return 0;
        double r = Math.Truncate(Integral(a));
        if (r >= 2147483647.0) return int.MaxValue;
        if (r <= -2147483648.0) return int.MinValue;
        return (int)r;
    }

    public static uint CvtNU(uint a)
    {
        if (IsNaN(a)) return 0;
        double r = Math.Round(Integral(a), MidpointRounding.ToEven);
        if (r <= 0) return 0;
        if (r >= 4294967295.0) return uint.MaxValue;
        return (uint)r;
    }

    public static int CvtMS(uint a)
    {
        if (IsNaN(a)) return 0;
        double r = Math.Floor(Integral(a));
        if (r >= 2147483647.0) return int.MaxValue;
        if (r <= -2147483648.0) return int.MinValue;
        return (int)r;
    }

    public static int CvtAS(uint a)
    {
        if (IsNaN(a)) return 0;
        double r = Math.Round(Integral(a), MidpointRounding.AwayFromZero);
        if (r >= 2147483647.0) return int.MaxValue;
        if (r <= -2147483648.0) return int.MinValue;
        return (int)r;
    }

    // Integer to single: x64 cvtsi2ss rounds to nearest even, as SCVTF/UCVTF do with RMode = RN.
    public static uint FromI32(int v) => B(v);
    public static uint FromU32(uint v) => B((float)(long)v);
    public static uint FromI64(long v) => B(v);
    public static uint FromU64(ulong v)
    {
        // exact round-to-nearest-even without double rounding
        if (v <= long.MaxValue) return B((long)v);
        ulong half = (v >> 1) | (v & 1); // keep a sticky bit
        return B((float)(long)half * 2f);
    }

    /// <summary>FCVT Hd, Sn (IEEE half, AHP = 0): single input flushed by FZ, nearest even, half denormals kept.</summary>
    public static ushort CvtSH(uint a)
    {
        a = Flush(a);
        if (IsNaN(a)) return DefaultNaN16;
        uint sign = (a >> 16) & 0x8000;
        int exp = (int)((a >> 23) & 0xff);
        uint man = a & 0x7fffff;
        if (exp == 0xff) return (ushort)(sign | 0x7c00);
        if (exp == 0) return (ushort)sign;
        int e = exp - 127 + 15;
        uint m = man | 0x800000; // 24 significant bits
        int shift; // bits to drop from the 24-bit significand
        if (e >= 1) shift = 13;
        else { shift = 13 + (1 - e); e = 0; }
        if (shift > 25) return (ushort)sign;
        uint kept = m >> shift;
        uint rem = m & ((1u << shift) - 1);
        uint halfway = 1u << (shift - 1);
        if (rem > halfway || (rem == halfway && (kept & 1) != 0)) kept++;
        uint result;
        if (e == 0)
            result = kept; // denormal (may round up into the smallest normal: bit 10 set gives exponent 1)
        else
        {
            if (kept >= 0x800) { kept >>= 1; e++; }
            if (e >= 31) return (ushort)(sign | 0x7c00);
            result = (uint)e << 10 | (kept & 0x3ff);
        }
        return (ushort)(sign | result);
    }

    /// <summary>FCVT Sd, Hn: exact; NaN gives the default NaN.</summary>
    public static uint CvtHS(ushort h)
    {
        uint sign = (uint)(h & 0x8000) << 16;
        int exp = (h >> 10) & 0x1f;
        uint man = (uint)h & 0x3ff;
        if (exp == 0x1f) return man != 0 ? DefaultNaN : sign | 0x7f800000;
        if (exp == 0)
        {
            if (man == 0) return sign;
            int e = -14;
            while ((man & 0x400) == 0) { man <<= 1; e--; }
            man &= 0x3ff;
            return sign | (uint)(e + 127) << 23 | man << 13;
        }
        return sign | (uint)(exp - 15 + 127) << 23 | man << 13;
    }
}
