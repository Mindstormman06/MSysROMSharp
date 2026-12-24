using System.Buffers.Binary;
using System.Numerics;

namespace MSysROMSharp.Layouts;

/// <summary>Where the parts of a material stand in the file (nn::ui2d::ResMaterial). <see cref="LayoutMaterial"/> is what the game makes of one, or of two where a part overrides another.</summary>
public sealed class LayoutMaterialData
{
    internal readonly LayoutFile File; internal readonly long At;
    internal LayoutMaterialData(LayoutFile file, long at) { File = file; At = at; Name = file.Data.Name(at, 28); Flags = file.Data.U32(at + 0x1c); }
    public string Name { get; }
    public uint Flags { get; }
    internal int Bits(int at, int count) => (int)(Flags >> at) & (1 << count) - 1;
    internal bool Bit(int at) => Bits(at, 1) != 0;
    public int TextureCount => Bits(0, 2);
    /// <summary>The size of the colours: each is 4 bytes or 4 floats, by its bit.</summary>
    internal long ColorSize { get { var d = File.Data; int kinds = d.U8(At + 0x20), n = d.U8(At + 0x21); long size = 2 + n; for (int i = 0; i < n; i++) size += (kinds >> (i & 31) & 1) != 0 ? 16 : 4; return size; } }
}

/// <summary>A texture of a material, with how it repeats and is smoothed (nn::ui2d::TexMap).</summary>
public sealed class LayoutTextureMap
{
    /// <summary>The name in the archive's textures. An animation may change it.</summary>
    public string Texture { get; internal set; } = "";
    /// <summary>Set if no archive has it. The game then draws something else.</summary>
    public bool IsMissing { get; internal set; }
    /// <summary>How the texture goes on beyond its borders: 0 the last point again, 1 repeated, 2 mirrored.</summary>
    public byte WrapU { get; internal init; } public byte WrapV { get; internal init; }
    /// <summary>What is done when it is drawn smaller or larger: 0 the nearest point, 1 smoothed.</summary>
    public byte MinFilter { get; internal init; } public byte MagFilter { get; internal init; }
    /// <summary>The bits as the game keeps them (SetWrapMode 0x710004de54, SetFilter 0x710004de70).</summary>
    public ushort Bits => (ushort)(WrapU | WrapV << 2 | MinFilter << 4 | (MagFilter & 1) << 7);
    /// <summary>For a texture that a pane is drawn into while the game runs: the number that says so. 0 for others.</summary>
    public uint DynamicSource { get; internal init; }
}

/// <summary>Moves, turns and scales the coordinates of a texture. The animations number these: 0 and 1 translate, 2 rotate, 3 and 4 scale.</summary>
public sealed class LayoutTextureTransform
{
    internal readonly float[] Values; internal LayoutTextureTransform(float[] values) => Values = values;
    public LayoutVector2 Translate => new(Values[0], Values[1]); public float Rotate => Values[2]; public LayoutVector2 Scale => new(Values[3], Values[4]);
}

/// <summary>Where the coordinates of a texture come from. <paramref name="Projection"/> is there for sources that project the texture onto the pane.</summary>
public sealed record LayoutTextureCoordinateSource(byte Kind, byte Source, byte[] RawData, LayoutTextureProjection? Projection);
public sealed record LayoutTextureProjection(LayoutVector2 Translate, LayoutVector2 Scale, uint Flags);
/// <summary>A step that mixes textures and colours. The four bytes are the operation for the colour, for the alpha, and two that are 0 in the game.</summary>
public readonly record struct LayoutCombinerStage(uint Value) { public byte ColorMode => (byte)Value; public byte AlphaMode => (byte)(Value >> 8); }
/// <summary>Points are drawn only if their alpha compares like this.</summary>
public sealed class LayoutAlphaCompare { internal byte[] Raw = null!; public ReadOnlySpan<byte> RawData => Raw; public byte Function => Raw[0]; public float Reference => BinaryPrimitives.ReadSingleLittleEndian(Raw.AsSpan(4)); }
/// <summary>How points are mixed with what is already drawn.</summary>
public readonly record struct LayoutBlend(byte Operation, byte SourceFactor, byte DestinationFactor, byte LogicOperation);

