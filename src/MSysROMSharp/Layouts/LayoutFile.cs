using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Layouts;

/// <summary>Bytes that the game reads without a look at where they end. Here a read behind the end is refused.</summary>
internal sealed class LayoutData(ReadOnlyMemory<byte> data)
{
    public ReadOnlyMemory<byte> Slice(int start, long end) => end <= data.Length ? data[start..(int)end] : throw new ResourceLoadException("a layout file goes on past its end");
    public ReadOnlySpan<byte> Bytes(long at, int size) => at >= 0 && size >= 0 && at + size <= data.Length ? data.Span.Slice((int)at, size) : throw new ResourceLoadException("a layout file goes on past its end");
    public byte U8(long at) => Bytes(at, 1)[0];
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(at, 2));
    public short S16(long at) => (short)U16(at);
    public uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(at, 4));
    public float F32(long at) => BinaryPrimitives.ReadSingleLittleEndian(Bytes(at, 4));
    public float[] Floats(long at, int count) { var r = new float[count]; for (int i = 0; i < count; i++) r[i] = F32(at + 4 * i); return r; }
    public LayoutVector2 Vector2(long at) => new(F32(at), F32(at + 4));
    public LayoutVector3 Vector3(long at) => new(F32(at), F32(at + 4), F32(at + 8));
    public LayoutColor Color(long at) { var b = Bytes(at, 4); return new(b[0], b[1], b[2], b[3]); }
    /// <summary>A text up to the first zero.</summary>
    public string Text(long at)
    {
        if (at < 0 || at >= data.Length) throw new ResourceLoadException("a name is outside of a layout file"); var s = data.Span[(int)at..]; int n = s.IndexOf((byte)0);
        return n >= 0 ? Encoding.UTF8.GetString(s[..n]) : throw new ResourceLoadException("a layout file goes on past its end");
    }
    /// <summary>A name in a field of a fixed size. It has a zero behind it only if it is shorter.</summary>
    public string Name(long at, int size) { var s = Bytes(at, size); int n = s.IndexOf((byte)0); return Encoding.UTF8.GetString(n >= 0 ? s[..n] : s); }
    /// <summary>A name as the game compares it with a field of that size: no more than so many bytes.</summary>
    public static string Cut(string name, int size) { if (name.Length * 3 <= size) return name; var b = Encoding.UTF8.GetBytes(name); return b.Length <= size ? name : Encoding.UTF8.GetString(b, 0, size); }
    /// <summary>A table of offsets to names. The offsets count from the start of the table.</summary>
    public string[] Names(long table, int count) { Bytes(table, 4 * count); var r = new string[count]; for (int i = 0; i < count; i++) r[i] = Text(table + U32(table + 4 * i)); return r; }
}

public record struct LayoutVector2(float X, float Y);
public record struct LayoutVector3(float X, float Y, float Z);
public record struct LayoutColor(byte R, byte G, byte B, byte A);

/// <summary>What kind of block of a layout file. The values are the signatures in the file.</summary>
public enum LayoutBlockKind : uint
{
    Layout = 0x3174796c, TextureNames = 0x316c7874, FontNames = 0x316c6e66, Materials = 0x3174616d, ShapeInfo = 0x31697073, ControlInfo = 0x316c7463, VectorGraphics = 0x316c6776, ExtraData = 0x31647375,
    Pane = 0x316e6170, Picture = 0x31636970, Window = 0x31646e77, Bounding = 0x31646e62, Align = 0x31696c61, Scissor = 0x31726373, Parts = 0x31747270, Text = 0x31747874, Capture = 0x31747063,
    ChildrenStart = 0x31736170, ChildrenEnd = 0x31656170, Group = 0x31707267, GroupStart = 0x31737267, GroupEnd = 0x31657267, Control = 0x31746e63,
}

