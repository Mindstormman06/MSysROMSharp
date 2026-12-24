using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.Effects;

/// <summary>Bytes of an effect file. The game reads them without a look at where they end; here a read behind the end is refused.</summary>
internal sealed class EffectData(ReadOnlyMemory<byte> data)
{
    public int Length => data.Length;
    public ReadOnlyMemory<byte> Slice(long at, long size) => at >= 0 && size >= 0 && at + size <= data.Length ? data.Slice((int)at, (int)size) : throw new ResourceLoadException("an effect file goes on past its end");
    public ReadOnlySpan<byte> Bytes(long at, long size) => Slice(at, size).Span;
    public byte U8(long at) => Bytes(at, 1)[0];
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(at, 2));
    public uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(at, 4));
    public int I32(long at) => (int)U32(at);
    public ulong U64(long at) => BinaryPrimitives.ReadUInt64LittleEndian(Bytes(at, 8));
    public float F32(long at) => BinaryPrimitives.ReadSingleLittleEndian(Bytes(at, 4));
    public Vector2 Vector2(long at) => new(F32(at), F32(at + 4));
    public Vector3 Vector3(long at) => new(F32(at), F32(at + 4), F32(at + 8));
    /// <summary>A text up to the first zero.</summary>
    public string Text(long at)
    {
        var s = Bytes(at, Math.Max(0, data.Length - at)); int n = s.IndexOf((byte)0);
        return n >= 0 ? Encoding.UTF8.GetString(s[..n]) : throw new ResourceLoadException("an effect file goes on past its end");
    }
}

/// <summary>A block of a particle file (0x20 bytes, then what it holds). Offsets count from its start; -1 is none.</summary>
internal readonly record struct EffectBlock(EffectData File, long At)
{
    public const uint None = uint.MaxValue;
    public uint Kind => File.U32(At);
    /// <summary>+4. In most blocks the size of the header is in it.</summary>
    public uint Size => File.U32(At + 4);
    public long DataAt => At + File.U32(At + 0x14);
    public static uint Name(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

    /// <summary>The blocks from an offset in the header (8: children, 0x10: attributes) on, one behind the other.</summary>
    public IEnumerable<EffectBlock> List(int field) => File.U32(At + field) is None ? [] : From(new(File, At + File.U32(At + field)));
    public static IEnumerable<EffectBlock> From(EffectBlock first)
    {
        for (var b = first; ; )
        {
            yield return b;
            uint next = b.File.U32(b.At + 0xc);
            if (next == None) yield break;
            if (next == 0) throw new ResourceLoadException("an effect file has a block that comes after itself");
            b = new(b.File, b.At + next);
        }
    }
}