/// <summary>
/// What a picture, a text or a window is drawn with (nn::ui2d::Material::Initialize 0x71000691e0). Animations change it: <see cref="LayoutAnimator"/>.
/// The shader that belongs to it is not chosen here.
/// </summary>
public sealed class LayoutMaterial
{
    /// <summary>The name that animations look for.</summary>
    public string Name { get; internal set; }
    public uint Flags { get; }
    /// <summary>Set if the two colours are floats. Then they may be above 1.</summary>
    public bool HasFloatColors { get; }
    /// <summary>The colour that black becomes and the one that white becomes, 0 to 1 for the ones that were bytes.</summary>
    public Vector4 BlackColor => Get(0); public Vector4 WhiteColor => Get(1);
    /// <summary>The same two as 8 bytes, if they are bytes.</summary>
    public ReadOnlySpan<byte> ColorBytes => _bytes;
    public IReadOnlyList<LayoutTextureMap> Textures { get; } = [];
    public IReadOnlyList<LayoutTextureTransform> TextureTransforms { get; } = [];
    public IReadOnlyList<LayoutTextureCoordinateSource> TextureCoordinates { get; } = [];
    public IReadOnlyList<LayoutTextureProjection> Projections { get; } = [];
    /// <summary>At most 6. The game leaves out a seventh.</summary>
    public IReadOnlyList<LayoutCombinerStage> CombinerStages { get; } = [];
    public LayoutAlphaCompare? AlphaCompare { get; }
    /// <summary>For the colour, and for the alpha if that has another one.</summary>
    public LayoutBlend? Blend { get; } public LayoutBlend? AlphaBlend { get; }
    /// <summary>How much an indirect texture moves another: a rotation and a scale for x and y.</summary>
    public IReadOnlyList<float>? Indirect => _indirect;
    /// <summary>The colours that black and white of a font's shadow become: 3 bytes for black, 4 for white.</summary>
    public ReadOnlySpan<byte> FontShadow => _shadow;
    /// <summary>The settings of the detailed combiner: a number, 5 colours of 4 bytes and another number, and 16 bytes for each step.</summary>
    public ReadOnlySpan<byte> DetailedCombiner => _detail; public ReadOnlySpan<byte> DetailedCombinerStages => _stages;
    /// <summary>The settings for a shader that was written for this game ("bgsh/….glsl"): its name in 0x60 bytes and 5 colours.</summary>
    public ReadOnlySpan<byte> UserCombiner => _user;
    /// <summary>16 bytes each. No menu of the game has them.</summary>
    public ReadOnlySpan<byte> VectorGraphics => _vector;
    /// <summary>0x58 bytes each. No menu of the game has them.</summary>
    public ReadOnlySpan<byte> BrickRepeats => _brick;
    public bool IsTextureOnly => (Flags >> 11 & 1) != 0; public bool IsThresholdInterpolated => (Flags >> 18 & 1) != 0;

    private readonly byte[] _bytes = []; private readonly float[]? _floats; private readonly byte[] _shadow = [], _detail = [], _stages = [], _user = [], _vector = [], _brick = []; private readonly float[]? _indirect;
    private readonly int _stageCapacity;
    private Vector4 Get(int i) => _floats is { } f ? new(f[4 * i], f[4 * i + 1], f[4 * i + 2], f[4 * i + 3]) : new Vector4(_bytes[4 * i], _bytes[4 * i + 1], _bytes[4 * i + 2], _bytes[4 * i + 3]) / 255;
    /// <summary>The counts of its parts in the bits in which the game keeps them.</summary>
    internal uint Counts => (uint)(Textures.Count | TextureTransforms.Count << 2 | TextureCoordinates.Count << 4 | CombinerStages.Count << 6 | (AlphaCompare != null ? 1 << 9 : 0) | (Blend != null ? 1 << 10 : 0) + (AlphaBlend != null ? 1 << 10 : 0) | (_indirect != null ? 1 << 12 : 0)
        | Projections.Count << 13 | (_shadow.Length > 0 ? 1 << 15 : 0) | (_detail.Length > 0 ? 1 << 16 : 0) | (_user.Length > 0 ? 1 << 17 : 0) | _vector.Length / 16 << 18 | _brick.Length / 0x58 << 20);

