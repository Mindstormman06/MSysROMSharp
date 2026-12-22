using MSysROMSharp.Compression.MeshCodec;

namespace MSysROMSharp.Compression;

/// <summary>
/// Yaz0 (".szs") as <c>sead::ParallelSZSDecompressor::tryDecompFromDevice</c> (0x710225ba54) decodes it, with the exe's code
/// translated instruction by instruction (see <see cref="McMachine"/>). TotK registers no real .szs extension (its list is just
/// "dummy") and ships no such file, but the decoder is part of the Module System.
/// Header: "Yaz0", u32 BE decompressed size, u32 BE alignment, 4 bytes nothing reads.
/// <list type="bullet">
///   <item>A file smaller than one read (0x80000 bytes) is decoded in one call and has to fit the output buffer whole: a
///   size limit below the header's size makes the load fail.</item>
///   <item>A larger one is decoded read by read. A size limit cuts the output there. If the data ends early the load
///   still succeeds; the rest of the buffer is whatever the heap held (zero here).</item>
/// </list>
/// </summary>
public static class Yaz0
{
    public static bool IsYaz0(ReadOnlySpan<byte> data) => data.Length >= 16 && data[..4].SequenceEqual("Yaz0"u8);

    /// <summary>sead::GetSzsDecompressedSize (0x7100880584), as ares::System::readDecompressedSize calls it on a file's first 0x20 bytes. It does not check the magic.</summary>
    public static unsafe int GetDecompressedSize(ReadOnlySpan<byte> data)
    {
        byte* head = stackalloc byte[0x20];
        new Span<byte>(head, 0x20).Clear();
        data[..Math.Min(0x20, data.Length)].CopyTo(new Span<byte>(head, 0x20));
        return (int)McMachine.GetSzsSize(head);
    }

    public static byte[] Decompress(ReadOnlySpan<byte> src) => Decompress(src, out _);

    /// <summary>
    /// Decompresses as the engine does. <paramref name="maxSize"/> mirrors load arg +0x28 (0 = no limit), <paramref name="alignment"/>
    /// +0x2c. The array has the decompressed size; the engine's padded buffer size is in <paramref name="bufferSize"/>.
    /// </summary>
    public static unsafe byte[] Decompress(ReadOnlySpan<byte> src, out int bufferSize, uint maxSize = 0, int alignment = 0)
    {
        if ((alignment & 0x1F) != 0)
            throw new ResourceLoadException("alignment must be a multiple of 32 (engine rejects others)"); // 0x710225bac8
        using var work = ZstdDictionaryTable.Workspace.Rent();
        fixed (byte* file = src)
        {
            var r = McMachine.DecodeSzs(file, src.Length, maxSize, (uint)alignment, null, work.Work, work.StackTop, out uint size, out uint padded, out _);
            if (r == McMachine.SzsResult.TooShort) throw new ResourceLoadException("Yaz0 file is shorter than its header");
            if (padded > Array.MaxLength || size > Array.MaxLength) throw new ResourceLoadException($"Yaz0 header asks for 0x{size:X} bytes");
            var output = new byte[Math.Max(padded, 1)];
            int error;
            fixed (byte* o = output)
                r = McMachine.DecodeSzs(file, src.Length, maxSize, (uint)alignment, o, work.Work, work.StackTop, out size, out padded, out error);
            if (r != McMachine.SzsResult.Ok)
                throw new ResourceLoadException(error == -2 ? "Yaz0 data does not fit the output buffer" : r == McMachine.SzsResult.Refused ? "not Yaz0 data" : "bad Yaz0 data");
            bufferSize = (int)padded;
            if (output.Length != size) Array.Resize(ref output, (int)size);
            return output;
        }
    }
}
