using System.Runtime.InteropServices;

namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// Gives <see cref="McMachine"/> the buffers ares::ParallelMcDecompressor::tryDecompFromDevice (0x7100da3054) has,
/// and refuses the files on which the exe would leave them.
///
/// This is the exe's path for a file that fits in one read. For a larger one a worker (0x71010caa2c) feeds the same
/// ZSTD_decompressContinue and nn::mc block decoder from a ring of read chunks; mcref.py runs both and they
/// produce the same bytes. (The worker does not compare the FMSH size with the file size, so it would accept trailing
/// data that this path rejects with result 0x1c.)
///
/// FMSH header (0x22 bytes): +0 "FMSH" (the exe never checks it), u32 @4, u32 @8 work size, u32 @0xC payload size,
/// u32 @0x10 buffer 0 size (index buffers), u32 @0x14 buffer 1 size (vertex buffers), u8 @0x18 / @0x19
/// their alignments, u16 @0x1a codec (bits 0-1: 0 none, 1 zstd, 2 mesh) and codec parameter (bits 2-15),
/// u24 @0x1c / @0x1f the two part sizes of the first block. Buffer 0 is written at <c>dst</c>, buffer 1 at
/// <c>alignUp(dst + size0, align1)</c>. Blocks follow the header back to back; each starts with the LEB128
/// sizes of the <em>next</em> block's two parts, and the block with next sizes 0/0 is the last.
/// </summary>
internal static unsafe class McDecompressor
{
    /// <summary>The work buffer size tryDecompFromDevice passes: one 0x280000-byte slot per decompression core.</summary>
    public const int EngineWorkSize = 0x280000;

    /// <summary>
    /// Memory for the lifted frames. In the game this is the loading thread's stack; the lifted code uses
    /// 0x1190 bytes of it at most over the 1.2.1 romfs, and its contents at entry do not affect the output (see tools/McLift/README.md).
    /// </summary>
    private const int StackSize = 0x10000;

    /// <summary>Decodes a .mc file. <paramref name="read"/> gets the machine while its buffers are still alive.</summary>
    public static T Decode<T>(ReadOnlySpan<byte> file, Func<Decoded, T> read)
    {
        const int pad = 0x1000;     // zeroed room behind each buffer: the exe's zstd copies in 8 and 16 byte steps
        byte* src = null, dst = null, work = null, stack = null;
        try
        {
            src = Alloc(file.Length + pad);
            file.CopyTo(new Span<byte>(src, file.Length));
            stack = Alloc(StackSize);
            if (!McMachine.CheckHeader(src, (uint)file.Length, stack + StackSize, out uint size)) throw new ResourceLoadException("not a valid MCPK header");
            if (size > int.MaxValue - pad) throw new ResourceLoadException($"MCPK header size 0x{size:x} is too large");
            dst = Alloc((int)size + pad);
            // The engine's work slot is reused between files and holds leftovers; the output does not depend on them
            // (tested with poisoned buffers), so a zeroed one is equivalent.
            work = Alloc(EngineWorkSize);
            var m = McMachine.DecodePackage(dst, size, src, (uint)file.Length, work, stack + StackSize);
            switch (m.ExitCode)
            {
                case 0: return read(new Decoded(m, dst, (int)size, src));
                case 2: throw new ResourceLoadException($"nn::mc::Decompress failed (result 0x{(uint)m.ExitValue:x})");
                case 3: throw new ResourceLoadException($"MCPK zstd section is corrupt (ZSTD error {-m.ExitValue})");
                default: throw new ResourceLoadException("MCPK decode failed");
            }
        }
        finally
        {
            NativeMemory.AlignedFree(src);
            NativeMemory.AlignedFree(dst);
            NativeMemory.AlignedFree(work);
            NativeMemory.AlignedFree(stack);
        }
    }

    /// <summary>A finished decode; valid only inside the callback of <see cref="Decode"/>.</summary>
    internal readonly struct Decoded(McMachine machine, byte* output, int size, byte* file)
    {
        public McMachine Machine => machine;
        public ReadOnlySpan<byte> Output => new(output, size);
        public byte* OutputStart => output;
        public byte* FileStart => file;
    }

    // Page-aligned, so absolute and buffer-relative alignment agree for every FMSH alignment.
    private static byte* Alloc(int size)
    {
        byte* p = (byte*)NativeMemory.AlignedAlloc((nuint)size, 0x1000);
        NativeMemory.Clear(p, (nuint)size);
        return p;
    }

    /// <summary>
    /// Two FMSH inputs the exe does not check are refused, because it would read or write past its buffers:
    /// <list type="bullet">
    /// <item>a block chain that runs past the end of the file. The exe would decode whatever memory follows and could
    /// at best return 0x1c (size mismatch), because it compares the block total with the file size at the end;</item>
    /// <item>a header work size (u32 @8) above <see cref="EngineWorkSize"/>. The exe uses the header value and ignores
    /// the size it is given, so it would write into the next core's work buffer. (Largest in 1.2.1: 0x2285b0.)</item>
    /// </list>
    /// </summary>
    internal static void CheckFmsh(byte* fmsh, long fmshSize)
    {
        if (fmshSize < 0x22) throw new ResourceLoadException("FMSH header truncated");
        uint workSize = *(uint*)(fmsh + 8);
        if (workSize > EngineWorkSize) throw new ResourceLoadException($"FMSH work size 0x{workSize:x} is larger than the engine's work buffer (0x{EngineWorkSize:x})");
        CheckBlockChain(fmsh, fmshSize, 0x22);
    }

    /// <summary>Walks the block sizes (readable without decoding) the way DecompressBlock (0x71010cb160) reads them.</summary>
    /// <remarks><paramref name="pos"/>: where the first block is. The six bytes before it have its two sizes.</remarks>
    internal static void CheckBlockChain(byte* fmsh, long size, long pos)
    {
        byte* h = fmsh + pos - 6; uint block = (uint)(h[0] | h[1] << 8 | h[2] << 16) + (uint)(h[3] | h[4] << 8 | h[5] << 16);
        while (block != 0)
        {
            // the exe treats a next-block size with bit 31 set as an error code and stops
            if (block >> 31 != 0) return;
            long end = pos + block;
            if (end > size) throw new ResourceLoadException("FMSH block runs past the end of the file");
            uint next = 0;
            for (int part = 0; part < 2; part++)
            {
                int shift = 0;
                byte c;
                do
                {
                    if (pos >= size) throw new ResourceLoadException("FMSH block runs past the end of the file");
                    c = fmsh[pos++];
                    next += (uint)(c & 0x7f) << (shift & 31);
                    shift += 7;
                } while (c >= 0x80);
            }
            pos = end;
            block = next;
        }
    }
}
