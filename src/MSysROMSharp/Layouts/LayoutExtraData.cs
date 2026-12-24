using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Layouts;

public enum LayoutExtraKind : byte { Text, Int, Float, /// <summary>Settings of the tool that the game's own code reads: <see cref="LayoutSystemData"/>.</summary>
    System }

/// <summary>
/// One entry of the extra data ("usd1", nn::ui2d::ExtUserData) that a pane, a layout, a control or an animation may have. Most settings that only this game has are such entries:
/// "DynamicCaptureOn", "LocalizeReplaceTarget", "AlignOn" and so on. Animations may change the numbers.
/// </summary>
public sealed class LayoutExtraData
{
    private readonly byte[] _data;
    private LayoutExtraData(string? name, LayoutExtraKind kind, byte[] data, IReadOnlyList<LayoutSystemData> system) { Name = name; Kind = kind; _data = data; SystemData = system; }
    /// <summary>The name. Null if it has none.</summary>
    public string? Name { get; }
    public LayoutExtraKind Kind { get; }
    /// <summary>The numbers or the letters as they are in the file. Empty for system data.</summary>
    public ReadOnlySpan<byte> Data => _data;
    /// <summary>How many numbers there are.</summary>
    public int Count => Kind is LayoutExtraKind.Int or LayoutExtraKind.Float ? _data.Length / 4 : 0;
    public IReadOnlyList<LayoutSystemData> SystemData { get; }
    /// <summary>The text up to the first zero, as the game reads it.</summary>
    public string Text { get { int n = Array.IndexOf(_data, (byte)0); return Encoding.UTF8.GetString(n >= 0 ? _data.AsSpan(0, n) : _data); } }
    public int GetInt(int index) => BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(4 * index, 4));
    public float GetFloat(int index) => BinaryPrimitives.ReadSingleLittleEndian(_data.AsSpan(4 * index, 4));

    /// <summary>What an animation does with it (0x710003d484). Numbers that are none (texts) stay as they are.</summary>
    internal void Animate(int index, float value)
    {
        if (Kind is not (LayoutExtraKind.Int or LayoutExtraKind.Float)) return; if (index >= Count) throw new ResourceLoadException("an animation changes extra data that a pane does not have");
        if (Kind == LayoutExtraKind.Float) BinaryPrimitives.WriteSingleLittleEndian(_data.AsSpan(4 * index), value); else BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(4 * index), float.IsNaN(value) ? 0 : (int)value);
    }
    internal LayoutExtraData Copy() => new(Name, Kind, [.. _data], [.. SystemData.Select(s => s.Copy())]);
    internal static LayoutExtraData[] Read(LayoutData d, long block)
    {
        // the exe copies the block for some panes, so nothing behind its end is there
        d.Bytes(block, 12); d = new(d.Slice(0, block + d.U32(block + 4))); var r = new LayoutExtraData[d.U16(block + 8)];
        if (r.Length == 0 && d.U32(block + 4) >= 0x18 && d.U8(block + 0x16) == (int)LayoutExtraKind.System) throw new ResourceLoadException("the extra data of a pane says that it is empty, but the game reads it");
        for (int i = 0; i < r.Length; i++)
        {
            long e = block + 0xc + 12 * i; uint name = d.U32(e); long at = e + d.U32(e + 4); int count = d.U16(e + 8); var kind = (LayoutExtraKind)d.U8(e + 10);
            r[i] = new(name != 0 ? d.Text(e + name) : null, kind, count == 0 || kind == LayoutExtraKind.System ? [] : d.Bytes(at, kind is LayoutExtraKind.Int or LayoutExtraKind.Float ? 4 * count : count).ToArray(),
                kind == LayoutExtraKind.System ? [.. Enumerable.Range(0, d.U16(at + 2)).Select(j => LayoutSystemData.Read(d, at + d.U32(at + 4 + 4 * j)))] : []);
        }
        return r;
    }
}

public enum LayoutSystemKind
{
    /// <summary>Not read by the game.</summary>
    Editor0 = 0,
    /// <summary>The part of a picture that is not empty: <see cref="LayoutTrimmedQuad"/>.</summary>
    TrimmedQuad = 1,
    /// <summary>Not read by the game.</summary>
    Editor2 = 2,
    /// <summary><see cref="LayoutMask"/></summary>
    Mask = 3,
    /// <summary><see cref="LayoutDropShadow"/></summary>
    DropShadow = 4,
    /// <summary><see cref="LayoutRoundedShape"/></summary>
    RoundedShape = 6,
}

