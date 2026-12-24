using System.Numerics;

namespace MSysROMSharp.Effects;

/// <summary>
/// Something that moves the particles of an emitter on their way (blocks "FRND", "FMAG", ...). The game takes them in the order of nn::vfx2::detail::EmitterCalculator::CalculateParticleBehavior (0x7100018280),
/// whatever their order in the file.
/// </summary>
public abstract class EmitterField
{
    private protected EmitterField(EffectData f, long at, long size) => RawData = f.Slice(at, size);
    /// <summary>All bytes of the field.</summary>
    public ReadOnlyMemory<byte> RawData { get; }
}

/// <summary>"FCOL": a floor (CalculateParticleBehaviorFieldCollision 0x71000175cc).</summary>
public sealed class CollisionField : EmitterField
{
    internal CollisionField(EffectData f, long at) : base(f, at, 0x14)
    { Kills = f.U8(at) == 1; IsKnownKind = f.U8(at) <= 1; InWorld = f.U8(at + 1) != 0; Height = f.F32(at + 4); Restitution = f.F32(at + 8); MaxBounces = f.I32(at + 0xc); Friction = f.F32(at + 0x10); }
    /// <summary>A particle that comes under the floor ends there. Otherwise it bounces.</summary>
    public bool Kills { get; }
    /// <summary>The game does nothing with a kind that it does not know.</summary>
    public bool IsKnownKind { get; }
    /// <summary>The height counts in the world, not from the emitter.</summary>
    public bool InWorld { get; }
    public float Height { get; }
    /// <summary>What a bounce leaves of the speed upwards.</summary>
    public float Restitution { get; }
    /// <summary>-1: no limit.</summary>
    public int MaxBounces { get; }
    /// <summary>What a bounce leaves of the speed along the floor.</summary>
    public float Friction { get; }
}

/// <summary>"FRND": noise on the speed that goes on smoothly (CalculateGpuNoise 0x710001aa10).</summary>
public sealed class NoiseField : EmitterField
{
    internal NoiseField(EffectData f, long at) : base(f, at, 0xd4)
    {
        IsSameForAll = f.U8(at) == 0; HasDetail = f.U8(at + 1) != 0; HasAirResistance = f.U8(at + 2) != 0;
        Period = f.I32(at + 0x10); PhaseStep = f.F32(at + 0x14); PhaseSpread = f.F32(at + 0x18); Values = [.. Enumerable.Range(0, 8).Select(i => f.F32(at + 0x1c + 4 * i))]; Power = new(f, at + 0x3c, f.Vector3(at + 4));
    }
    /// <summary>All particles feel the same noise.</summary>
    public bool IsSameForAll { get; }
    /// <summary>The noise is made of several waves (RandFunc), not of one.</summary>
    public bool HasDetail { get; }
    /// <summary>The air resistance of the emitter works on the noise, too.</summary>
    public bool HasAirResistance { get; }
    /// <summary>Frames of a wave.</summary>
    public int Period { get; }
    /// <summary>In hundredths of the period.</summary>
    public float PhaseStep { get; }
    public float PhaseSpread { get; }
    /// <summary>Four shares and four speeds of the waves.</summary>
    public IReadOnlyList<float> Values { get; }
    public EmitterFieldValue Power { get; }
}

/// <summary>"FRN1": a push in a random direction every few frames.</summary>
public sealed class RandomField : EmitterField
{
    internal RandomField(EffectData f, long at) : base(f, at, 0xa8) { Interval = f.I32(at + 0xc); Power = new(f, at + 0x10, f.Vector3(at)); }
    /// <summary>Frames between two pushes.</summary>
    public int Interval { get; }
    public EmitterFieldValue Power { get; }
}

