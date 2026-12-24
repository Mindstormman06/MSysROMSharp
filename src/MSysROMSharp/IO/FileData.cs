using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.IO;

/// <summary>A little-endian file that is read at given places. Where the game would read past the end, this throws.</summary>
internal readonly struct FileData(ReadOnlyMemory<byte> data, string kind)
{
    public ReadOnlyMemory<byte> Memory => data;
    public int Length => data.Length;
    public ResourceLoadException Broken(string why = "something goes outside of it") => new($"Broken {kind}: {why}");
    public ReadOnlySpan<byte> Span(long at, long size) => at >= 0 && size >= 0 && at + size <= data.Length ? data.Span.Slice((int)at, (int)size) : throw Broken();
    public ReadOnlyMemory<byte> Slice(long at, long size) => at >= 0 && size >= 0 && at + size <= data.Length ? data.Slice((int)at, (int)size) : throw Broken();
    public byte U8(long at) => Span(at, 1)[0];
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Span(at, 2));
    public short I16(long at) => (short)U16(at);
    public uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Span(at, 4));
    public int I32(long at) => (int)U32(at);
    public ulong U64(long at) => BinaryPrimitives.ReadUInt64LittleEndian(Span(at, 8));
    public float F32(long at) => BitConverter.Int32BitsToSingle(I32(at));
    public Vector2 Vec2(long at) => new(F32(at), F32(at + 4));
    public Vector3 Vec3(long at) => new(F32(at), F32(at + 4), F32(at + 8));
    public Vector4 Vec4(long at) => new(F32(at), F32(at + 4), F32(at + 8), F32(at + 12));
    /// <summary>A text up to its NUL, which has to be there. At most <paramref name="room"/> bytes.</summary>
    public string Text(long at, int room = int.MaxValue)
    {
        var s = Span(at, Math.Min(room, Length - at)); int n = s.IndexOf((byte)0); return Encoding.UTF8.GetString(n >= 0 ? s[..n] : room == int.MaxValue ? throw Broken() : s);
    }
}