/// <summary>One of the settings within extra data that the library behind the menus (nn::ui2d) reads itself.</summary>
public class LayoutSystemData
{
    private readonly byte[] _data;
    private protected LayoutSystemData(LayoutSystemKind kind, byte[] data) { Kind = kind; _data = data; }
    public LayoutSystemKind Kind { get; }
    /// <summary>The bytes, with the number of the kind in front. Empty for the kinds that the game does not read.</summary>
    public ReadOnlySpan<byte> RawData => _data;
    private protected byte U8(int at) => _data[at];
    private protected ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(at));
    private protected float F32(int at) => BinaryPrimitives.ReadSingleLittleEndian(_data.AsSpan(at));
    private protected float[] Floats(int at, int count) => [.. Enumerable.Range(0, count).Select(i => F32(at + 4 * i))];
    /// <summary>A number that an animation changes.</summary>
    internal float this[int at]
    {
        get => at + 4 <= _data.Length ? F32(at) : throw new ResourceLoadException("an animation changes a setting that a pane does not have");
        set { if (at + 4 > _data.Length) throw new ResourceLoadException("an animation changes a setting that a pane does not have"); BinaryPrimitives.WriteSingleLittleEndian(_data.AsSpan(at), value); }
    }
    internal LayoutSystemData Copy() => Make(Kind, [.. _data]);
    internal static LayoutSystemData Read(LayoutData d, long at)
    {
        var kind = (LayoutSystemKind)d.U32(at); int size = kind switch { LayoutSystemKind.TrimmedQuad => 0x18, LayoutSystemKind.Mask => 0x2c, LayoutSystemKind.DropShadow => 0x7c, LayoutSystemKind.RoundedShape => 0xfc, _ => 0 };
        return Make(kind, d.Bytes(at, size).ToArray());
    }
    private static LayoutSystemData Make(LayoutSystemKind kind, byte[] data) => kind switch { LayoutSystemKind.TrimmedQuad => new LayoutTrimmedQuad(data), LayoutSystemKind.Mask => new LayoutMask(data), LayoutSystemKind.DropShadow => new LayoutDropShadow(data), LayoutSystemKind.RoundedShape => new LayoutRoundedShape(data), _ => new(kind, data) };
}

/// <summary>Only this part of a picture is drawn, the rest of it is empty.</summary>
public sealed class LayoutTrimmedQuad : LayoutSystemData
{
    internal LayoutTrimmedQuad(byte[] data) : base(LayoutSystemKind.TrimmedQuad, data) { }
    public LayoutVector2 Size => new(F32(4), F32(8));
    public LayoutVector2 Offset => new(F32(0xc), F32(0x10));
    public float Rotation => F32(0x14);
}

/// <summary>A texture that cuts out a pane.</summary>
public sealed class LayoutMask : LayoutSystemData
{
    internal LayoutMask(byte[] data) : base(LayoutSystemKind.Mask, data) { }
    public uint Flags => BinaryPrimitives.ReadUInt32LittleEndian(RawData[4..]);
    /// <summary>The number of the mask's texture in the layout file.</summary>
    public int TextureIndex => U16(8);
    /// <summary>How the texture repeats and is smoothed, in the same bits as <see cref="LayoutTextureMap"/>.</summary>
    public byte WrapFilterU => U8(0xa); public byte WrapFilterV => U8(0xb);
    public LayoutVector2 Translate => new(F32(0x18), F32(0x1c));
    public float Rotate => F32(0x20);
    public LayoutVector2 Scale => new(F32(0x24), F32(0x28));
}

/// <summary>Shadow, glow and stroke of a pane or a text.</summary>
public sealed class LayoutDropShadow : LayoutSystemData
{
    internal LayoutDropShadow(byte[] data) : base(LayoutSystemKind.DropShadow, data) { }
    public int TextureIndex => U16(4);
    public byte Flags => U8(8);
    public bool HasStroke => (Flags & 1) != 0; public bool HasOuterGlow => (Flags & 2) != 0; public bool HasShadow => (Flags & 4) != 0;
    public float StrokeSize => F32(0x20); public float[] StrokeColor => Floats(0x24, 4);
    public float[] GlowColor => Floats(0x34, 4); public float GlowSpread => F32(0x44); public float GlowSize => F32(0x48);
    public float[] ShadowColor => Floats(0x4c, 4); public float ShadowAngle => F32(0x5c); public float ShadowDistance => F32(0x60); public float ShadowSpread => F32(0x64); public float ShadowSize => F32(0x68);
}

/// <summary>A pane that is drawn as a shape with round corners instead of a texture.</summary>
public sealed class LayoutRoundedShape : LayoutSystemData
{
    internal LayoutRoundedShape(byte[] data) : base(LayoutSystemKind.RoundedShape, data) { }
    public byte Flags => U8(4);
    public bool HasInnerStroke => (Flags & 1) != 0; public bool HasInnerShadow => (Flags & 2) != 0; public bool HasColorOverlay => (Flags & 4) != 0; public bool HasGradient => (Flags & 8) != 0;
    public bool HasOuterShadow => (Flags & 0x10) != 0; public bool HasSeparateCorners => (Flags & 0x40) != 0;
    public byte StrokeBlend => U8(5); public byte InnerShadowBlend => U8(6); public byte InnerShadowType => U8(7); public byte OverlayBlend => U8(8); public byte GradientBlend => U8(9); public byte OuterShadowBlend => U8(0xa);
    /// <summary>For each corner how round it is (the exponent of the curve) and how large.</summary>
    public float[] CornerExponents => Floats(0x1c, 4); public float[] CornerRadii => Floats(0x2c, 4);
    public float StrokeSize => F32(0x3c); public float[] StrokeColor => Floats(0x40, 4);
    public float[] InnerShadowColor => Floats(0x50, 4); public float InnerShadowAngle => F32(0x60); public float InnerShadowDistance => F32(0x64); public float InnerShadowSize => F32(0x68);
    public float[] OverlayColor => Floats(0x6c, 4);
    public float[] GradientPositions => Floats(0x7c, 4); public float[][] GradientColors => [.. Enumerable.Range(0, 4).Select(i => Floats(0x8c + 16 * i, 4))]; public float GradientRotation => F32(0xcc);
    public float[] OuterShadowColor => Floats(0xd0, 4); public float OuterShadowAngle => F32(0xe0); public float OuterShadowDistance => F32(0xe4); public float OuterShadowSize => F32(0xe8);
}
