using System.Runtime.InteropServices;

namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// Runs the exe's .mc package decoder, and its .zs decoder (McMachine.Zs.cs). The body is not hand-written: <c>McLifted.g.cs</c> is a mechanical
/// translation of the TotK 1.2.1 AArch64 instructions (tools/McLift/lift.py), one C# method per exe function,
/// covering everything the entry points can reach. For .mc:
/// <list type="bullet">
/// <item>two stretches of ares::ParallelMcDecompressor::tryDecompFromDevice (0x7100da3054), where the exe inlines
/// them: the MCPK header check (0x7100da31c4) and, once it holds an output buffer and a work slot, everything up to
/// giving the slot back (0x7100da33a4): zstd context setup, frame loop, mesh buffer header, nn::mc::Decompress;</item>
/// <item>ZSTD_decompressContinue (0x7100a157f0) with its frame header, literals, sequence, dictionary and checksum code;</item>
/// <item>nn::mc::Decompress (0x7100da3958):</item>
/// <item>CreateStackAllocator (0x7100082f20), InitializeStackAllocator (0x7100083030), CreateCodec (0x71000830f0),
/// StackAllocator::DecompressBlock (0x71010cb160) / Alloc (0x7100097870) / Free (0x71000978f8), and the
/// result conversion (0x7100082ff0);</item>
/// <item>the three codecs: CodecNone (0x7100095b94), CodecZstd (0x7100095cd0) and MeshCodec (0x710008327c)
/// with all 113 selectors of T1/T2 and all index modes;</item>
/// <item>the exe's own zstd block decoder: ZSTD_initStaticDCtx, ZSTD_decompressBlock_deprecated (0x71008cc450),
/// ZSTD_insertBlock (0x7102a2c000) and what they call.</item>
/// </list>
/// This class only supplies what the hardware and the sdk supply: registers (x0-x30, sp, v0-v31, NZCV,
/// FPCR), memory to use as the stack, memcpy/memmove/memset, a no-op nn::util::ReferSymbol, and
/// nn::util::BinaryFileHeader::GetFileSize (u32 @0x1C, from the sdk module).
/// <b>Left out:</b> ResFile::ResCast (0x710075ceb4) also relocates the BFRES in place, turning its file offsets into
/// pointers for the address it was loaded at. That has no meaning outside the game, so the offsets stay as stored.
/// nn::mc::Error (0x7100097980), which calls <c>exit(0)</c> in the exe, throws here.
/// </summary>
internal sealed unsafe partial class McMachine
{
    private const int RegisterWords = 97;

    /// <summary>FPCR. The lifted SetFPUState (0x7100095e50) / ResetFPUState (0x7100095e70) switch it; <see cref="Fp"/>
    /// computes with the value SetFPUState sets, which is in force whenever a codec runs.</summary>
    private ulong Fpcr;

    /// <summary>Test hook (MeshCodecCases): stop with <see cref="GroupLimitReached"/> after this many vertex groups, or index batches when negative; 0 = never.</summary>
    private int GroupLimit;
    internal sealed class GroupLimitReached : Exception;

