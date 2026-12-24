using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.Effects;

/// <summary>Where particles start (the table of functions at 0x7104616c58, nn::vfx2::detail::EmitterCalculator::CalculateEmit...).</summary>
public enum EmissionShape : byte
{
    Point, Circle, CircleEquallyDivided, CircleFill, Sphere, SphereEqually32Divided, SphereEqually64Divided, SphereFill, Cylinder, CylinderFill, Box, BoxFill, Line, LineEquallyDivided, Rectangle, Primitive,
}
/// <summary>What moves the particles.</summary>
public enum EmitterCalculation : byte { Cpu = 0, ComputeShader = 1, VertexShader = 2 }
/// <summary>How the particles follow the emitter once they are there.</summary>
public enum EmitterFollow : byte { All = 0, None = 1, PositionOnly = 2 }
/// <summary>What the random numbers of an emitter start from.</summary>
public enum EmitterSeed : byte { Random = 0, OfEmitterSet = 1, Fixed = 2 }
/// <summary>Where a color or an alpha comes from.</summary>
public enum EmitterColorKind : byte { Fixed = 0, Keys = 2, RandomKey = 3 }

/// <summary>One of the six textures of an emitter: which one, and how it moves.</summary>
public sealed class EmitterTexture
{
    private readonly EffectData _f; private readonly int _info, _pattern, _uv;
    internal EmitterTexture(EffectData f, int i) { _f = f; Index = i; _info = 0x1028 + 0x10 * i; _pattern = 0x140 + 0x90 * i; _uv = 0x4a0 + 0x50 * i; }
    public int Index { get; }
    /// <summary>The id that <see cref="EffectFile.GetTextureName"/> gives the name for. Null: none.</summary>
    public ulong? Id => _f.U64(0xf98 + 0x18 * Index) is var u && u != ulong.MaxValue ? u : null;
    /// <summary>0: no pictures in a row, 1: over the life of a particle, 2: over a time, 3: a random one, 4: a random one from all, 5 and 6: with an array texture.</summary>
    public byte PatternKind => _f.U8(_info);
    public bool Scrolls => _f.U8(_info + 1) != 0;
    public bool Rotates => _f.U8(_info + 2) != 0;
    public bool Scales => _f.U8(_info + 3) != 0;
    /// <summary>How the texture repeats: 0: once, 1: twice up, 2: twice across, 3: both.</summary>
    public byte Repeat => _f.U8(_info + 4);
    public bool IsMirroredAtRandomU => _f.U8(_info + 5) != 0;
    public bool IsMirroredAtRandomV => _f.U8(_info + 6) != 0;
    /// <summary>A flag for the shader of the emitter (ShaderFlag::Initialize 0x710000e388, bits 44 to 49).</summary>
    public bool ShaderFlag => _f.U8(_info + 7) != 0;
    /// <summary>How many pictures the pattern has. (For kind 4 the game sets it to <see cref="PatternTableCount"/>.)</summary>
    public float PatternCount => _f.F32(_pattern);
    public float PatternTableCount => _f.F32(_pattern + 8);
    /// <summary>The pictures of the pattern, one behind the other (32 at most).</summary>
    public IReadOnlyList<int> PatternTable => [.. Enumerable.Range(0, 32).Select(i => _f.I32(_pattern + 0x10 + 4 * i))];
    /// <summary>The way of a frame, the start, and how far the start may be off by chance.</summary>
    public Vector2 ScrollAdd => _f.Vector2(_uv);
    public Vector2 ScrollStart => _f.Vector2(_uv + 8);
    public Vector2 ScrollRandom => _f.Vector2(_uv + 0x10);
    public Vector2 ScaleAdd => _f.Vector2(_uv + 0x18);
    public Vector2 ScaleStart => _f.Vector2(_uv + 0x20);
    public Vector2 ScaleRandom => _f.Vector2(_uv + 0x28);
    /// <summary>x: the turn of a frame, y: the start, z: how far the start may be off by chance.</summary>
    public Vector3 Rotation => _f.Vector3(_uv + 0x30);
    /// <summary>How often the texture fits across and up a particle, as <see cref="Repeat"/> says.</summary>
    public Vector2 RepeatScale => _f.Vector2(_uv + 0x40);
}