    /// <param name="builder">Knows the textures.</param><param name="own">The material of the pane.</param><param name="other">That of the block that overrides it, or null.</param>
    /// <param name="paneUsage">What the block takes of the pane (+0x40).</param><param name="materialUsage">What it takes of the material (+0x44).</param>
    internal LayoutMaterial(LayoutBuilder builder, LayoutMaterialData? own, LayoutMaterialData? other, int paneUsage, int materialUsage)
    {
        var main = own; var color = own; var maps = own;
        if (other != null)
            if (materialUsage == 0) { if (paneUsage == 0 || (paneUsage & 4) != 0) main = color = maps = other; }
            else { if ((materialUsage & 1) != 0) color = other; if ((materialUsage & 2) != 0 && other.TextureCount == own?.TextureCount) maps = other; }
        if (main == null || color == null || maps == null) throw new ResourceLoadException("a layout has no such material");
        Name = main.Name; Flags = main.Flags; var c = color.File.Data; long head = color.At + 0x20, black = head + c.U8(head + 2), white = head + c.U8(head + 3);
        if ((c.U8(head) & 3) == 0) _bytes = [.. c.Bytes(black, 4), .. c.Bytes(white, 4)]; else { HasFloatColors = true; _floats = [.. c.Floats(black, 4), .. c.Floats(white, 4)]; }
        // everything else stands behind the colours, and the game counts from the size of the colours that it took, whichever material they are of
        var d = main.File.Data; var m = maps.File.Data; long size = 0x20 + color.ColorSize, map = maps.At + size, at = main.At + size + 4 * maps.TextureCount, dynamic = maps.At + size + 4 * maps.TextureCount; bool isDynamic = main.Bit(21), mapsDynamic = maps.Bit(21);
        if (isDynamic) at += 4 * main.TextureCount; int textures = main.TextureCount;
        Textures = [.. Enumerable.Range(0, textures).Select(i => { byte u = m.U8(map + 4 * i + 2), v = m.U8(map + 4 * i + 3); string texture = maps.File.TextureName(m.U16(map + 4 * i)); return new LayoutTextureMap { Texture = texture, IsMissing = !builder.HasTexture(texture), WrapU = (byte)(u & 3), WrapV = (byte)(v & 3), MinFilter = (byte)(u >> 2 & 3), MagFilter = (byte)(v >> 2 & 3), DynamicSource = mapsDynamic ? m.U32(dynamic + 4 * i) : 0 }; })];
        long Take(long n) { long a = at; at += n; return a; }
        TextureTransforms = Many(main.Bits(2, 2), 20, a => new LayoutTextureTransform(d.Floats(a, 5))); long gens = Take(16 * main.Bits(4, 2)); _stageCapacity = main.Bits(6, 3); CombinerStages = Many(_stageCapacity, 4, a => new LayoutCombinerStage(d.U32(a))); if (_stageCapacity == 7) CombinerStages = [.. CombinerStages.Take(6)];
        if (main.Bit(9)) AlphaCompare = new() { Raw = Part(8) }; if (main.Bit(10)) Blend = ReadBlend(); if (main.Bit(12)) AlphaBlend = ReadBlend(); if (main.Bit(14)) _indirect = d.Floats(Take(12), 3);
        if (AlphaBlend != null && Blend == null) throw new ResourceLoadException("a material mixes only its alpha"); if (main.Bit(19)) { _detail = Part(0x1c); _stages = Part(16 * _stageCapacity)[..(16 * CombinerStages.Count)]; }
        Projections = Many(main.Bits(15, 2), 20, a => new LayoutTextureProjection(d.Vector2(a), d.Vector2(a + 8), d.U32(a + 16))); if (main.Bit(17)) _shadow = Part(8); if (main.Bit(20)) _user = Part(0x74); _vector = Part(16 * main.Bits(22, 2)); _brick = Part(0x58 * main.Bits(24, 2));
        int projection = 0; TextureCoordinates = [.. Enumerable.Range(0, main.Bits(4, 2)).Select(i => { var b = d.Bytes(gens + 16 * i, 8).ToArray(); return new LayoutTextureCoordinateSource(b[0], b[1], b, b[1] is 3 or 4 or 5 or 6 ? projection < Projections.Count ? Projections[projection++] : throw new ResourceLoadException("a material has no such projection") : null); })];

        List<T> Many<T>(int count, int each, Func<long, T> read) { var r = new List<T>(count); for (int i = 0; i < count; i++) r.Add(read(Take(each))); return r; }
        byte[] Part(int n) => d.Bytes(Take(n), n).ToArray();
        LayoutBlend ReadBlend() { var b = d.Bytes(Take(4), 4); return new(b[0], b[1], b[2], b[3]); }
    }

