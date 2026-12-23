using System.Buffers.Binary;
using System.Numerics;

namespace MSysROMSharp.Models;

/// <summary>A place a camera is at. The angles are in degrees.</summary>
public readonly record struct CameraKey(float Frame, float FieldOfView, Vector3 Position, Vector3 Target, float Twist)
{
    internal float this[int i] => i switch { 0 => FieldOfView, < 4 => Position[i - 1], < 7 => Target[i - 4], _ => Twist };
}

/// <summary>
/// The other kind of camera animation, an <see cref="EmbeddedFile"/> with ".recb" in its name, in camera files (0x7102461f2c).
/// </summary>
public sealed class CameraTrack
{
    public IReadOnlyList<CameraKey> Keys { get; }
    /// <summary>How it goes from key to key: 0 (all files of the game) or 1. The game does nothing with others.</summary>
    public int Interpolation { get; }

    /// <exception cref="ResourceLoadException">The file is too short.</exception>
    public CameraTrack(ReadOnlyMemory<byte> data)
    {
        var s = data.Span; int n = s.Length < 0x4c ? -1 : BinaryPrimitives.ReadInt32LittleEndian(s[0x40..]);
        if (n < 0 || n > (s.Length - 0x4c) / 0x28) throw new ResourceLoadException("Broken camera file: it is shorter than its keys");
        Interpolation = BinaryPrimitives.ReadUInt16LittleEndian(s[0x4a..]);
        var keys = new CameraKey[n];
        for (int i = 0; i < n; i++) { int o = 0x4c + 0x28 * i; keys[i] = new(F(s, o + 4), F(s, o + 8), V(s, o + 12), V(s, o + 24), F(s, o + 36)); }
        Keys = keys;
        static float F(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadSingleLittleEndian(s[o..]);
        static Vector3 V(ReadOnlySpan<byte> s, int o) => new(F(s, o), F(s, o + 4), F(s, o + 8));
    }

    /// <summary>The camera at a frame, with the angles in radians, without the place the game puts the whole camera to afterwards.</summary>
    /// <exception cref="ResourceLoadException"><see cref="Interpolation"/> is neither 0 nor 1, or the exe would read behind the keys.</exception>
    public CameraKey Evaluate(float frame)
    {
        int n = Keys.Count; if (Interpolation > 1) throw new ResourceLoadException($"Camera file with interpolation {Interpolation}");
        // as in the exe, the last key would be before the first one in an empty file
        if (n == 0) return Radians(new(0, 45, Vector3.UnitZ, default, 0));
        frame = (GameFloat)frame < 0 ? 0 : (GameFloat)Keys[n - 1].Frame < frame ? Keys[n - 1].Frame : frame;
        if (Interpolation == 0 ? n < 3 : n < 2 || (GameFloat)frame <= Keys[0].Frame) return Radians(Keys[0] with { Frame = frame });
        int k = 0; while (k < n - 1 && !((GameFloat)frame <= Keys[k + 1].Frame)) k++;
        if (k == n - 1) k = Interpolation == 0 ? 0 : throw new ResourceLoadException("Broken camera file: no key after a frame");
        var v = new float[8]; for (int i = 0; i < 8; i++) v[i] = Interpolation == 0 ? Spline(k, i, frame) : Hermite(k, i, frame);
        return Radians(new(frame, v[0], new(v[1], v[2], v[3]), new(v[4], v[5], v[6]), v[7]));
    }

    private static CameraKey Radians(CameraKey k) => k with { FieldOfView = (GameFloat)k.FieldOfView * 0.017453292f, Twist = (GameFloat)k.Twist * 0.017453292f };

    /// <summary>A key by its number. Before the first and after the last one they go on as if mirrored there (0x71024624d4).</summary>
    private GameFloat Key(int i, Func<CameraKey, GameFloat> of)
    {
        int last = Keys.Count - 1;
        return i < 0 ? Twice(0, -i) : i > last ? Twice(last, 2 * last - i) : of(Keys[i]);
        GameFloat Twice(int at, int other) => of(Keys[at]) + of(Keys[at]) - Key(other, of);
    }

    /// <summary>A cubic B-spline through times that need not be evenly spaced (0x710246263c).</summary>
    private GameFloat Spline(int k, int channel, GameFloat t)
    {
        GameFloat T(int i) => Key(k + i, x => x.Frame);
        GameFloat V(int i) => Key(k + i, x => x[channel]);
        GameFloat a = T(-2), b = T(-1), c = T(0), d = T(1), e = T(2), f = T(3);
        GameFloat bd = (d - t) / (d - b) * ((d - t) / (d - c)), cd = (t - b) / (d - b) * ((d - t) / (d - c)) + (t - c) / (d - c) * ((e - t) / (e - c)), dd = (t - c) / (d - c) * ((t - c) / (e - c));
        return (t - c) / (f - c) * dd * V(2) + (((f - t) / (f - c) * dd + (t - b) / (e - b) * cd) * V(1) + (V(-1) * ((d - t) / (d - a) * bd) + V(0) * ((t - a) / (d - a) * bd + (e - t) / (e - b) * cd)));
    }

    /// <summary>A cubic curve whose slope at a key comes from the keys around it (0x71024621e8).</summary>
    private GameFloat Hermite(int k, int channel, GameFloat t)
    {
        int after = k == 0 ? 2 : Math.Min(k + 2, Keys.Count - 1); if (after >= Keys.Count) throw new ResourceLoadException("Broken camera file: the game reads a third key that is not there");
        CameraKey a = Keys[k], b = Keys[k + 1];
        GameFloat u = (t - a.Frame) / ((GameFloat)b.Frame - a.Frame), two = u * (u + u), cube2 = u * two, three = u * (u * 3), square = u * u, cube = u * square;
        return (cube - square) * ((GameFloat)Keys[after][channel] - a[channel]) + ((u + (cube - two)) * ((GameFloat)b[channel] - Keys[Math.Max(k - 1, 0)][channel]) + (b[channel] * (three - cube2) + (cube2 - three + 1) * a[channel]));
    }
}