/// <summary>A shader of an emitter: its place in the shaders of the file, or in the list of keys of shaders that are elsewhere.</summary>
public readonly record struct EmitterShader(int Index, bool IsInFile);

/// <summary>
/// An emitter: particles of one kind (nn::vfx2::EmitterResource, block "EMTR").
/// The numbers are as the game holds them once it has loaded the file: nn::vfx2::EmitterResource::UpdateParams (0x710000bbe4) changes some of them, see <see cref="RawData"/>.
/// </summary>
public sealed class Emitter
{
    /// <summary>The numbers that the game reads.</summary>
    internal const int Size = 0x1080;
    private readonly EffectData _f;
    private readonly byte[] _d;
    private readonly List<EmitterField> _fields = [];
    private readonly EmitterAnimation?[] _animations = new EmitterAnimation?[14];

    internal Emitter(EffectBlock b, ParticleFile file, Emitter? parent)
    {
        Parent = parent;
        uint size = Math.Max(b.Size, 0x20), at = b.File.U32(b.At + 0x14), next = b.File.U32(b.At + 0x10);
        // the block ends with its numbers or with its first section, whose place counts from the block, too
        long numbers = (next != EffectBlock.None && next > at ? Math.Min(next, size) : size) - (long)at;
        _d = b.File.Slice(b.DataAt, Math.Max(numbers, Size)).ToArray(); _f = new(_d);

        (EmitterPluginKind Kind, long At, long Size)? plugin = null; EmitterField?[] fields = new EmitterField?[10];
        foreach (var s in b.List(0x10))
        {
            long d = s.DataAt, n = (long)s.Size - s.File.U32(s.At + 0x14); uint k = s.Kind;
            int animation = Array.IndexOf(AnimationBlocks, k), field = Array.IndexOf(FieldBlocks, k);
            if (animation >= 0) _animations[animation] = new((EmitterAnimationKind)animation, s.File, d, n);
            else if (field >= 0) fields[field] = field switch
            {
                0 => new CollisionField(s.File, d), 1 => new NoiseField(s.File, d), 2 => new RandomField(s.File, d), 3 => new MagnetField(s.File, d), 4 => new SpinField(s.File, d),
                5 => new ConvergenceField(s.File, d), 6 => new CurlNoiseField(s.File, d), 7 => new PositionField(s.File, d), _ => new CustomField(s.File, d, n, field == 8),
            };
            else if (k == EffectBlock.Name("EP01") || k == EffectBlock.Name("EP02") || k == EffectBlock.Name("EP03") || k == EffectBlock.Name("EP04")) plugin = ((EmitterPluginKind)((k >> 24) - '0'), d, n);
            else if (k == EffectBlock.Name("CSDP")) CustomShaderData = s.File.Slice(d, (long)s.Size - 0x20);
            else if (k == EffectBlock.Name("CADP")) CustomActionData = s.File.Slice(d, n);
            else if (k == EffectBlock.Name("CUDP")) CustomUserData = s.File.Slice(d, n);
        }
        _fields.AddRange(fields.OfType<EmitterField>()); Fields = _fields;
        if (PrimitiveId is { } p) EmissionPrimitive = file.FindPrimitive(p);
        if (_f.U8(0xdf9) != 0 && TrimmingPrimitiveId is { } t) TrimmingPrimitive = file.FindTrimmingPrimitive(t);
        if (ParticlePrimitiveId is { } q && (plugin == null || plugin.Value.Kind == EmitterPluginKind.AreaLoop)) ParticleModel = file.FindModel(q);   // Setup (0x710000b710): ribbons have no models
        IsOneTimeInFile = _f.U8(0xd48) != 0; EndsWithFadeInFile = _f.U8(0xdf8) != 0;
        Update();
        MaxParticleLife = this[EmitterAnimationKind.ParticleLife] is { } life ? (int)life.Largest : _f.I32(0xe08);
        MaxEmissionRate = this[EmitterAnimationKind.EmissionRate] is { } rate ? rate.Largest : _f.F32(0xd58);
        if (plugin is { } g) Plugin = new(g.Kind, b.File, g.At, g.Size, MaxParticleLife);
    }
    // the order of nn::vfx2::EmitterResource from +0x348 on, and that of CalculateParticleBehavior
    private static readonly uint[] AnimationBlocks = [.. "EAES EAER EAET EAC0 EAC1 EATR EAPL EAA0 EAA1 EAOV EADV EASL EASS EAGV".Split(' ').Select(EffectBlock.Name)];
    private static readonly uint[] FieldBlocks = [.. "FCOL FRND FRN1 FMAG FSPN FCOV FCLN FPAD FGWD FCSF".Split(' ').Select(EffectBlock.Name)];

