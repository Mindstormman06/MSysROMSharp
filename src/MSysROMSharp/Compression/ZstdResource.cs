using MSysROMSharp.Compression.MeshCodec;
using MSysROMSharp.IO;

namespace MSysROMSharp.Compression;

/// <summary>Zstandard frame header fields the engine looks at.</summary>
public readonly record struct ZstdFrameHeader(ulong ContentSize, bool ContentSizeKnown, uint DictionaryId, bool HasChecksum, int HeaderSize);

/// <summary>
/// Zstd decompression as <c>sead::ParallelZstdDecompressor::tryDecompFromDevice</c>
/// (0x7100a6863c) does it, with the exe's code translated instruction by instruction (see <see cref="McMachine"/>):
/// <list type="number">
///   <item><c>ZSTD_readDecompressedSize</c> (0x7100a68ea0): the first frame must declare its content size (unknown or error fails
///   the load). Only that frame counts. A size of 4 GiB or more is cut to 32 bits.</item>
///   <item><c>ZSTD_getFrameHeader</c> (0x7100a68fd0): the dictionary comes from the frame's dictId (0 = none).</item>
///   <item>Fails when the decompressed size exceeds the caller's buffer limit (load arg +0x28, 0 = unlimited).</item>
///   <item>Output buffer = align32(size), or size rounded up to the requested alignment.</item>
///   <item>A file smaller than one read (0xD0000 bytes) is decoded in one call and may hold several frames, as long as they
///   fit the output buffer. A larger one is decoded read by read and must be exactly one frame.</item>
/// </list>
/// </summary>
public static class ZstdResource
{
    public const uint FrameMagic = 0xFD2FB528;
    public const uint SkippableMagicMask = 0xFFFFFFF0;
    public const uint SkippableMagic = 0x184D2A50;

    private static readonly ZstdDictionaryTable NoDictionaries = new();

    public static bool IsZstd(ReadOnlySpan<byte> data) => data.Length >= 4 && Endian.U32LE(data, 0) == FrameMagic;

    /// <summary>Parses the first frame header (ZSTD_getFrameHeader, 0x7100a68fd0).</summary>
    public static unsafe ZstdFrameHeader ReadFrameHeader(ReadOnlySpan<byte> data)
    {
        if (!IsZstd(data)) throw new ResourceLoadException("not a zstd frame");
        fixed (byte* p = data)
        {
            long r = McMachine.GetFrameHeader(p, (ulong)data.Length, out var h);
            if (r != 0) throw new ResourceLoadException(r > 0 ? "zstd frame header is cut short" : $"bad zstd frame header (ZSTD error {-r})");
            return ToPublic(h);
        }
    }

    /// <summary>
    /// The first frame's decompressed size (ZSTD_readDecompressedSize, 0x7100a68ea0), or null when it
    /// is not declared or the header is bad (the engine then rejects the file).
    /// </summary>
    public static unsafe ulong? ReadDecompressedSize(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
        {
            ulong r = McMachine.GetContentSize(p, (ulong)data.Length);
            // ZSTD_CONTENTSIZE_UNKNOWN = ~0, ZSTD_CONTENTSIZE_ERROR = ~1; the engine requires r < ~1.
            return r >= 0xFFFFFFFFFFFFFFFEul ? null : r;
        }
    }

    /// <summary>The size ares::System::readDecompressedSize (0x71008803a0) takes from the first 0x20 bytes of a .zs file (0x7100880e70); -1 = none.</summary>
    public static unsafe int ReadSizeHint(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data) return McMachine.GetSizeHint(p, (uint)Math.Min(0x20, data.Length));
    }

    /// <summary>Engine output buffer size for a decompressed payload.</summary>
    public static int OutputBufferSize(int decompressedSize, int alignment = 0)
    {
        if (alignment == 0) return (decompressedSize + 0x1F) & ~0x1F;
        return (decompressedSize + alignment - 1) / alignment * alignment;
    }

    /// <summary>
    /// Decompresses a zstd resource the way the engine does. <paramref name="maxSize"/> mirrors load
    /// arg +0x28 (0 = no limit). The returned array is exactly the decompressed size; the engine's
    /// padded buffer size is reported in <paramref name="bufferSize"/>.
    /// </summary>
    public static byte[] Decompress(ReadOnlySpan<byte> src, ZstdDictionaryTable? dictionaries, out ZstdFrameHeader header,
        out int bufferSize, uint maxSize = 0, int alignment = 0)
    {
        if ((alignment & 0x1F) != 0)
            throw new ResourceLoadException("alignment must be a multiple of 32 (engine rejects others)"); // 0x7100a68b94
        var data = (dictionaries ?? NoDictionaries).Decompress(src, maxSize, (uint)alignment, out var h, out bufferSize);
        header = ToPublic(h);
        return data;
    }

    private static ZstdFrameHeader ToPublic(in McMachine.FrameHeader h) =>
        new(h.ContentSize == ulong.MaxValue ? 0 : h.ContentSize, h.ContentSize != ulong.MaxValue, h.DictionaryId, h.HasChecksum != 0, (int)h.HeaderSize);
}
