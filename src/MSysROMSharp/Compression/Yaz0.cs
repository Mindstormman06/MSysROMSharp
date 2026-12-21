using MSysROMSharp.IO;

namespace MSysROMSharp.Compression;

/// <summary>
/// Yaz0 (".szs"), handled by sead::ParallelSZSDecompressor. TotK registers no real Szs extension
/// (the Szs list is just "dummy"), but the codec is still part of the Module System, so the
/// decoder is here for completeness. Header: "Yaz0", u32 BE decompressed size, u32 BE alignment, pad.
/// </summary>
public static class Yaz0
{
    public static bool IsYaz0(ReadOnlySpan<byte> data) => data.Length >= 16 && data[..4].SequenceEqual("Yaz0"u8);

    /// <summary>sead::GetSzsDecompressedSize equivalent.</summary>
    public static int GetDecompressedSize(ReadOnlySpan<byte> data) =>
        IsYaz0(data) ? (int)Endian.U32(data, 4, bigEndian: true) : -1;

    public static byte[] Decompress(ReadOnlySpan<byte> src)
    {
        if (!IsYaz0(src)) throw new ResourceLoadException("not Yaz0 data");
        int size = GetDecompressedSize(src);
        var dst = new byte[size];
        int s = 16, d = 0;
        while (d < size)
        {
            byte header = src[s++];
            for (int bit = 7; bit >= 0 && d < size; bit--)
            {
                if ((header & (1 << bit)) != 0)
                {
                    dst[d++] = src[s++];
                }
                else
                {
                    int b1 = src[s++], b2 = src[s++];
                    int dist = ((b1 & 0x0F) << 8 | b2) + 1;
                    int len = b1 >> 4;
                    len = len == 0 ? src[s++] + 0x12 : len + 2;
                    int from = d - dist;
                    if (from < 0) throw new ResourceLoadException("Yaz0 back-reference before start of output");
                    for (int i = 0; i < len && d < size; i++) dst[d++] = dst[from + i];
                }
            }
        }
        return dst;
    }
}