    /// <summary>The colours that animations number from 0: 0 to 3 black, 4 to 7 white, then the 5 colours of the detailed combiner or of the user's one (0x710003e574, the numbers from 0x1c on 0x710003cc60).</summary>
    internal void AnimateColor(int element, float value)
    {
        if (element <= 0x1c)
        {
            // the first number for floats is taken for one of these by the exe (0x710003d330), and then left as it is
            byte b = LayoutAnimator.ToByte(value); if (element < 8) { if (_floats != null) throw new ResourceLoadException("an animation sets a colour of bytes where a material has floats"); _bytes[element] = b; }
            else if (element < 0x1c) { if (_detail.Length > 0) _detail[4 + element - 8] = b; else if (_user.Length > 0) _user[0x60 + element - 8] = b; }
        }
        else if (element < 0x24) { if (_floats == null) throw new ResourceLoadException("an animation sets a colour of floats where a material has bytes"); _floats[element - 0x1c] = value; }
    }
    internal bool CanAnimate(uint kind, int index, int target, LayoutCurveKind curve) => curve == (kind == LayoutAnimationKinds.TexturePattern ? LayoutCurveKind.Step : LayoutCurveKind.Hermite) && kind switch
    {
        LayoutAnimationKinds.TextureTransform => index < TextureTransforms.Count && target < 5, LayoutAnimationKinds.TexturePattern => index < Textures.Count && target == 0, LayoutAnimationKinds.MaterialColor => target <= 0x37,
        LayoutAnimationKinds.Indirect => _indirect != null && target <= 2, LayoutAnimationKinds.AlphaCompare => AlphaCompare != null && target == 0, LayoutAnimationKinds.FontShadow => _shadow.Length > 0 && target <= 6,
        LayoutAnimationKinds.VectorGraphics => index < _vector.Length / 16 && target == 0, LayoutAnimationKinds.BrickRepeat => index < _brick.Length / 0x58 && target < 7, _ => true,
    };
    internal void Animate(uint kind, int index, int target, float value)
    {
        switch (kind)
        {
            case LayoutAnimationKinds.TextureTransform: TextureTransforms[index].Values[target] = value; break;
            case LayoutAnimationKinds.MaterialColor: AnimateColor(target, value); break;
            case LayoutAnimationKinds.Indirect: _indirect![target] = value; break;
            case LayoutAnimationKinds.AlphaCompare: BinaryPrimitives.WriteSingleLittleEndian(AlphaCompare!.Raw.AsSpan(4), Math.Clamp(value, 0, 1)); AlphaCompare.Raw.AsSpan(1, 3).Clear(); break;
            case LayoutAnimationKinds.FontShadow: _shadow[target] = LayoutAnimator.ToByte(value); break;
            case LayoutAnimationKinds.VectorGraphics: BinaryPrimitives.WriteSingleLittleEndian(_vector.AsSpan(16 * index), value); break;
            case LayoutAnimationKinds.BrickRepeat: BinaryPrimitives.WriteSingleLittleEndian(_brick.AsSpan(0x58 * index + 4 * target), value); break;
        }
    }
    internal float GetAnimated(uint kind, int index, int target) => kind == LayoutAnimationKinds.TextureTransform ? TextureTransforms[index].Values[target] : 0;
}
