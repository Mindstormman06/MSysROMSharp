using MSysROMSharp.Banc;
using MSysROMSharp.IO;

namespace MSysROMSharp.Audio;

/// <summary>What of a sound depends on the distance to the listener. The numbers are the exe's.</summary>
public enum AttenuationCurve
{
    Volume = 0,
    /// <summary>The volume with which the sound goes to the bus "Room".</summary>
    Room = 1,
    /// <summary>The volume with which the sound goes to the bus "FieldDepth".</summary>
    FieldDepth = 2,
    /// <summary>How far the second filter goes.</summary>
    Filter = 4,
    /// <summary>The volume less a part that grows with the distance. No code that asks for it was found.</summary>
    Volume2 = 7,
}

/// <summary>How one sound changes with the distance (the class at 0x71045cd2b0 of the exe).</summary>
public readonly struct SoundAttenuation
{
    private readonly FileData _f; private readonly int _at;
    internal SoundAttenuation(FileData f, int at) { _f = f; _at = at; }

    // five words: the kind of the curve, and where its numbers are, counted from here
    private (int Kind, int At) Curve(int i) { uint w = _f.U32(_at + 4 * i); return ((int)(w >> 24), _at + 4 * i + (int)(w & 0xffffff)); }

    /// <summary>From this distance on nothing is heard; 0 if the sound does not say. The game also uses it to decide whether a sound is started.</summary>
    public float MaxDistance => Curve(0) is (1, var p) ? _f.F32(p + 4) : 0;
    /// <summary>(0x7102a5ce38)</summary>
    public bool IsSilentAt(float distance) => Curve(0) is (1, var p) && (GameFloat)_f.F32(p + 4) <= distance;

    /// <summary>The value at a distance (0x7101a1cb2c).</summary>
    public float ValueAt(AttenuationCurve curve, float distance)
    {
        int i = (int)curve switch { 0 => 0, 1 => 1, 2 => 2, 4 => 3, 7 => 4, _ => -1 }; float otherwise = (int)curve is 0 or 6 or 7 ? 1 : 0; if (i < 0) return otherwise;
        var (kind, p) = Curve(i); var f = _f; GameFloat d = distance; GameFloat F(int n) => f.F32(p + 4 * n);
        switch (kind)
        {
            case 0: return F(1) < d ? SdkMath.Pow(d / F(1), -F(0)) : 1;
            case 1: return Volume(d, p);
            case 2: { if (!(F(0) < d)) return F(1); var v = F(1) + (d - F(0)) * F(2); return v > 1 ? 1 : v; }
            case 3: return F(0) < d ? F(2) * SdkMath.Pow(d, -F(3)) * Air(d, F(4)) : d / F(0) * F(1);
            case 4: return F(1) < d ? SdkMath.Pow(d / F(1), -F(0)) * F(2) : F(2);
            case 5: { if (Curve(0) is not (1, var v)) return otherwise; GameFloat near = f.F32(v); return !(near < d) ? 1 : f.F32(v + 4) <= d ? 0 : Volume(d, v) - F(0) * (d - near); }
            default: return otherwise;
        }
    }

    private GameFloat Volume(GameFloat d, int p)
    {
        GameFloat near = _f.F32(p), far = _f.F32(p + 4); if (!(near < d)) return 1; if (far <= d) return 0;
        return SdkMath.Pow(d / _f.F32(p + 8), -(GameFloat)_f.F32(p + 12)) * Air(d, _f.F32(p + 16));
    }

    // what the air takes, in decibels for a unit of length
    private static GameFloat Air(GameFloat d, GameFloat decibels) => decibels * d is var x && x < -90.30899810791016f ? 0 : SdkMath.Exp(x * 0.05f * 2.3025851249694824f);

    /// <summary>The numbers of a curve as they are in the file, with the kind that says what they mean (see <see cref="ValueAt"/>).</summary>
    public (int Kind, float[] Numbers) Numbers(AttenuationCurve curve)
    {
        int i = (int)curve switch { 0 => 0, 1 => 1, 2 => 2, 4 => 3, 7 => 4, _ => throw new ArgumentOutOfRangeException(nameof(curve)) }; var (kind, p) = Curve(i); var r = new float[kind switch { 0 => 2, 1 or 3 => 5, 2 or 4 => 3, 5 => 1, _ => 0 }];
        for (int n = 0; n < r.Length; n++) r[n] = _f.F32(p + 4 * n); return (kind, r);
    }
}

/// <summary>
/// How all sounds change with the distance ("ATRA", .baatarc; read at 0x7100f29ae4 and 0x7101a059b8). The game has one,
/// Sound/Attenuation/Attenuation.Product.110.baatarc.
/// </summary>
public sealed class AttenuationFile
{
    /// <summary>What alto::System::initialize 0x7100f28c1c puts in front of the name of the sound settings, and behind it.</summary>
    public static string PathOf(string config) => config == "altoConfig" ? "Sound/Attenuation/Attenuation.baatarc" : $"Sound/Attenuation/Attenuation.{config}.baatarc";

    private readonly FileData _f; private readonly uint _buckets;

    /// <exception cref="ResourceLoadException">The game does not use the file.</exception>
    public AttenuationFile(ReadOnlyMemory<byte> data)
    {
        _f = new FileData(data, "attenuation"); if (_f.U32(0) != 0x41525441) throw _f.Broken("not ATRA"); if (_f.U32(4) != 2) throw _f.Broken($"the unknown version {_f.U32(4)}"); _buckets = _f.U32(12);
    }

    /// <summary>Looks up a sound by <see cref="AudioMetadata.NameHash"/>. Null for a sound that is not there: the distance does not change it in this way.</summary>
    public SoundAttenuation? Find(uint nameHash)
    {
        if (_buckets == 0) return null; uint i = nameHash % _buckets;
        for (uint steps = 0; steps <= _buckets; steps++)         // each place: the next one (0: none), the number of the sound, and its hash
        {
            if (_f.U32(0x14 + 8L * i) == nameHash) return new(_f, (int)(0x10 + 8L * _buckets + 0x14 * _f.U16(0x12 + 8L * i)));
            i = _f.U16(0x10 + 8L * i); if (i == 0) return null;
        }
        throw _f.Broken("a chain without an end");
    }

    /// <summary>The hashes of all sounds.</summary>
    public IEnumerable<uint> NameHashes { get { for (uint i = 0; i < _buckets; i++) if (_f.U32(0x14 + 8L * i) != 0) yield return _f.U32(0x14 + 8L * i); } }
}
