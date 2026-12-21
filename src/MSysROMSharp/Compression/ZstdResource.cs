using MSysROMSharp.IO;
using ZstdSharp;

namespace MSysROMSharp.Compression;

/// <summary>Zstandard frame header fields the engine looks at.</summary>
public readonly record struct ZstdFrameHeader(ulong ContentSize, bool ContentSizeKnown, uint DictionaryId, bool HasChecksum, int HeaderSize);

/// <summary>
/// Zstd decompression as <c>sead::ParallelZstdDecompressor::tryDecompFromDevice</c>
/// (0x7100a6863c) does it:
/// <list type="number">
///   <item><c>ZSTD_readDecompressedSize</c>: the frame must declare its content size (unknown or error fails the load).</item>
///   <item><c>ZSTD_getFrameHeader</c>: the dictionary comes from the frame's dictId (0 = none).</item>
///   <item>Fails when the decompressed size exceeds the caller's buffer limit (load arg +0x28, 0 = unlimited).</item>
///   <item>Output buffer = align32(size), or size rounded up to the requested alignment.</item>
/// </list>
/// </summary>
public static class ZstdResource
{
    public const uint FrameMagic = 0xFD2FB528;
    public const uint SkippableMagicMask = 0xFFFFFFF0;
    public const uint SkippableMagic = 0x184D2A50;

    public static bool IsZstd(ReadOnlySpan<byte> data) => data.Length >= 4 && Endian.U32LE(data, 0) == FrameMagic;

    /// <summary>Parses the first frame header (zstd v1 format, RFC 8878 §3.1.1.1).</summary>
    public static ZstdFrameHeader ReadFrameHeader(ReadOnlySpan<byte> data)
    {
        if (!IsZstd(data) || data.Length < 5)
            throw new ResourceLoadException("not a zstd frame");
        byte fhd = data[4];
        int fcsFlag = fhd >> 6;
        bool singleSegment = ((fhd >> 5) & 1) != 0;
        bool checksum = ((fhd >> 2) & 1) != 0;
        int dictFlag = fhd & 3;
        int pos = 5;
        if (!singleSegment) pos++; // window descriptor
        uint dictId = 0;
        int dictSize = dictFlag switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
        for (int i = 0; i < dictSize; i++) dictId |= (uint)data[pos + i] << (8 * i);
        pos += dictSize;
        int fcsSize = fcsFlag switch { 0 => singleSegment ? 1 : 0, 1 => 2, 2 => 4, _ => 8 };
        ulong fcs = 0;
        for (int i = 0; i < fcsSize; i++) fcs |= (ulong)data[pos + i] << (8 * i);
        if (fcsSize == 2) fcs += 256;
        pos += fcsSize;
        return new ZstdFrameHeader(fcs, fcsSize != 0, dictId, checksum, pos);
    }

    /// <summary>
    /// Total decompressed size over all frames (ZSTD_findDecompressedSize semantics), or null when any
    /// frame leaves its size unset (the engine then rejects the file).
    /// </summary>
    public static unsafe ulong? ReadDecompressedSize(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
        {
            ulong r = ZstdSharp.Unsafe.Methods.ZSTD_findDecompressedSize(p, (nuint)data.Length);
            // ZSTD_CONTENTSIZE_UNKNOWN = ~0, ZSTD_CONTENTSIZE_ERROR = ~1; the engine requires r < ~1.
            return r >= 0xFFFFFFFFFFFFFFFEul ? null : r;
        }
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
        header = ReadFrameHeader(src);
        ulong? total = ReadDecompressedSize(src)
            ?? throw new ResourceLoadException("zstd frame has no content size; the engine refuses such files");
        if (total > int.MaxValue)
            throw new ResourceLoadException($"zstd content size {total} is too large");
        int size = (int)total.Value;
        if (maxSize != 0 && (uint)size > maxSize)
            throw new ResourceLoadException($"decompressed size 0x{size:X} exceeds load buffer limit 0x{maxSize:X}");
        if (alignment != 0 && (alignment & 0x1F) != 0)
            throw new ResourceLoadException("alignment must be a multiple of 32 (engine rejects others)");

        bufferSize = OutputBufferSize(size, alignment);
        var dst = new byte[size];
        int written;
        if (header.DictionaryId == 0)
        {
            using var d = new Decompressor();
            written = d.Unwrap(src, dst);
        }
        else
        {
            if (dictionaries == null)
                throw new ResourceLoadException($"zstd frame needs dictionary 0x{header.DictionaryId:X8} but no dictionaries are loaded");
            dictionaries.Decompress(header.DictionaryId, src, dst, out written);
        }
        if (written != size)
            throw new ResourceLoadException($"zstd produced {written} bytes, header promised {size}");
        return dst;
    }
}