    /// <summary>
    /// nn::mc::Decompress(dst, dstSize, fmsh, fmshSize, work, workSize) on the caller's memory.
    /// <paramref name="stackTop"/> is the initial sp (16-byte aligned, the stack grows down from it).
    /// Like the exe it checks neither <paramref name="dstSize"/> nor <paramref name="workSize"/>.
    /// </summary>
    public static uint Decompress(byte* dst, ulong dstSize, byte* fmsh, ulong fmshSize, byte* work, ulong workSize, byte* stackTop, int groupLimit = 0)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        R[0] = (ulong)dst;
        R[1] = dstSize;
        R[2] = (ulong)fmsh;
        R[3] = fmshSize;
        R[4] = (ulong)work;
        R[5] = workSize;
        R[31] = (ulong)stackTop;
        new McMachine { GroupLimit = groupLimit }.F_7100da3958(R);
        return (uint)R[0];
    }

    /// <summary>How a stretch of tryDecompFromDevice ended (lift.py EXITS). Header check: 0 accepted, 1 rejected.
    /// Decode: 0 done, 2 nn::mc::Decompress failed, 3 zstd error, 4 no zstd context.</summary>
    internal int ExitCode;
    /// <summary>x0 when the stretch ended: the zstd error (a negated ZSTD_ErrorCode) for 3, the nn::mc result for 2.</summary>
    internal long ExitValue;
    /// <summary>The bytes the zstd frame produced (a copy taken before the engine writes the mesh buffers behind them).</summary>
    internal byte[] Resource = [];
    /// <summary>Where the zstd frame ended in the file buffer.</summary>
    internal byte* FrameEnd;
    /// <summary>The FMSH block and the output it goes to; null when the BFRES does not ask for mesh buffers.</summary>
    internal byte* Fmsh, MeshHeader, MeshOutput;

    // tryDecompFromDevice's frame: sub sp, sp, #0x140; add x29, sp, #0xe0
    private const int FrameSize = 0x140, FramePointer = 0xe0, FrameBytesRead = FramePointer - 0x68, FrameTotalSize = 0x34;

    /// <summary>The MCPK header check on the first <paramref name="bytesRead"/> bytes of a file; <paramref name="size"/> is the size the engine allocates.</summary>
    internal static bool CheckHeader(byte* file, uint bytesRead, byte* stackTop, out uint size)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        byte* sp = stackTop - FrameSize;
        *(uint*)(sp + FrameBytesRead) = bytesRead;
        R[23] = (ulong)file;
        R[29] = (ulong)(sp + FramePointer);
        R[31] = (ulong)sp;
        var m = new McMachine();
        m.F_7100da31c4(R);
        size = m.ExitCode == 0 ? *(uint*)(sp + FrameTotalSize) : 0;
        return m.ExitCode == 0;
    }

    /// <summary>
    /// Decodes a whole .mc file held at <paramref name="file"/> into <paramref name="dst"/>
    /// (<paramref name="size"/> bytes, from <see cref="CheckHeader"/>), on the caller's memory.
    /// </summary>
    internal static McMachine DecodePackage(byte* dst, uint size, byte* file, uint fileSize, byte* work, byte* stackTop)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        byte* sp = stackTop - FrameSize;
        *(uint*)(sp + FrameTotalSize) = size;
        R[19] = (ulong)dst;
        R[23] = (ulong)file;
        R[24] = (ulong)work;
        R[25] = fileSize;
        R[27] = (size + 0x1f) & ~0x1fu;
        R[28] = size;
        R[29] = (ulong)(sp + FramePointer);
        R[31] = (ulong)sp;
        var m = new McMachine();
        m.F_7100da33a4(R);
        m.ExitValue = (long)R[0];
        return m;
    }

    private void OnResource(byte* dst, long size, byte* frameEnd)
    {
        Resource = new ReadOnlySpan<byte>(dst, checked((int)size)).ToArray();
        FrameEnd = frameEnd;
    }

    /// <summary>The exe trusts the file here; these inputs would make it write outside the resource.</summary>
    private void OnMesh(byte* resource, byte* header, byte* output, byte* fmsh, long fmshSize, uint size)
    {
        byte* end = resource + size;
        if (header < resource || header + 8 > end || output > end) throw new ResourceLoadException("FMSH buffers start outside the MCPK header size");
        ulong a1 = fmsh[0x19];
        ulong second = ((ulong)output + *(uint*)(fmsh + 0x10) + a1 - 1) & (0 - a1);
        if (second + *(uint*)(fmsh + 0x14) > (ulong)end) throw new ResourceLoadException("FMSH buffers end past the MCPK header size");
        McDecompressor.CheckFmsh(fmsh, fmshSize);
        Fmsh = fmsh;
        MeshHeader = header;
        MeshOutput = output;
    }
}
