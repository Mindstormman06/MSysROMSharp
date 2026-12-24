using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.Effects;

/// <summary>Where a weapon is at one moment of an attack. A rotation is an axis with the angle (radians) as its length. Everything is seen from the bone "Root".</summary>
public readonly record struct SwordBlurPose(Vector3 WeaponPosition, Vector3 WeaponRotation, Vector3 BasePosition, Vector3 BaseRotation);

/// <summary>The way of the weapon in one attack animation.</summary>
public sealed class SwordBlurArc
{
    /// <summary>How many poses there are for a frame (game::effect::..., 0x71013d38a0).</summary>
    public const int PosesPerFrame = 10;
    internal SwordBlurArc(ReadOnlyMemory<byte> data)
    {
        var d = data.Span; if (d.Length < 0x4c) throw Broken(); int n = d[..0x40].IndexOf((byte)0);
        AnimationName = Encoding.UTF8.GetString(n < 0 ? throw Broken() : d[..n]);
        FirstFrame = BinaryPrimitives.ReadUInt32LittleEndian(d[0x40..]); LastFrame = BinaryPrimitives.ReadUInt32LittleEndian(d[0x44..]); int count = BinaryPrimitives.ReadInt32LittleEndian(d[0x48..]);
        if (count > (d.Length - 0x4c) / 0x30) throw Broken();
        RawPoses = count <= 0 ? default : data.Slice(0x4c, count * 0x30); var poses = new SwordBlurPose[Math.Max(count, 0)];
        for (int i = 0; i < poses.Length; i++) poses[i] = new(Point(d, i, 0), Point(d, i, 1), Point(d, i, 2), Point(d, i, 3));
        Poses = poses;
    }
    internal static ResourceLoadException Broken() => new("Broken blur file: something goes outside of it");
    private static Vector3 Point(ReadOnlySpan<byte> d, int i, int k) { d = d.Slice(0x4c + 0x30 * i + 12 * k, 12); return new(F(d), F(d[4..]), F(d[8..])); }
    private static float F(ReadOnlySpan<byte> d) => BinaryPrimitives.ReadSingleLittleEndian(d);

    public string AnimationName { get; }
    public uint FirstFrame { get; }
    public uint LastFrame { get; }
    /// <summary>
    /// <see cref="PosesPerFrame"/> for each frame from <see cref="FirstFrame"/> on. The weapon is the bone that holds it; the base is SwordBlurParam's SwingBaseBone
    /// ("Spine_1" if the model has none of that name, then "Root"). The game draws nothing for an arc with more than 1022 of them.
    /// </summary>
    public IReadOnlyList<SwordBlurPose> Poses { get; }
    /// <summary>The same as in the file: 12 numbers each.</summary>
    public ReadOnlyMemory<byte> RawPoses { get; }
    public override string ToString() => $"{AnimationName} {FirstFrame}-{LastFrame}";
}

/// <summary>
/// The ways of an actor's weapons, worked out beforehand for the trail of light behind them (".wbr", Effect/Blur/, component "EffectBlur" of an actor;
/// game::component::SwordBlur::postInitialize 0x7101313598).
/// </summary>
public sealed class SwordBlurFile
{
    public SwordBlurFile(ReadOnlyMemory<byte> data)
    {
        var d = data.Span; if (d.Length < 4) throw SwordBlurArc.Broken(); int count = BinaryPrimitives.ReadInt32LittleEndian(d); if (count > (d.Length - 4) / 4) throw SwordBlurArc.Broken();
        var arcs = new SwordBlurArc[Math.Max(count, 0)];
        for (int i = 0; i < arcs.Length; i++)
        {
            uint at = BinaryPrimitives.ReadUInt32LittleEndian(d[(4 + 4 * i)..]) & ~3u;     // the game counts in steps of 4
            arcs[i] = new(at <= d.Length ? data[(int)at..] : throw SwordBlurArc.Broken());
        }
        Arcs = arcs;
    }
    public IReadOnlyList<SwordBlurArc> Arcs { get; }

    /// <summary>The first arc for an animation at a frame, with one frame more on both sides (game::effect::CallbackEmitterPostCalc_SwordBlur 0x71013d32f0). Null: there is none.</summary>
    public SwordBlurArc? Find(string animation, float frame)
    {
        foreach (var a in Arcs) if (a.AnimationName == animation && frame >= a.FirstFrame - 1f && frame <= a.LastFrame + 1f) return a;
        return null;
    }
}
