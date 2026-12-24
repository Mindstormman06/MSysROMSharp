using System.Numerics;

namespace MSysROMSharp.Effects;

/// <summary>How values between two keys are made.</summary>
public enum EmitterInterpolation : byte { Linear = 0, Step = 1 }

/// <summary>A key of a curve: a value and its time.</summary>
public readonly record struct EmitterKey(Vector3 Value, float Time);

/// <summary>Keys and the value at a time.</summary>
public sealed class EmitterKeys
{
    /// <param name="f"/><param name="at"/><param name="count"/><param name="interpolation"/>
    /// <param name="table">There is room for 8 keys, and the game does not look whether there are any.</param>
    internal EmitterKeys(EffectData f, long at, uint count, uint interpolation, bool table = false)
    {
        if (table && count == 0) (_first, _last) = (Key(f, at), Key(f, at - 16));
        var k = new EmitterKey[(int)(count <= 0x10000 ? count : throw new ResourceLoadException("a curve of an effect file has too many keys"))];
        for (int i = 0; i < k.Length; i++) k[i] = Key(f, at + 16 * i);
        Keys = k; Interpolation = (EmitterInterpolation)(byte)interpolation;
    }
    private static EmitterKey Key(EffectData f, long at) => new(f.Vector3(at), f.F32(at + 12));
    private readonly EmitterKey? _first, _last;
    public IReadOnlyList<EmitterKey> Keys { get; }
    public EmitterInterpolation Interpolation { get; }

    /// <summary>
    /// The value at a time (nn::vfx2::detail::EmitterCalculator::Calculate8KeyAnim 0x7100016120, which nn::vfx2::detail::CalculateEmitterKeyFrameAnimation 0x7100016250 has in it, too).
    /// A table without keys gives its first place, or what is in front of it. Null if the game sets none: a curve has no keys, no pair of keys is around the time, or the interpolation is an unknown one. <paramref name="ended"/>: the time is at the last key or behind it.
    /// </summary>
    public Vector3? At(float time, out bool ended)
    {
        ended = false; var k = Keys; GameFloat t = time;
        if (k.Count == 0)
        {
            if (_first is not { } f || _last is not { } l) return null;
            if (t < f.Time) return f.Value;
            if ((GameFloat)l.Time <= t) { ended = true; return l.Value; }
            return null;
        }
        if (k.Count == 1 || t < k[0].Time) return k[0].Value;
        if ((GameFloat)k[^1].Time <= t) { ended = true; return k[^1].Value; }
        for (int i = 0; i + 1 < k.Count; i++)
        {
            GameFloat a = k[i].Time, b = k[i + 1].Time; if (!(a <= t && t < b)) continue;   // a time that is no number (a loop of no length) has no pair
            if (Interpolation == EmitterInterpolation.Step) return k[i].Value;
            if (Interpolation != EmitterInterpolation.Linear) return null;
            GameFloat r = (t - a) / (b - a); Vector3 v = k[i].Value, w = k[i + 1].Value;
            float Mix(GameFloat x, GameFloat y) => x + (y - x) * r;
            return new(Mix(v.X, w.X), Mix(v.Y, w.Y), Mix(v.Z, w.Z));
        }
        return null;
    }
}

/// <summary>What a curve of an emitter changes, in the order of nn::vfx2::EmitterResource (+0x348 on).</summary>
public enum EmitterAnimationKind
{
    Scale, Rotation, Translation, Color0, Color1, EmissionRate, ParticleLife, Alpha0, Alpha1, AllDirectionVelocity, DesignatedDirectionVelocity, ParticleScale, VolumeFormScale, Gravity,
}

/// <summary>A curve of an emitter over the time that it runs (blocks "EAES", "EAER", ...).</summary>
public sealed class EmitterAnimation
{
    internal EmitterAnimation(EmitterAnimationKind kind, EffectData f, long at, long size)
    {
        if (12 + 16L * f.U32(at + 4) > size) throw new ResourceLoadException("a curve of an effect file has too many keys");
        Kind = kind; IsEnabled = f.U8(at) != 0; Loops = f.U8(at + 1) != 0; Keys = new(f, at + 0xc, f.U32(at + 4), f.U8(at + 2)); RawData = f.Slice(at, 12 + 16L * Keys.Keys.Count);
    }
    public EmitterAnimationKind Kind { get; }
    public ReadOnlyMemory<byte> RawData { get; }
    /// <summary>If not, the game does not run the curve.</summary>
    public bool IsEnabled { get; }
    public bool Loops { get; }
    public EmitterKeys Keys { get; }

    /// <summary>
    /// The value at a frame of the emitter. A curve that loops starts again at the time of its last key.
    /// One that does not is no longer run once it has <paramref name="ended"/>: the value then stays, but for those that <see cref="Emitter"/> has a fixed value for, which is not taken up again.
    /// </summary>
    public Vector3? At(float frame, out bool ended)
    {
        ended = false; if (Keys.Keys.Count == 0) return null;
        return Keys.At(Loops ? EmitterMath.Remainder(frame, Keys.Keys[^1].Time) : frame, out ended);
    }
    /// <summary>The largest first value of all keys, but no less than 0.</summary>
    internal float Largest { get { GameFloat m = 0f; foreach (var k in Keys.Keys) if (!((GameFloat)k.Value.X <= m)) m = k.Value.X; return m; } }
}

internal static class EmitterMath
{
    /// <summary>fmodf</summary>
    public static float Remainder(float a, float b) => a % b;
}

/// <summary>
/// A value of a field: a fixed one, or one with keys. For a particle, the keys run over its life,
/// or if <see cref="Loops"/>, over <see cref="LoopLength"/> frames, each particle with its own start (<see cref="RandomStart"/>).
/// </summary>
public sealed class EmitterFieldValue
{
    // at: where the setting starts: is animated, loops, starts at random, count, length of the loop, interpolation, keys
    internal EmitterFieldValue(EffectData f, long at, Vector3 value)
    {
        Fixed = value; IsAnimated = f.U32(at) != 0; Loops = f.U32(at + 4) != 0; RandomStart = f.U32(at + 8);
        uint n = f.U32(at + 0xc); LoopLength = f.I32(at + 0x10);
        Keys = new(f, at + 0x18, n <= 8 ? n : throw new ResourceLoadException("a field of an effect file has more than 8 keys"), f.U32(at + 0x14), true);
    }
    internal const int Size = 0x18 + 8 * 16;
    public bool IsAnimated { get; }
    /// <summary>The value if it is not animated.</summary>
    public Vector3 Fixed { get; }
    public bool Loops { get; }
    /// <summary>What the random number of a particle is taken times to get its start in the loop. In all shipped files 0 or 1.</summary>
    public uint RandomStart { get; }
    public int LoopLength { get; }
    public EmitterKeys Keys { get; }

    /// <summary>The value for a particle that is <paramref name="time"/> frames old and lives for <paramref name="life"/> frames. <paramref name="random"/>: its first random number, 0 to 1.</summary>
    public Vector3 At(float time, float life, float random = 0)
    {
        if (!IsAnimated) return Fixed;
        GameFloat length = (float)LoopLength;
        GameFloat t = Loops ? EmitterMath.Remainder((GameFloat)random * (float)RandomStart * length + time, length) / length : (GameFloat)time / life;
        return Keys.At(t, out _) ?? default;
    }
}