    private void Set(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(_d.AsSpan(at), v);
    private void Set(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(_d.AsSpan(at), v);
    private void Copy(int from, int to, int size) => _d.AsSpan(from, size).CopyTo(_d.AsSpan(to));

    /// <summary>nn::vfx2::EmitterResource::UpdateParams (0x710000bbe4), in its order.</summary>
    private void Update()
    {
        // a fixed color is the only key of its table
        if (_d[0xf44] == 0) Copy(0xf48, 0x690, 12);
        if (_d[0xf46] == 0) Copy(0xf54, 0x710, 4);
        if (_d[0xf45] == 0) Copy(0xf58, 0x790, 12);
        if (_d[0xf47] == 0) Copy(0xf64, 0x810, 4);
        for (int i = 0; i < 6; i++)
        {
            int n = 0x1028 + 0x10 * i, uv = 0x4a0 + 0x50 * i;
            if (_d[n + 4] < 4) { Set(uv + 0x40, _d[n + 4] is 1 or 3 ? 2f : 1f); Set(uv + 0x44, _d[n + 4] is 2 or 3 ? 2f : 1f); }
            if (_d[n + 1] == 0) _d.AsSpan(uv, 0x18).Clear();
            if (_d[n + 2] == 0) _d.AsSpan(uv + 0x30, 12).Clear();
            if (_d[n + 3] == 0) { _d.AsSpan(uv + 0x18, 0x18).Clear(); Set(uv + 0x20, 1f); Set(uv + 0x24, 1f); }
        }
        for (int a = 0; a < 3; a++) if (_d[0xe00 + a] == 0) foreach (int o in (int[])[0xc10, 0xc20, 0xc30, 0xc40, 0xc60, 0xc70, 0xc80, 0xc90]) Set(o + 4 * a, o == 0xc70 ? 1f : 0f);
        // tables with fewer than 8 keys: the last one stays, at later and later times
        for (int i = 0; i < Tables.Length; i++)
        {
            uint n = _f.U32(0x80 + 4 * i); int t = Tables[i]; if (n < (i < 7 ? 1 : 2) || n > 7) continue;
            for (uint k = n; k < 8; k++) { Copy(t + 16 * ((int)n - 1), t + 16 * (int)k, 16); Set(t + 16 * (int)k + 12, (GameFloat)_f.F32(t + 16 * (int)k + 12) + (float)k); }
        }
        for (int i = 0; i < 5; i++)
        {
            Set(0xb0 + 4 * i, _d[0xe28 + i] == 0 ? 0f : i < 4 ? _f.U16(0xe34 + 2 * i) : _f.I32(0xe3c));
            Set(0xc4 + 4 * i, _d[0xe2d + i] == 0 ? 0f : 1f);
        }
        // shapes that give each particle its own place
        var shape = Shape; if (shape is not (EmissionShape.CircleEquallyDivided or EmissionShape.SphereEqually32Divided or EmissionShape.SphereEqually64Divided or EmissionShape.LineEquallyDivided or EmissionShape.Primitive)) Set(0xdcc, uint.MaxValue);
        if (shape == EmissionShape.Primitive && EmissionPrimitive == null) Set(0xd58, 1f);
        else if (_f.U32(0xdcc) == 0) switch (shape)
        {
            case EmissionShape.CircleEquallyDivided or EmissionShape.LineEquallyDivided: Set(0xd58, 1f); break;
            case EmissionShape.SphereEqually32Divided: Set(0xd58, _d[0xd93] < 8 ? SphereCounts[_d[0xd93]] : throw new ResourceLoadException("an emitter wants a sphere that the game does not have")); break;
            case EmissionShape.SphereEqually64Divided: Set(0xd58, (float)_d[0xd94]); break;
            case EmissionShape.Primitive: Set(0xd58, EmissionPrimitive!.VertexCount); break;
        }
        UpdateShaderFlags();
        if (_fields.OfType<CustomField>().FirstOrDefault(c => !c.IsWind) is { } custom) custom.RawData.Span[..4].CopyTo(_d.AsSpan(0x7c));
        // to fade out, the emitter has to end
        if (_d[0xdf8] != 0 && _d[0xd48] == 0) _d[0xdf8] = 0;
        if (_d[0xd48] != 0 && _d[0xd4a] == 0 && _f.U32(0xd54) < _f.U32(0xd60)) Copy(0xd54, 0xd60, 4);
    }
    private static readonly int[] Tables = [0x690, 0x710, 0x790, 0x810, 0x8d0, 0x950, 0x9d0, 0xa50, 0xad0, 0xb50];
    private static readonly float[] SphereCounts = [2, 3, 4, 6, 8, 12, 20, 32];

    /// <summary>nn::vfx2::detail::ShaderFlag::Initialize (0x710000e388): what the shaders of the emitter need to know, three numbers of flags that come before its other numbers.</summary>
    private void UpdateShaderFlags()
    {
        uint a = 0, b = 0, c = 0;
        if (_d[0xd49] != 0) a |= 8;
        if (_d[0xf8f] < 0x10) a |= 1;
        a |= (_d[0xf8f] >> 4) switch { 1 => 2u, 2 => 4u, _ => 0 };
        for (int i = 0; i < 3; i++) { byte w = _d[0xe49 + i]; if (w < 0x10) c |= 0x1000u << 3 * i; c |= (w >> 4) switch { 2 => 0x2000u << 3 * i, 4 => 0x4000u << 3 * i, _ => 0 }; }
        // the first five bits of a texture are 0x10 << 4 * i, but each second and later one leaves a bit free for the kinds behind it
        uint[] first = [0x10, 0x100, 0x1000, 0x10000, 0x100000, 0x1000000];
        for (int i = 0; i < 6; i++)
        {
            int n = 0x1028 + 0x10 * i, t = 0x140 + 0x90 * i;
            switch (_d[n])
            {
                case 1: a |= first[i]; break;
                case 2: a |= first[i] << 1; break;
                case 3: a |= first[i] << 2; break;
                case 4:
                    a |= first[i] << 3;
                    GameFloat count = _f.F32(t + 8);
                    if (count > 0f) for (int k = 0; ;)
                    {
                        if (t + 0x10 + 4 * k + 4 > Size) throw new ResourceLoadException("an emitter has a texture with too many pictures");
                        Set(t + 0x10 + 4 * k, (uint)k); k++;
                        // the pictures of one texture can go on over the count of the next one
                        count = _f.F32(t + 8); if (!((GameFloat)(float)k < count)) break;
                    }
                    Set(t, (float)count); break;
                case 6: b |= 0x200000u << i; break;
            }
            if (_d[n + 5] != 0) b |= 1u << 2 * i;
            if (_d[n + 6] != 0) b |= 2u << 2 * i;
            if (_d[n + 7] != 0) b |= 0x1000u << i;
        }
        for (int i = 0; i < 3; i++) if (_d[0xdfd + i] != 0) a |= 0x10000000u << i;
        if (_d[0xe03] != 0) b |= 0x40000;
        if (_d[0xdfc] == 1) b |= 0x100000; else if (_d[0xdfc] == 0) b |= 0x80000;
        if (_d[0xe04] != 0) c |= 1;
        if (Has<NoiseField>()) c |= 2;
        if (Has<RandomField>()) c |= 0x100;
        if (Has<PositionField>()) c |= 4;
        if (Has<MagnetField>()) c |= 8;
        if (Has<ConvergenceField>()) c |= 0x10;
        if (Has<SpinField>()) c |= 0x20;
        if (Has<CollisionField>()) c |= 0x40;
        if (Has<CurlNoiseField>()) c |= 0x80;
        if (_d[0xca3] < 3) c |= _d[0xca3] switch { 0 => 0x200u, 1 => 0x800u, _ => 0x400u };
        Set(0x70, a); Set(0x74, b); Set(0x78, c);
    }
    private bool Has<T>() where T : EmitterField => _fields.Any(f => f is T);

    public string Name => _f.Text(0x10);
    /// <summary>The emitter whose particles this one runs on. Null: none.</summary>
    public Emitter? Parent { get; }
    /// <summary>Emitters that run on each particle of this one.</summary>
    public IReadOnlyList<Emitter> Children { get; internal set; } = [];
    /// <summary>
    /// All numbers of the emitter, as the game holds them (nn::vfx2::EmitterResource::GetResEmitter). From 0x70 on, 0xca0 bytes go to the shaders as they are ("sysEmitterStaticUniformBlock").
    /// Against the file: the flags at 0x70 are set, fixed colors are put into the tables, what is switched off is 0 (or 1 for a scale), tables are filled up to 8 keys, and a few numbers are kept in reach.
    /// </summary>
    public ReadOnlyMemory<byte> RawData => _d;
    /// <summary>Numbers for the shaders of the graphics chip, 4 floats each.</summary>
    public ReadOnlyMemory<byte> ShaderData => _d.AsMemory(0x70, 0xca0);

    public IReadOnlyList<EmitterField> Fields { get; }
    /// <summary>The curves that the emitter has.</summary>
    public IEnumerable<EmitterAnimation> Animations => _animations.OfType<EmitterAnimation>();
    public EmitterAnimation? this[EmitterAnimationKind kind] => _animations[(int)kind];
    public EmitterPlugin? Plugin { get; }
    /// <summary>"CSDP": numbers for the shaders that were written for this game.</summary>
    public ReadOnlyMemory<byte> CustomShaderData { get; }
    /// <summary>"CADP": numbers for a function of the game, see <see cref="CustomActionIndex"/>.</summary>
    public ReadOnlyMemory<byte> CustomActionData { get; }
    /// <summary>"CUDP"</summary>
    public ReadOnlyMemory<byte> CustomUserData { get; }

    // --- how it runs
    /// <summary>The bit for the pass that it is drawn in.</summary>
    public byte DrawPath => _d[0xca1];
    public EmitterFollow Follow => (EmitterFollow)_d[0xca2];
    public EmitterCalculation Calculation => (EmitterCalculation)_d[0xca3];
    public EmitterSeed SeedKind => (EmitterSeed)_d[0xca4];
    public int Seed => _f.I32(0xcb0);
    /// <summary>The place, turn and scale of the emitter are made up anew each time that it emits.</summary>
    public bool ChangesPlaceWithEachEmission => _d[0xca5] != 0;
    public bool FadesInAlpha => _d[0xca9] != 0;
    public bool FadesInScale => _d[0xcaa] != 0;
    public bool FadesOutAlpha => _d[0xcab] != 0;
    public bool FadesOutScale => _d[0xcac] != 0;
    /// <summary>In frames.</summary>
    public int FadeOutTime => _f.I32(0xcb8);
    public int FadeInTime => _f.I32(0xcbc);
    /// <summary>What <see cref="Name"/>s the particles start with, before the emitter set changes them.</summary>
    public Vector3 Translation => _f.Vector3(0xcc0);
    public Vector3 TranslationRandom => _f.Vector3(0xccc);
    /// <summary>In radians.</summary>
    public Vector3 Rotation => _f.Vector3(0xcd8);
    public Vector3 RotationRandom => _f.Vector3(0xce4);
    public Vector3 Scale => _f.Vector3(0xcf0);
    /// <summary>The colors of the emitter, which its particles are taken times. W is the alpha.</summary>
    public Vector4 EmitterColor0 => new(_f.Vector3(0xcfc), _f.F32(0xd08));
    public Vector4 EmitterColor1 => new(_f.Vector3(0xd0c), _f.F32(0xd18));

    // --- what a child takes over from the particle that it runs on (Emitter::InheritParentParticleInfo)
    public bool InheritsVelocity => _d[0xd30] != 0;
    public bool InheritsScale => _d[0xd31] != 0;
    public bool InheritsRotation => _d[0xd32] != 0;
    public bool InheritsColor0 => _d[0xd34] != 0;
    public bool InheritsColor1 => _d[0xd35] != 0;
    public bool InheritsAlpha0 => _d[0xd36] != 0;
    public bool InheritsAlpha1 => _d[0xd37] != 0;
    /// <summary>For a child: each particle of the parent has an emitter of its own.</summary>
    public bool RunsOnEachParticle => _d[0xd3c] != 0;
    public float InheritedVelocityRate => _f.F32(0xd40);
    public float InheritedScaleRate => _f.F32(0xd44);

    // --- when it emits
    /// <summary>It emits for <see cref="EmissionTime"/> frames, not for ever.</summary>
    public bool IsOneTime => _d[0xd48] != 0;
    /// <summary>Gravity counts in the world, not as the emitter is turned.</summary>
    public bool HasWorldGravity => _d[0xd49] != 0;
    /// <summary>The first frame, and how many frames it emits. For a child that runs on each particle: the start in percent of the life of the particle is <see cref="StartPercent"/>.</summary>
    public uint StartFrame => _f.U32(0xd4c);
    public uint StartPercent => _f.U32(0xd50);
    public int EmissionTime => _f.I32(0xd54);
    /// <summary>Particles each time that it emits.</summary>
    public float EmissionRate => _f.F32(0xd58);
    /// <summary>It emits by the way that the emitter goes, not by time: the way of a particle, the most and the least way of a frame, and below what a way counts as none.</summary>
    public bool EmitsByDistance => _d[0xd5c] != 0;
    public float DistanceUnit => _f.F32(0xd7c);
    public float DistanceMax => _f.F32(0xd80);
    public float DistanceMin => _f.F32(0xd84);
    public float DistanceMargin => _f.F32(0xd88);
    /// <summary>Frames that it waits between two times. 0: it emits in each frame.</summary>
    public int EmissionInterval => _f.I32(0xd60);
    public int EmissionIntervalRandom => _f.I32(0xd64);
    /// <summary>How far a particle starts off its place, by chance.</summary>
    public float PositionRandom => _f.F32(0xd68);
    public float GravityScale => _f.F32(0xd6c);
    public Vector3 GravityDirection => _f.Vector3(0xd70);
    /// <summary>0: no limit but the one that the game works out from rate and life.</summary>
    public int MaxParticles => _f.I32(0xd8c);

    // --- where it emits
    public EmissionShape Shape => (EmissionShape)_d[0xd90];
    public bool StartsArcAtRandom => _d[0xd91] != 0;
    /// <summary>1: a part of the sphere is given as <see cref="Latitude"/> around <see cref="LatitudeAxis"/>, not as an arc.</summary>
    public byte ArcKind => _d[0xd92];
    /// <summary>For <see cref="EmissionShape.SphereEqually32Divided"/>: which one of the eight spheres with 2, 3, 4, 6, 8, 12, 20 and 32 places.</summary>
    public byte SphereTable => _d[0xd93];
    /// <summary>For <see cref="EmissionShape.SphereEqually64Divided"/>.</summary>
    public byte SphereDivisions => _d[0xd94];
    /// <summary>0 to 5: +x, -x, +y, ... as the game's switch has them.</summary>
    public byte LatitudeAxis => _d[0xd95];
    public float ArcStart => _f.F32(0xd98);
    public float Latitude => _f.F32(0xd9c);
    public float ArcWidth => _f.F32(0xda0);
    /// <summary>For the filled shapes: how much of the inside is left empty.</summary>
    public float Hollow => _f.F32(0xda8);
    public float LineCenter => _f.F32(0xdac);
    public float LineLength => _f.F32(0xdb0);
    public Vector3 ShapeSize => _f.Vector3(0xdb4);
    public Vector3 ShapeScale => _f.Vector3(0xdc0);
    /// <summary>For the shapes that are divided: 0: all places at once, 1: one after the other, 2: by chance. -1 for the other shapes.</summary>
    public int DivisionOrder => _f.I32(0xdcc);
    /// <summary>For <see cref="EmissionShape.CircleEquallyDivided"/> and <see cref="EmissionShape.LineEquallyDivided"/>.</summary>
    public int CircleDivisions => _f.I32(0xdd8);
    public int LineDivisions => _f.I32(0xde0);
    private ulong? Id(int at) => _f.U64(at) is var u && u != ulong.MaxValue ? u : null;
    /// <summary>The shape that it emits from, for <see cref="EmissionShape.Primitive"/>.</summary>
    public ulong? PrimitiveId => Id(0xdd0);
    /// <summary>The shape of <see cref="PrimitiveId"/>.</summary>
    public ParticlePrimitive? EmissionPrimitive { get; }

    // --- a particle
    /// <summary>The particles live on when the emitter ends. The game switches this off for an emitter that does not end.</summary>
    public bool HasEndlessParticles => _d[0xdf8] != 0;
    /// <summary>A shape for each particle: the id of a model of <see cref="ParticleFile.Models"/>. Null: a square.</summary>
    public ulong? ParticlePrimitiveId => Id(0xe18);
    public ParticleModel? ParticleModel { get; }
    public ulong? TrimmingPrimitiveId => Id(0xe20);
    public ParticlePrimitive? TrimmingPrimitive { get; }
    public bool RotatesX => _d[0xe00] != 0;
    public bool RotatesY => _d[0xe01] != 0;
    public bool RotatesZ => _d[0xe02] != 0;
    public bool TurnsBackAtRandomX => _d[0xdfd] != 0;
    public bool TurnsBackAtRandomY => _d[0xdfe] != 0;
    public bool TurnsBackAtRandomZ => _d[0xdff] != 0;
    /// <summary>In frames.</summary>
    public int ParticleLife => _f.I32(0xe08);
    /// <summary>In percent of the life.</summary>
    public byte ParticleLifeRandom => _d[0xe0c];
    /// <summary>The most that the life can be: with a curve for it, the largest of its keys.</summary>
    public int MaxParticleLife { get; }
    public float MaxEmissionRate { get; }
    /// <summary>How much slower or faster a particle can run, by chance.</summary>
    public float MomentumRandom => _f.F32(0xe10);
    /// <summary>How fast a particle starts: away from the shape, away from the y-axis of the emitter, and in a direction.</summary>
    public float AllDirectionVelocity => _f.F32(0xefc);
    public float HorizontalVelocity => _f.F32(0xf14);
    public float DesignatedVelocity => _f.F32(0xf00);
    public Vector3 DesignatedDirection => _f.Vector3(0xf04);
    /// <summary>How far a particle may be off <see cref="DesignatedDirection"/> by chance, in degrees.</summary>
    public float DesignatedDirectionAngle => _f.F32(0xf10);
    /// <summary>How fast it can start along each axis by chance, besides.</summary>
    public Vector3 AxisVelocityRandom => _f.Vector3(0xf18);
    /// <summary>How much slower a particle can start by chance, in percent.</summary>
    public float VelocityRandom => _f.F32(0xf24);
    /// <summary>How much of the speed of the emitter itself its particles take along, and the most that they do.</summary>
    public float EmitterVelocityRate => _f.F32(0xf28);
    public float EmitterVelocityMax => _f.F32(0xf2c);
    /// <summary>What is left of the speed after each frame.</summary>
    public float AirResistance => _f.F32(0xf0);
    public Vector3 ParticleScale => _f.Vector3(0xf68);
    /// <summary>In percent.</summary>
    public Vector3 ParticleScaleRandom => _f.Vector3(0xf74);
    /// <summary>A turn, in radians: at the start, how far off by chance, for each frame, and by chance for each frame.</summary>
    public Vector3 ParticleRotation => _f.Vector3(0xc10);
    public Vector3 ParticleRotationRandom => _f.Vector3(0xc20);
    public Vector3 ParticleRotationAdd => _f.Vector3(0xc30);
    public Vector3 ParticleRotationAddRandom => _f.Vector3(0xc40);
    /// <summary>What is left of <see cref="ParticleRotationAdd"/> after each frame.</summary>
    public float ParticleRotationResistance => _f.F32(0xc3c);

    // --- colors and size over the life
    public EmitterColorKind Color0Kind => (EmitterColorKind)_d[0xf44];
    public EmitterColorKind Color1Kind => (EmitterColorKind)_d[0xf45];
    public EmitterColorKind Alpha0Kind => (EmitterColorKind)_d[0xf46];
    public EmitterColorKind Alpha1Kind => (EmitterColorKind)_d[0xf47];
    /// <summary>The colors if they are fixed. W is the alpha.</summary>
    public Vector4 Color0 => new(_f.Vector3(0xf48), _f.F32(0xf54));
    public Vector4 Color1 => new(_f.Vector3(0xf58), _f.F32(0xf64));
    public float ColorScale => _f.F32(0x680);
    /// <summary>Keys over the life of a particle (0 to 1), or over a loop. An alpha is the first value.</summary>
    public ParticleTable Color0Table => new(_f, 0, 0x80, 0x690, 0xe40);
    public ParticleTable Alpha0Table => new(_f, 1, 0x84, 0x710, 0xe41);
    public ParticleTable Color1Table => new(_f, 2, 0x88, 0x790, 0xe42);
    public ParticleTable Alpha1Table => new(_f, 3, 0x8c, 0x810, 0xe43);
    public ParticleTable ScaleTable => new(_f, 4, 0x90, 0x8d0, 0xe44);
    /// <summary>Five more tables that only the shaders read.</summary>
    public IReadOnlyList<ParticleTable> ShaderTables => [.. Enumerable.Range(5, 5).Select(i => new ParticleTable(_f, -1, 0x80 + 4 * i, Tables[i], -1))];

    /// <summary>A wave that alpha and size swing with: 0: a sine, 1: a saw, 2: a rectangle.</summary>
    public byte FluctuationWave => (byte)(_d[0xf8f] >> 4);
    public bool FluctuatesAlpha => _d[0xf8c] != 0;
    public bool FluctuatesScaleX => _d[0xf8d] != 0;
    public bool FluctuatesScaleY => _d[0xf8e] != 0;
    /// <summary>How far, how many frames, how far each particle is off by chance, and where it starts. Alpha takes the first number.</summary>
    public Vector2 FluctuationAmplitude => _f.Vector2(0x110);
    public Vector2 FluctuationCycle => _f.Vector2(0x118);
    public Vector2 FluctuationPhaseRandom => _f.Vector2(0x120);
    public Vector2 FluctuationPhase => _f.Vector2(0x128);

    // --- what it is drawn with
    public IReadOnlyList<EmitterTexture> Textures => _textures ??= [.. Enumerable.Range(0, 6).Select(i => new EmitterTexture(_f, i))];
    private EmitterTexture[]? _textures;
    private EmitterShader? Shader(int i) => _f.I32(0xe5c + 4 * i) is var n && n == -1 ? null : new EmitterShader(n, _d[0xe51 + i] != 0);
    /// <summary>The shaders for the three passes (EmitterResource::UpdateShaderResource 0x710000b79c). The first has to be there.</summary>
    public IReadOnlyList<EmitterShader?> Shaders => [Shader(0), Shader(1), Shader(2)];
    /// <summary>The compute shaders for the three passes.</summary>
    public IReadOnlyList<EmitterShader?> ComputeShaders => [Shader(3), Shader(4), Shader(5)];
    /// <summary>What the flags at the start of the numbers for the shaders are.</summary>
    public (uint First, uint Second, uint Third) ShaderFlags => (_f.U32(0x70), _f.U32(0x74), _f.U32(0x78));
    /// <summary>The first number of the "FCSF" field.</summary>
    public uint CustomFieldFlags => _f.U32(0x7c);
    /// <summary>Which function of the game the emitter calls. 0: none.</summary>
    public int CustomActionIndex => _f.I32(0xef8);

    internal bool IsOneTimeInFile { get; }
    internal bool EndsWithFadeInFile { get; }
    public override string ToString() => $"{Name}: {Shape}, {Fields.Count} fields, {Animations.Count()} curves, {Children.Count} children";
}

/// <summary>Up to 8 keys of an emitter for its particles.</summary>
public sealed class ParticleTable
{
    internal ParticleTable(EffectData f, int loop, int count, int keys, int interpolation)
    {
        Count = f.I32(count); Keys = new(f, keys, (uint)Math.Clamp(Count, 0, 8), interpolation < 0 ? 0u : f.U8(interpolation), true); if (loop < 0) return;
        Loops = f.U8(0xe28 + loop) != 0; StartsAtRandom = f.U8(0xe2d + loop) != 0; LoopLength = loop < 4 ? f.U16(0xe34 + 2 * loop) : f.I32(0xe3c);
    }
    public int Count { get; }
    public EmitterKeys Keys { get; }
    public bool Loops { get; }
    public bool StartsAtRandom { get; }
    public int LoopLength { get; }
    /// <summary>The value for a particle that is <paramref name="time"/> frames old and lives for <paramref name="life"/> frames. <paramref name="random"/>: its first random number, 0 to 1.</summary>
    public Vector3? At(float time, float life, float random = 0)
    {
        GameFloat length = (float)LoopLength;
        GameFloat t = Loops && LoopLength > 0 ? EmitterMath.Remainder((GameFloat)random * (StartsAtRandom ? 1f : 0f) * length + time, length) / length : (GameFloat)time / life;
        return Keys.At(t, out _);
    }
}
