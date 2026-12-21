using MSysROMSharp.IO;
using ZstdSharp;

namespace MSysROMSharp.Compression;

/// <summary>
/// nn::mc MeshCodec package (".mc", used for Model/*.bfres.mc).
///
/// Header check and size: <c>sead::GetMeshCodecDecompressedSize</c> (0x7100880e1c) requires the
/// magic "MCPK", u16 @+6 == 0 and u8 @+5 &lt; 2, and computes
/// <c>size = (flags &gt;&gt; 5) &lt;&lt; (flags &amp; 0xF)</c> from flags u32 @+8.
///
/// Body (vanilla files): a magicless zstd frame holding the BFRES (external-GPU-buffer layout),
/// padded to 4 bytes, then an "FMSH" block of vertex/index streams compressed with nn::mc's
/// own mesh codec (nn::mc::MeshCodec::Decompress / VertexDecompressor).
///
/// This class decodes the zstd section (the BFRES itself) and gives you the FMSH block as raw
/// bytes. It does not decode the FMSH vertex/index codec; a renderer library can do that later.
/// </summary>
public sealed class MeshCodecPackage
{
    public const uint Magic = 0x4B50434D; // "MCPK"

    public byte Version0 { get; }
    public byte Version1 { get; }
    public uint Flags { get; }
    /// <summary>
    /// Size the engine allocates for the fully decoded resource: the BFRES plus the vertex/index
    /// buffers decoded from the FMSH block. It is larger than <see cref="Bfres"/>, because the zstd
    /// section only carries the BFRES headers and the FMSH data fills the rest.
    /// </summary>
    public int DecompressedSize { get; }
    /// <summary>The BFRES ("FRES") recovered from the zstd section.</summary>
    public byte[] Bfres { get; }
    /// <summary>The FMSH block (still mesh-codec compressed); empty if the package has none.</summary>
    public ReadOnlyMemory<byte> MeshBlock { get; }

    public static bool IsMeshCodec(ReadOnlySpan<byte> data) => data.Length >= 0xC && Endian.U32LE(data, 0) == Magic;

    /// <summary>Engine-exact size, or -1 when sead would reject the header.</summary>
    public static int GetDecompressedSize(ReadOnlySpan<byte> data)
    {
        if (!IsMeshCodec(data)) return -1;
        if (Endian.U16LE(data, 6) != 0 || data[5] >= 2) return -1;
        uint flags = Endian.U32LE(data, 8);
        return (int)((flags >> 5) << (int)(flags & 0xF));
    }

    public MeshCodecPackage(ReadOnlyMemory<byte> file)
    {
        var data = file.Span;
        int size = GetDecompressedSize(data);
        if (size < 0) throw new ResourceLoadException("not a valid MCPK header");
        Version0 = data[4];
        Version1 = data[5];
        Flags = Endian.U32LE(data, 8);
        DecompressedSize = size;

        // The zstd frame is stored without its 4-byte magic: put it back so a standard decoder takes it.
        var framed = new byte[data.Length - 0xC + 4];
        BitConverter.TryWriteBytes(framed, ZstdResource.FrameMagic);
        data[0xC..].CopyTo(framed.AsSpan(4));

        ulong frameSize = FindFrameCompressedSize(framed);
        int zstdEnd = 0xC + (int)frameSize - 4;

        var frame = framed.AsSpan(0, (int)frameSize);
        ulong? contentSize = ZstdResource.ReadDecompressedSize(frame);
        var bfres = new byte[contentSize is { } cs && cs <= (ulong)size ? (int)cs : size];
        using (var d = new Decompressor())
        {
            int written = d.Unwrap(frame, bfres);
            Bfres = written == bfres.Length ? bfres : bfres[..written];
        }

        int meshStart = (zstdEnd + 3) & ~3;
        MeshBlock = meshStart < file.Length ? file[meshStart..] : ReadOnlyMemory<byte>.Empty;
    }

    private static unsafe ulong FindFrameCompressedSize(byte[] framed)
    {
        fixed (byte* p = framed)
        {
            ulong r = (ulong)ZstdSharp.Unsafe.Methods.ZSTD_findFrameCompressedSize(p, (nuint)framed.Length);
            if (ZstdSharp.Unsafe.Methods.ZSTD_isError((nuint)r))
                throw new ResourceLoadException("MCPK zstd section is corrupt");
            return r;
        }
    }
}
