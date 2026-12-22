using MSysROMSharp.Compression.MeshCodec;
using MSysROMSharp.IO;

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
/// own mesh codec.
///
/// <see cref="Data"/> is the resource exactly as ares::ParallelMcDecompressor::tryDecompFromDevice
/// (0x7100da3054) leaves it in the engine's buffer. All of the following is the exe's own code, translated
/// instruction by instruction (see <see cref="McMachine"/>):
/// <list type="number">
/// <item>the zstd frame is streamed (ZSTD_decompressContinue) into a buffer of <see cref="DecompressedSize"/> bytes;</item>
/// <item>if ResFile byte +0xEE bit 3 is set, the FMSH header sits at <c>align4(end of the zstd frame)</c>;
/// <c>p = align8(fileSize)</c> (nn::util::BinaryFileHeader::GetFileSize = u32 @0x1C, from the sdk module),
/// <c>a = max(FMSH u8 @0x18, u8 @0x19)</c>, <c>dst = alignUp(p + 0x120, a)</c>; the engine writes
/// <c>u32 dst</c> and <c>u32 DecompressedSize</c> at <c>p</c> and calls
/// nn::mc::Decompress(dst, …, fmsh, bytes left in the file, work, 0x280000) (see <see cref="McDecompressor"/>);</item>
/// <item>a non-zero result makes the load fail (this class throws).</item>
/// </list>
/// <b>Different from the game:</b> the BFRES keeps its file offsets, while the engine turns them into pointers right
/// after the zstd step (ResFile::ResCast, relocation table). Also, bytes the engine never writes are uninitialised
/// heap memory there and zero here: the gaps between the BFRES, the header and the buffers, and the padding inside a vertex that no
/// attribute covers (12,112 of the 12,114 files with buffers have some, 48 MB in all). Offsets are relative to the
/// buffer start, which matches the engine as long as its buffer is aligned to at least <c>a</c>
/// (the engine aligns it to max(0x20, 1 &lt;&lt; (flags &amp; 0xF)) or more); see <see cref="MeshAlignment"/>.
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
    /// <summary>The decoded resource, <see cref="DecompressedSize"/> bytes, as the engine's buffer holds it.</summary>
    public byte[] Data { get; }
    /// <summary>True when the BFRES asked for the FMSH buffers (ResFile +0xEE bit 3) and they were decoded.</summary>
    public bool HasMeshBuffers { get; }
    /// <summary>Offset of the u32 pair {buffer offset, size} the engine writes: <c>align8(BFRES file size)</c>; -1 without mesh buffers.</summary>
    public int MeshHeaderOffset { get; } = -1;
    /// <summary>Offset of decoded buffer 0 (index buffers) in <see cref="Data"/>; -1 without mesh buffers.</summary>
    public int IndexBufferOffset { get; } = -1;
    /// <summary>Size of buffer 0 (FMSH u32 @0x10).</summary>
    public int IndexBufferSize { get; }
    /// <summary>Offset of decoded buffer 1 (vertex buffers) in <see cref="Data"/>: <c>alignUp(index offset + size, FMSH u8 @0x19)</c>; -1 without mesh buffers.</summary>
    public int VertexBufferOffset { get; } = -1;
    /// <summary>Size of buffer 1 (FMSH u32 @0x14).</summary>
    public int VertexBufferSize { get; }
    /// <summary>max(FMSH u8 @0x18, u8 @0x19): the alignment the engine applies to the buffer offset.</summary>
    public int MeshAlignment { get; }

    public static bool IsMeshCodec(ReadOnlySpan<byte> data) => data.Length >= 0xC && Endian.U32LE(data, 0) == Magic;

    /// <summary>Engine-exact size, or -1 when sead would reject the header.</summary>
    public static int GetDecompressedSize(ReadOnlySpan<byte> data)
    {
        if (!IsMeshCodec(data)) return -1;
        if (Endian.U16LE(data, 6) != 0 || data[5] >= 2) return -1;
        uint flags = Endian.U32LE(data, 8);
        return (int)((flags >> 5) << (int)(flags & 0xF));
    }

    public unsafe MeshCodecPackage(ReadOnlyMemory<byte> file)
    {
        var r = McDecompressor.Decode(file.Span, d =>
        {
            var m = d.Machine;
            int end = (int)(m.FrameEnd - d.FileStart);
            bool mesh = m.Fmsh != null;
            return (Data: d.Output.ToArray(), m.Resource, FrameEnd: end, Mesh: mesh,
                Header: mesh ? (int)(m.MeshHeader - d.OutputStart) : -1, Buffers: mesh ? (int)(m.MeshOutput - d.OutputStart) : -1);
        });
        var data = file.Span;
        Version0 = data[4];
        Version1 = data[5];
        Flags = Endian.U32LE(data, 8);
        DecompressedSize = r.Data.Length;
        Data = r.Data;
        Bfres = r.Resource;

        int meshStart = (r.FrameEnd + 3) & ~3;
        MeshBlock = meshStart < file.Length ? file[meshStart..] : ReadOnlyMemory<byte>.Empty;
        if (!r.Mesh) return;

        var fmsh = MeshBlock.Span;
        int a1 = fmsh[0x19];
        HasMeshBuffers = true;
        MeshHeaderOffset = r.Header;
        IndexBufferOffset = r.Buffers;
        IndexBufferSize = (int)Endian.U32LE(fmsh, 0x10);
        VertexBufferSize = (int)Endian.U32LE(fmsh, 0x14);
        VertexBufferOffset = (IndexBufferOffset + IndexBufferSize + a1 - 1) & -a1;
        MeshAlignment = Math.Max((int)fmsh[0x18], a1);
    }
}