/// <summary>"FMAG": pulls the speed towards a point (CalculateParticleBehaviorFieldMagnet 0x7100016a10).</summary>
public sealed class MagnetField : EmitterField
{
    internal MagnetField(EffectData f, long at) : base(f, at, 0xb4)
    { FollowsEmitter = f.U8(at) != 0; PullsX = f.U8(at + 1) != 0; PullsY = f.U8(at + 2) != 0; PullsZ = f.U8(at + 3) != 0; Position = f.Vector3(at + 8); Power = new(f, at + 0x14, new(f.F32(at + 4), 0, 0)); NeedsTarget = f.U8(at + 0xac) != 0; }
    /// <summary>For particles that are calculated by the graphics chip: the point moves with the emitter.</summary>
    public bool FollowsEmitter { get; }
    public bool PullsX { get; }
    public bool PullsY { get; }
    public bool PullsZ { get; }
    /// <summary>The point, from the emitter on.</summary>
    public Vector3 Position { get; }
    /// <summary>First value: how much of the way to the point the speed takes over.</summary>
    public EmitterFieldValue Power { get; }
    /// <summary>The game has to give the emitter set a target; the point counts from there.</summary>
    public bool NeedsTarget { get; }
}

/// <summary>"FSPN": turns the particles around an axis (CalculateParticleBehaviorFieldSpin 0x71000170cc).</summary>
public sealed class SpinField : EmitterField
{
    internal SpinField(EffectData f, long at) : base(f, at, 0x13c) { Axis = f.I32(at + 4); Rotation = new(f, at + 0xc, new(f.F32(at), 0, 0)); Outward = new(f, at + 0xa4, new(f.F32(at + 8), 0, 0)); }
    /// <summary>0: x, 1: y, 2: z.</summary>
    public int Axis { get; }
    /// <summary>First value: the turn of a frame. A fixed one is in radians, one with keys in degrees.</summary>
    public EmitterFieldValue Rotation { get; }
    /// <summary>First value: the way of a frame out from the axis.</summary>
    public EmitterFieldValue Outward { get; }
}

/// <summary>"FCOV": moves the particles to a point (CalculateParticleBehaviorFieldConvergence 0x710001795c).</summary>
public sealed class ConvergenceField : EmitterField
{
    internal ConvergenceField(EffectData f, long at) : base(f, at, 0xac) { FollowsEmitter = f.U8(at) == 1; NeedsTarget = f.U8(at + 1) != 0; Position = f.Vector3(at + 4); Ratio = new(f, at + 0x14, new(f.F32(at + 0x10), 0, 0)); }
    /// <summary>For particles that are calculated by the graphics chip: the point moves with the emitter.</summary>
    public bool FollowsEmitter { get; }
    /// <summary>The game has to give the emitter set a target; the point counts from there.</summary>
    public bool NeedsTarget { get; }
    public Vector3 Position { get; }
    /// <summary>First value: how much of the way to the point a particle goes in a frame.</summary>
    public EmitterFieldValue Ratio { get; }
}

/// <summary>"FPAD": moves the particles as it stands (CalculateParticleBehaviorFPAD 0x7100017d34).</summary>
public sealed class PositionField : EmitterField
{
    internal PositionField(EffectData f, long at) : base(f, at, 0xa8) { InWorld = f.U8(at) != 0; Way = new(f, at + 0x10, f.Vector3(at + 4)); }
    /// <summary>The way counts in the world, not as the emitter is turned.</summary>
    public bool InWorld { get; }
    public EmitterFieldValue Way { get; }
}

/// <summary>"FCLN": noise that flows in whirls (CalculateParticleBehavior_FieldCurlNoise 0x7100000c80).</summary>
public sealed class CurlNoiseField : EmitterField
{
    internal CurlNoiseField(EffectData f, long at) : base(f, at, 0x24)
    { Interpolates = (f.U8(at) & 1) != 0; HasRandomBase = (f.U8(at + 1) & 1) != 0; InWorld = f.U8(at + 2) != 0; Speed = f.Vector3(at + 4); Influence = f.Vector3(at + 0x10); Scale = f.F32(at + 0x1c); Base = f.F32(at + 0x20); }
    public bool Interpolates { get; }
    /// <summary><see cref="Base"/> is taken times the random number of the particle.</summary>
    public bool HasRandomBase { get; }
    public bool InWorld { get; }
    /// <summary>How far the noise goes on in a frame.</summary>
    public Vector3 Speed { get; }
    public Vector3 Influence { get; }
    /// <summary>The place of a particle times this is its place in the noise.</summary>
    public float Scale { get; }
    public float Base { get; }
}