/// <summary>One block of a layout file, with the extra data that belongs to it. What the known kinds hold is read when a <see cref="Layout"/> is built.</summary>
public sealed class LayoutBlock
{
    internal readonly long At;
    internal LayoutBlock(LayoutFile file, long at, int size) { File = file; At = at; Size = size; Kind = (LayoutBlockKind)file.Data.U32(at); }
    public LayoutFile File { get; }
    public LayoutBlockKind Kind { get; }
    public int Size { get; }
    /// <summary>The bytes of the block, its signature and size included.</summary>
    public ReadOnlySpan<byte> RawData => File.Data.Bytes(At, Size);
    /// <summary>The extra data that stands behind a pane, a control or the layout itself.</summary>
    public IReadOnlyList<LayoutExtraData>? ExtraData { get; internal set; }
    internal long ExtraAt;
    /// <summary>The name of a pane. Null for blocks that are none.</summary>
    public string? PaneName => Layout.IsPane(Kind) ? File.Data.Name(At + 0xc, 24) : null;
}

/// <summary>
/// "blyt/….bflyt": a menu, or a part that menus share (nn::ui2d::Layout, eui::LayoutEx). It is a row of blocks. The game walks over them once and makes the panes while it does
/// (eui::LayoutEx::BuildImpl 0x710078a4f0, the walk is 0x710003eee0). <see cref="LayoutBuilder.Build(string)"/> does that.
/// </summary>
public sealed class LayoutFile
{
    internal readonly LayoutData Data;
    private readonly List<LayoutBlock> _blocks = [];
    private readonly Dictionary<int, LayoutMaterialData> _materials = [];
    private readonly LayoutBlock? _materialBlock;

    /// <summary>"FLYT". The game does not look at it (nn::ui2d::Layout::Build 0x710003e85c), here a file without it is refused.</summary>
    public const uint Signature = 0x54594c46;
    public uint Version { get; }
    /// <summary>The names of the textures, by the numbers that the materials have ("txl1").</summary>
    public IReadOnlyList<string> TextureNames { get; } = [];
    /// <summary>The names of the fonts, by the numbers that the text boxes have ("fnl1").</summary>
    public IReadOnlyList<string> FontNames { get; } = [];
    public int MaterialCount { get; }
    public IReadOnlyList<LayoutBlock> Blocks => _blocks;

    public LayoutFile(ReadOnlyMemory<byte> file)
    {
        Data = new(file); if (Data.U32(0) != Signature) throw new ResourceLoadException("this is not a layout file"); Version = Data.U32(8); long at = Data.U16(6); int count = Data.U16(0x10);
        for (int i = 0; i < count; i++) { int size = (int)Math.Min(Data.U32(at + 4), int.MaxValue); if (size < 8) throw new ResourceLoadException("a block of a layout file has no size"); Data.Bytes(at, size); _blocks.Add(new(this, at, size)); at += size; }
        // extra data belongs to the block right before it, if that is of a kind that may have some (0x710003f11c)
        for (int i = 0; i + 1 < count; i++)
            if (_blocks[i + 1].Kind == LayoutBlockKind.ExtraData && (Layout.IsPane(_blocks[i].Kind) || _blocks[i].Kind is LayoutBlockKind.Layout or LayoutBlockKind.Control or LayoutBlockKind.Capture)) { _blocks[i].ExtraData = LayoutExtraData.Read(Data, _blocks[i + 1].At); _blocks[i].ExtraAt = _blocks[i + 1].At; }
        // of blocks that should be there once the last one counts
        foreach (var b in _blocks)
            if (b.Kind == LayoutBlockKind.TextureNames) TextureNames = Data.Names(b.At + 0xc, Data.U16(b.At + 8));
            else if (b.Kind == LayoutBlockKind.FontNames) FontNames = Data.Names(b.At + 0xc, Data.U16(b.At + 8));
            else if (b.Kind == LayoutBlockKind.Materials) { _materialBlock = b; MaterialCount = Data.U16(b.At + 8); }
    }

    /// <summary>A material by its number (nn::ui2d::detail::GetResMaterial 0x7100aa48f0).</summary>
    public LayoutMaterialData GetMaterial(int index)
    {
        if (_materialBlock is not { } b || (uint)index >= (uint)MaterialCount) throw new ResourceLoadException("a layout has no such material");
        lock (_materials) return _materials.TryGetValue(index, out var m) ? m : _materials[index] = new(this, b.At + Data.U32(b.At + 0xc + 4 * index));
    }
    internal string TextureName(int index) => index < TextureNames.Count ? TextureNames[index] : throw new ResourceLoadException("a layout has no such texture");
    internal string FontName(int index) => index < FontNames.Count ? FontNames[index] : throw new ResourceLoadException("a layout has no such font");
}
