using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using MSysROMSharp.Banc;

namespace MSysROMSharp.Caves;

/// <summary>
/// Where the inside of a cave is ("CSTS", CaveBounding/…/&lt;hash of the cave's actor&gt;.vsts), as boxes: each matrix turns a cube of size 1 around the origin into one. Read as
/// game::component::CaveEnvironment::postInitialize (0x71015911a4) does. The game hides the light of the sky in them, and the outside in the light of the cave.
/// </summary>
public sealed class CaveBounding
{
    /// <summary>The boxes that are filled in for the mask of the cave.</summary>
    public IReadOnlyList<Matrix34> Boxes { get; }
    /// <summary>The boxes that the game's world is told of (game::wm::Module::setCaveEnv). Empty below version 2.</summary>
    public IReadOnlyList<Matrix34> EnvironmentBoxes { get; }
    /// <summary>Three more lists of boxes, for the mask. Empty below version 3. Nothing in the game has names for them.</summary>
    public IReadOnlyList<IReadOnlyList<Matrix34>> MaskBoxes { get; }
    /// <summary>What all boxes together fill.</summary>
    public Vector3 Min { get; }
    public Vector3 Max { get; }
    public int Version { get; }

    public CaveBounding(ReadOnlyMemory<byte> data)
    {
        var d = data.Span; int at = 0;
        Version = Take(d, 8)[4] * 1000 + d[5] * 100 + d[6] * 10 + d[7];
        // scale, turn and place
        var first = MemoryMarshal.Cast<byte, Vector3>(Take(d, 0x24, Count(d))); var boxes = new Matrix34[first.Length / 3];
        for (int i = 0; i < boxes.Length; i++) boxes[i] = Make(first[3 * i], first[3 * i + 1], first[3 * i + 2]);
        Boxes = boxes; EnvironmentBoxes = Version >= 2 ? Matrices(d) : []; MaskBoxes = Version > 2 ? [Matrices(d), Matrices(d), Matrices(d)] : [];

        Span<float> min = [float.MaxValue, float.MaxValue, float.MaxValue], max = [float.MinValue, float.MinValue, float.MinValue];
        foreach (var list in MaskBoxes.Prepend(EnvironmentBoxes).Prepend(Boxes)) foreach (var m in list) for (int k = 0; k < 3; k++)
        {
            for (int c = 0; c < 8; c++)
            {
                GameFloat v = (GameFloat)m[4 * k + 3] + (((GameFloat)m[4 * k] * Half(c, 1) + (GameFloat)m[4 * k + 1] * Half(c, 2)) + (GameFloat)m[4 * k + 2] * Half(c, 4));
                if (c == 0) { min[k] = float.MinNumber(v, min[k]); max[k] = float.MaxNumber(v, max[k]); continue; }
                if (min[k] > v) min[k] = v; if (max[k] < v) max[k] = v;
            }
        }
        Min = new(min); Max = new(max);
        static float Half(int corner, int bit) => (corner & bit) != 0 ? 0.5f : -0.5f;

        ReadOnlySpan<byte> Take(ReadOnlySpan<byte> d, int size, int count = 1)
        {
            if (count <= 0) return default;
            if ((long)size * count > d.Length - at) throw new ResourceLoadException("Broken cave bounds: the file is cut off");
            at += size * count; return d.Slice(at - size * count, size * count);
        }
        int Count(ReadOnlySpan<byte> d) => BinaryPrimitives.ReadInt32LittleEndian(Take(d, 4));
        // each with four more numbers, which the game leaves out
        Matrix34[] Matrices(ReadOnlySpan<byte> d) { var all = Take(d, 0x40, Count(d)); var r = new Matrix34[all.Length / 0x40]; for (int i = 0; i < r.Length; i++) r[i] = MemoryMarshal.Read<Matrix34>(all[(0x40 * i)..]); return r; }
    }

    private static Matrix34 Make(Vector3 s, Vector3 r, Vector3 t)
    {
        GameFloat sx = SdkMath.Sin(r.X), cx = SdkMath.Cos(r.X), sy = SdkMath.Sin(r.Y), cy = SdkMath.Cos(r.Y), sz = SdkMath.Sin(r.Z), cz = SdkMath.Cos(r.Z), xy = sx * sy, xz = cx * cz;
        Matrix34 m = default;
        m[0] = cy * cz * s.X; m[1] = (xy * cz - sz * cx) * s.Y; m[2] = (sx * sz + sy * xz) * s.Z; m[3] = t.X;
        m[4] = sz * cy * s.X; m[5] = (xy * sz + xz) * s.Y; m[6] = (sy * (sz * cx) - sx * cz) * s.Z; m[7] = t.Y;
        m[8] = (GameFloat)s.X * -sy; m[9] = sx * cy * s.Y; m[10] = cx * cy * s.Z; m[11] = t.Z;
        return m;
    }
}