/// <summary>
/// "FGWD" and "FCSF": fields that the vfx library only hands on, to a function that the game sets (EmitterSystem +0x3b8, +0x3c0 and +0x3c8). "FCSF" also gives the emitter its first number for the shader (<see cref="Emitter.CustomFieldFlags"/>).
/// </summary>
public sealed class CustomField : EmitterField
{
    internal CustomField(EffectData f, long at, long size, bool wind) : base(f, at, Math.Max(size, wind ? 0 : 0x44)) => IsWind = wind;
    /// <summary>"FGWD"</summary>
    public bool IsWind { get; }
}

/// <summary>What the particles of an emitter are drawn as together (blocks "EP01" to "EP04").</summary>
public enum EmitterPluginKind : byte
{
    /// <summary>nn::vfx2::detail::ConnectionStripeSystem: a ribbon from particle to particle.</summary>
    ConnectionStripe = 1,
    /// <summary>nn::vfx2::detail::StripeSystem: a ribbon along the way of each particle.</summary>
    Stripe = 2,
    /// <summary>nn::vfx2::detail::SuperStripeSystem: the same with more settings.</summary>
    SuperStripe = 3,
    /// <summary>nn::vfx2::detail::AreaLoopSystem: a box that repeats around the camera.</summary>
    AreaLoop = 4,
}

/// <summary>The setting of a plugin, as the game holds it: the history is no longer than the particles live (UpdateParams).</summary>
public sealed class EmitterPlugin
{
    private readonly EffectData _f;
    internal EmitterPlugin(EmitterPluginKind kind, EffectData file, long at, long size, int life)
    {
        Kind = kind; var d = file.Slice(at, Math.Max(size, kind switch { EmitterPluginKind.ConnectionStripe => 0x1c, EmitterPluginKind.Stripe => 0x28, EmitterPluginKind.SuperStripe => 0x60, _ => 0x4c })).ToArray(); _f = new(d); RawData = d;
        int history = kind == EmitterPluginKind.SuperStripe ? 0xc : 8;
        if (kind is EmitterPluginKind.Stripe or EmitterPluginKind.SuperStripe && (GameFloat)(float)life < _f.F32(history)) System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(history), life);
    }
    public EmitterPluginKind Kind { get; }
    public ReadOnlyMemory<byte> RawData { get; }
    /// <summary>How a ribbon is turned. 1 and 2: with the emitter; others: towards the camera.</summary>
    public byte StripeKind => Is(EmitterPluginKind.AreaLoop) ? (byte)0 : _f.U8(0);
    /// <summary>2: two ribbons that cross each other.</summary>
    public byte StripeOption => Is(EmitterPluginKind.AreaLoop) ? (byte)0 : _f.U8(2);
    /// <summary>How many places of a particle its ribbon goes along. 0 if it is not that kind of ribbon.</summary>
    public int HistoryLength => Kind switch { EmitterPluginKind.Stripe => (int)_f.F32(8), EmitterPluginKind.SuperStripe => (int)_f.F32(0xc), _ => 0 };
    /// <summary>How many steps are put between two places.</summary>
    public int Divisions => Kind switch { EmitterPluginKind.ConnectionStripe => _f.I32(4), EmitterPluginKind.Stripe => (int)_f.F32(4), EmitterPluginKind.SuperStripe => _f.I32(0x1c), _ => 0 };
    /// <summary>For <see cref="EmitterPluginKind.ConnectionStripe"/>: how the particles are connected (0, 1 or 2).</summary>
    public byte ConnectionKind => Is(EmitterPluginKind.ConnectionStripe) ? _f.U8(8) : (byte)0;
    /// <summary>For <see cref="EmitterPluginKind.AreaLoop"/>: its 19 numbers (AreaLoopSystem::Draw 0x710002e27c). The sixteenth is a flag, the three behind it are turns.</summary>
    public IReadOnlyList<float> AreaValues => Is(EmitterPluginKind.AreaLoop) ? [.. Enumerable.Range(0, 19).Select(i => _f.F32(4 * i))] : [];
    private bool Is(EmitterPluginKind k) => Kind == k;
}
