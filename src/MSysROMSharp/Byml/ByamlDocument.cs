using System.Text;
using MSysROMSharp.IO;

namespace MSysROMSharp.Byml;

/// <summary>
/// A BYML buffer plus the header fields byaml::ByamlIter reads from it.
///
/// Header: magic "YB" (little endian) or "BY" (big endian; the engine byte-swaps when the first
/// u16 reads 0x5942), u16 version (never checked by the engine), u32 key table offset @+4,
/// u32 string table offset @+8, u32 root offset @+0xC.
/// </summary>
public sealed class ByamlDocument
{
    public ReadOnlyMemory<byte> Data { get; }
    public bool BigEndian { get; }
    public ushort Version { get; }
    public uint KeyTableOffset { get; }
    public uint StringTableOffset { get; }
    public uint RootOffset { get; }

    public ByamlDocument(ReadOnlyMemory<byte> data)
    {
        var s = data.Span;
        if (s.Length < 0x10) throw new ResourceLoadException("BYML too small");
        if (s[0] == (byte)'B' && s[1] == (byte)'Y') BigEndian = true;
        else if (s[0] == (byte)'Y' && s[1] == (byte)'B') BigEndian = false;
        else throw new ResourceLoadException("not a BYML document");
        Data = data;
        Version = Endian.U16(s, 2, BigEndian);
        KeyTableOffset = Endian.U32(s, 4, BigEndian);
        StringTableOffset = Endian.U32(s, 8, BigEndian);
        RootOffset = Endian.U32(s, 0xC, BigEndian);
    }

    public static bool IsByml(ReadOnlySpan<byte> s) =>
        s.Length >= 4 && ((s[0] == 'B' && s[1] == 'Y') || (s[0] == 'Y' && s[1] == 'B'));

    /// <summary>The root iterator (ByamlIter(const u8*) semantics).</summary>
    public ByamlIter Root => new(this);

    internal ReadOnlySpan<byte> Span => Data.Span;
    internal uint U32(int offset) => Endian.U32(Data.Span, offset, BigEndian);
    internal ulong U64(int offset) => Endian.U64(Data.Span, offset, BigEndian);

    /// <summary>Container header word → (type, 24-bit count), with the engine's BE handling.</summary>
    internal (byte Type, int Count) ContainerHeader(int offset)
    {
        var s = Data.Span;
        byte type = s[offset];
        int count = BigEndian ? (s[offset + 1] << 16 | s[offset + 2] << 8 | s[offset + 3])
                              : (s[offset + 1] | s[offset + 2] << 8 | s[offset + 3] << 16);
        return (type, count);
    }

    /// <summary>Dictionary entry word → (24-bit key index, type).</summary>
    internal (int KeyIndex, byte Type) DictEntryHeader(int offset)
    {
        var s = Data.Span;
        int key = BigEndian ? (s[offset] << 16 | s[offset + 1] << 8 | s[offset + 2])
                            : (s[offset] | s[offset + 1] << 8 | s[offset + 2] << 16);
        return (key, s[offset + 3]);
    }

    /// <summary>
    /// Resolves string <paramref name="index"/> in the table at <paramref name="tableOffset"/>.
    /// For a 0xC5 table the engine adds an s64 bias, read without byte swapping at
    /// table + offset[0]; for every other table the bias is 0. Returns -1 when the table is absent.
    /// </summary>
    internal int ResolveTableString(uint tableOffset, int index)
    {
        if (tableOffset == 0) return -1;
        var s = Data.Span;
        int table = (int)tableOffset;
        long bias = 0;
        if (s[table] == 0xC5)
            bias = Endian.S64LE(s, table + (int)U32(table + 4));
        uint off = U32(table + index * 4 + 4);
        return (int)(table + bias + off);
    }

    internal ReadOnlySpan<byte> KeyBytes(int index)
    {
        int at = ResolveTableString(KeyTableOffset, index);
        return at < 0 ? ReadOnlySpan<byte>.Empty : CString.Bytes(Data.Span, at);
    }

    public string GetKey(int index) => Encoding.UTF8.GetString(KeyBytes(index));

    internal ReadOnlySpan<byte> StringBytes(int index)
    {
        int at = ResolveTableString(StringTableOffset, index);
        return at < 0 ? ReadOnlySpan<byte>.Empty : CString.Bytes(Data.Span, at);
    }

    public string GetString(int index) => Encoding.UTF8.GetString(StringBytes(index));

    /// <summary>Number of entries in the key table (0 if absent).</summary>
    public int KeyCount => KeyTableOffset == 0 ? 0 : ContainerHeader((int)KeyTableOffset).Count;

    /// <summary>Number of entries in the string table (0 if absent).</summary>
    public int StringCount => StringTableOffset == 0 ? 0 : ContainerHeader((int)StringTableOffset).Count;

    /// <summary>Converts the whole document to a node tree (see <see cref="ByamlNode"/>).</summary>
    public ByamlNode ToNode() => ByamlNode.FromIter(Root);
}
