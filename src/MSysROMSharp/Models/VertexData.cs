namespace MSysROMSharp.Models;

/// <summary>How a value of a vertex is stored (nn::gfx::AttributeFormat): the last hex digit is the kind of number, the others the size.</summary>
public enum VertexNumber { Unorm = 1, Snorm, Uint, Sint, Float, UintToFloat = 8, SintToFloat }

/// <summary>
/// A value that each vertex has, e.g. "_p0", its position. Format: nn::gfx::AttributeFormat. Offset: where it is in the vertex.
/// Buffer: which of <see cref="VertexData.Buffers"/>.
/// </summary>
public sealed record VertexAttribute(string Name, int Format, int Offset, int Buffer)
{
    // the formats nn::gfx::detail::Nvn::GetAttributeFormat (0x71000306cc) knows, by the size: which kinds, the bits of a part, the parts
    private static readonly Dictionary<int, (string Kinds, int Bits, int Count)> Known = new()
    {
        [0x2] = ("123489", 8, 1), [0x9] = ("123489", 8, 2), [0xa] = ("1234589", 16, 1), [0xb] = ("123489", 8, 4), [0xe] = ("1234", 10, 4), [0x12] = ("1234589", 16, 2),
        [0x14] = ("345", 32, 1), [0x15] = ("1234589", 16, 4), [0x17] = ("345", 32, 2), [0x18] = ("345", 32, 3), [0x19] = ("345", 32, 4),
    };
    private (int Bits, int Count) Size => Known.TryGetValue(Format >> 8, out var k) && k.Kinds.Contains((char)('0' + (Format & 0xff))) ? (k.Bits, k.Count) : throw new ResourceLoadException($"Vertex attribute of format 0x{Format:x}, which the game does not know");

    public VertexNumber Number => (VertexNumber)(Format & 0xff);
    /// <summary>How many numbers it has.</summary>
    public int Components => Size.Count;

    /// <summary>
    /// One value. The exe only hands the format to the GPU; how that turns integers into numbers is the usual rule: Unorm: 0 to 1, Snorm: -1 to 1.
    /// </summary>
    public void Read(ReadOnlySpan<byte> vertex, Span<float> to)
    {
        var (bits, count) = Size; var s = vertex[Offset..];
        for (int i = 0; i < count; i++)
        {
            int width = bits == 10 && i == 3 ? 2 : bits;
            uint raw = bits switch { 8 => s[i], 16 => BitConverter.ToUInt16(s[(i * 2)..]), 32 => BitConverter.ToUInt32(s[(i * 4)..]), _ => BitConverter.ToUInt32(s) >> (i * 10) & (1u << width) - 1 };
            int signed = (int)(raw << 32 - width) >> 32 - width;
            to[i] = Number switch
            {
                VertexNumber.Unorm => raw / (float)((1u << width) - 1),
                VertexNumber.Snorm => Math.Max(signed / (float)((1u << width - 1) - 1), -1),
                VertexNumber.Uint or VertexNumber.UintToFloat => raw,
                VertexNumber.Sint or VertexNumber.SintToFloat => signed,
                _ => bits == 16 ? (float)BitConverter.UInt16BitsToHalf((ushort)raw) : BitConverter.UInt32BitsToSingle(raw),
            };
        }
    }
}

/// <summary>Where the offsets of buffers count from. Pool: only those with a memory pool have data.</summary>
internal readonly record struct BufferBase(int Start, bool Pool)
{
    public int For(ModelBinary f, int pool) => Pool && f.At(pool) == 0 ? -1 : Start;
}

/// <summary>A buffer with vertices, one every Stride bytes.</summary>
public sealed record VertexBuffer(int Stride, ReadOnlyMemory<byte> Data);

/// <summary>The vertices of a shape (nn::g3d2::ResVertex).</summary>
public sealed class VertexData
{
    public int Count { get; }
    public int SkinCount { get; }
    public IReadOnlyList<VertexAttribute> Attributes { get; }
    public IReadOnlyList<VertexBuffer> Buffers { get; }
    private readonly NameTable _names;

    internal VertexData(ModelBinary f, int o, BufferBase from)
    {
        Count = f.I(o + 0x50); SkinCount = f.B(o + 0x54);
        Attributes = f.List(f.At(o + 8), f.B(o + 0x4c), 0x10, a => new VertexAttribute(f.Text(a), f.I(a + 8), f.U16(a + 12), f.B(a + 14)));
        _names = f.Names(o + 0x10);
        // nn::g3d2::ResVertex::Setup 0x71000746d8
        int buffers = from.For(f, o + 0x18), at = checked(buffers + f.I(o + 0x48)), align = f.U16(o + 0x56) is 0 ? 8 : f.U16(o + 0x56), strides = f.At(o + 0x38);
        Buffers = f.List(f.At(o + 0x30), f.B(o + 0x4d), 0x10, b => f.I(b)).Select((size, i) =>
        {
            var d = buffers < 0 ? default : f.Data.Slice(at, size);
            at += size + align - 1 & -align;
            return new VertexBuffer(f.I(strides + 0x10 * i), d);
        }).ToList();
    }

    /// <summary>nn::g3d2::ResVertex::FindVertexAttr (0x71013eb3a8)</summary>
    public VertexAttribute? Find(string name) => _names.IndexOf(name) is >= 0 and var i ? Attributes[i] : null;

    /// <summary>An attribute of all vertices, <see cref="VertexAttribute.Components"/> numbers for each.</summary>
    /// <exception cref="ResourceLoadException">The attribute is outside of its buffer, or has a format the game does not know.</exception>
    public float[] Read(VertexAttribute attribute)
    {
        int n = attribute.Components; var r = new float[checked(Count * n)];
        try { var b = Buffers[attribute.Buffer]; for (int i = 0; i < Count; i++) attribute.Read(b.Data.Span[(b.Stride * i)..], r.AsSpan(i * n)); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { throw new ResourceLoadException("Broken model file: an attribute lies outside of its buffer", e); }
        return r;
    }
}
