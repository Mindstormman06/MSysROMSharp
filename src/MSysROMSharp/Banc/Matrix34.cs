using System.Numerics;
using System.Runtime.CompilerServices;

namespace MSysROMSharp.Banc;

/// <summary>sead::Matrix34f: three rows of four numbers, the last column is the translation. The operations round as the game's do.</summary>
[InlineArray(12)]
public struct Matrix34
{
    private float _0;

    public static readonly Matrix34 Identity = Make(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0);

    public readonly float M(int row, int column) => this[row * 4 + column];
    public readonly Vector3 Translation => new(this[3], this[7], this[11]);

    public static Matrix34 Make(float a, float b, float c, float d, float e, float f, float g, float h, float i, float j, float k, float l)
    {
        Matrix34 m = default; m[0] = a; m[1] = b; m[2] = c; m[3] = d; m[4] = e; m[5] = f; m[6] = g; m[7] = h; m[8] = i; m[9] = j; m[10] = k; m[11] = l; return m;
    }

    /// <summary>From angles in radians: around X first, then Y, then Z.</summary>
    public static Matrix34 FromRotateTranslate(Vector3 r, Vector3 t)
    {
        GameFloat sx = SdkMath.Sin(r.X), sy = SdkMath.Sin(r.Y), sz = SdkMath.Sin(r.Z), cx = SdkMath.Cos(r.X), cy = SdkMath.Cos(r.Y), cz = SdkMath.Cos(r.Z), xy = sx * sy, zx = sz * cx, xz = cx * cz;
        return Make(cy * cz, xy * cz - zx, sx * sz + sy * xz, t.X, sz * cy, xy * sz + xz, sy * zx - sx * cz, t.Y, -sy, sx * cy, cx * cy, t.Z);
    }

    /// <summary>sead::Matrix34CalcCommon&lt;f32&gt;::inverse (0x71009aeccc). False if there is none.</summary>
    public readonly bool TryInvert(out Matrix34 result)
    {
        GameFloat a = this[0], b = this[1], c = this[2], x = this[3], d = this[4], e = this[5], f = this[6], y = this[7], g = this[8], h = this[9], i = this[10], z = this[11];
        GameFloat p = e * i - h * f, q = f * g - i * d, r = h * d - e * g, det = c * r + (a * p + b * q); result = default;
        if (det == 0) return false;
        GameFloat v = 1 / det, r1 = v * -(i * b - h * c), r9 = v * -(a * h - b * g), r5 = (a * i - g * c) * v, r2 = (f * b - e * c) * v, r6 = v * -(a * f - d * c), r10 = (a * e - b * d) * v, r4 = v * -(i * d - f * g);
        result = Make(p * v, r1, r2, x * -(p * v) - r1 * y - r2 * z, r4, r5, r6, x * -r4 - r5 * y - r6 * z, r * v, r9, r10, x * -(r * v) - r9 * y - r10 * z);
        return true;
    }

    /// <summary>a * b with fused additions, as in ResidentMoveTo::initialize (0x7100b91b00).</summary>
    internal static Matrix34 MultiplyFused(in Matrix34 a, in Matrix34 b)
    {
        Matrix34 m = default;
        for (int i = 0; i < 3; i++) for (int j = 0; j < 4; j++)
            m[i * 4 + j] = (GameFloat)(j == 3 ? a[i * 4 + 3] : 0) + GameFloat.MultiplyAdd(a[i * 4 + 2], b[8 + j], GameFloat.MultiplyAdd(a[i * 4 + 1], b[4 + j], (GameFloat)a[i * 4] * b[j]));
        return m;
    }
}
