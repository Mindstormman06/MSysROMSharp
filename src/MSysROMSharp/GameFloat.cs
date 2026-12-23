namespace MSysROMSharp;

/// <summary>
/// A float that calculates and compares as in the game: AppMain (0x7100e7ac68) sets the processor to take numbers smaller than the smallest normal
/// one, 2^-126, as 0 (SetFlushDenormals, 0x7100e7ad60), both those that go into a calculation and those that come out. It does so on the main thread,
/// before there is any other. A new thread takes the setting over from the one that makes it: the kernel does that, as known from Atmosphère's rewrite of it.
/// Only copied, turned round or read from a file, such a number stays as it is.
/// </summary>
internal readonly struct GameFloat(float value) : IEquatable<GameFloat>
{
    private const double Smallest = 1.17549435082228750797e-38;
    private readonly float _v = value;

    public static implicit operator GameFloat(float x) => new(x);
    public static implicit operator float(GameFloat x) => x._v;

    private static float In(float x) => float.IsSubnormal(x) ? float.CopySign(0, x) : x;
    // a double has room for all of a product, so that one that would be rounded up to the smallest normal number is seen as too small, too
    private static GameFloat Out(double x) => Math.Abs(x) < Smallest ? float.CopySign(0, (float)x) : (float)x;

    public static GameFloat operator *(GameFloat a, GameFloat b) => Out((double)In(a._v) * In(b._v));
    public static GameFloat operator /(GameFloat a, GameFloat b) => Out((double)In(a._v) / In(b._v));
    public static GameFloat operator +(GameFloat a, GameFloat b) => In(In(a._v) + In(b._v));
    public static GameFloat operator -(GameFloat a, GameFloat b) => In(In(a._v) - In(b._v));
    public static GameFloat operator -(GameFloat a) => -a._v;
    public static bool operator <(GameFloat a, GameFloat b) => In(a._v) < In(b._v);
    public static bool operator >(GameFloat a, GameFloat b) => In(a._v) > In(b._v);
    public static bool operator <=(GameFloat a, GameFloat b) => In(a._v) <= In(b._v);
    public static bool operator >=(GameFloat a, GameFloat b) => In(a._v) >= In(b._v);
    public static bool operator ==(GameFloat a, GameFloat b) => In(a._v) == In(b._v);
    public static bool operator !=(GameFloat a, GameFloat b) => In(a._v) != In(b._v);

    public static GameFloat Sqrt(GameFloat a) => MathF.Sqrt(In(a._v));

    /// <summary>a * b + c, rounded once.</summary>
    public static GameFloat MultiplyAdd(GameFloat a, GameFloat b, GameFloat c)
    {
        float x = In(a._v), y = In(b._v), z = In(c._v), r = MathF.FusedMultiplyAdd(x, y, z);
        if (Math.Abs(r) != (float)Smallest) return In(r);
        // rounded up to the smallest normal number, or exactly that? The rest that the sum of doubles leaves out tells it
        double p = (double)x * y, s = p + z, back = s - p, rest = (p - (s - back)) + (z - back);
        return Math.Abs(s) < Smallest || Math.Abs(s) == Smallest && rest != 0 && rest < 0 != s < 0 ? float.CopySign(0, r) : r;
    }

    public bool Equals(GameFloat o) => _v.Equals(o._v);
    public override bool Equals(object? o) => o is GameFloat f && Equals(f);
    public override int GetHashCode() => _v.GetHashCode();
    public override string ToString() => _v.ToString();
}
