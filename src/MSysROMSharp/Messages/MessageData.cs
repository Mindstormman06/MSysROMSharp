using System.Buffers.Binary;

namespace MSysROMSharp.Messages;

/// <summary>Bytes that the game reads without a look at where they end. Here a read behind the end is refused.</summary>
internal sealed class MessageData(ReadOnlyMemory<byte> data)
{
    public ReadOnlyMemory<byte> Bytes(long at, long size) =>
        size <= 0 ? default : at >= 0 && at + size <= data.Length ? data.Slice((int)at, (int)size) : throw new ResourceLoadException("a message file goes on past its end");
    /// <summary>Compares byte by byte, up to the first that differs.</summary>
    public bool Has(long at, ReadOnlySpan<byte> text)
    {
        int there = (int)Math.Clamp(data.Length - at, 0, text.Length); return Bytes(at, there).Span.SequenceEqual(text[..there]) && (there == text.Length || Bytes(at, text.Length).Length > 0);
    }
    public byte U8(long at) => Bytes(at, 1).Span[0];
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(at, 2).Span);
    public uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(at, 4).Span);
    public int S32(long at) => (int)U32(at);
    /// <summary>A text whose length in bytes stands before it. An odd last byte does not count.</summary>
    public string Sized(long at) => new(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(Bytes(at + 2, U16(at) & ~1).Span));
}
