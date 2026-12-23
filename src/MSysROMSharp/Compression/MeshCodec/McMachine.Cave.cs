using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// The part for the pages of caves (.chunk): what game::cave::ChunkedMeshMgr::decompressMeshCodec (0x7100f8c1e0) does with a page after its first 0x14 bytes, which
/// is game::cave::DecompressMeshCodec (0x7100f8c320). That uses the same codecs as .mc, without a header: 2 bytes for codec and parameter, and the sizes of the first block.
/// </summary>
internal sealed unsafe partial class McMachine
{
    private const int CavePad = 0x1000, CaveStack = 0x10000;

    /// <summary>
    /// Unpacks a page: <paramref name="page"/> gets the vertices (words) and after them the indices (half words). Gives the result of the exe's function, 0 if all went well; the game goes on
    /// with what there is otherwise.
    /// </summary>
    internal static int DecodeCavePage(ReadOnlySpan<byte> data, Span<byte> page, uint vertexSize, uint indexSize, uint workSize)
    {
        // what the exe does not check, and where it would leave its buffers
        if (workSize > McDecompressor.EngineWorkSize) throw new ResourceLoadException($"Cave page: its work size 0x{workSize:x} is more than there is (0x{McDecompressor.EngineWorkSize:x})");
        if ((ulong)vertexSize + indexSize > (ulong)page.Length) throw new ResourceLoadException("Cave page: vertices and indices are larger than the page");
        int source = data.Length + CavePad, output = page.Length + CavePad; byte* all = (byte*)NativeMemory.AlignedAlloc((nuint)((long)Up(source) + Up(output) + McDecompressor.EngineWorkSize + CaveStack), 0x1000);
        try
        {
            byte* src = all, dst = src + Up(source), work = dst + Up(output), stack = work + McDecompressor.EngineWorkSize;
            new Span<byte>(src, Up(source)).Clear(); new Span<byte>(dst, Up(output)).Clear(); new Span<byte>(work, McDecompressor.EngineWorkSize + CaveStack).Clear(); data.CopyTo(new Span<byte>(src, data.Length));
            if (data.Length >= 8 && (*src & 3) != 3) McDecompressor.CheckBlockChain(src, data.Length, 8);
            byte* top = stack + CaveStack - 0x80; var a = (ulong*)top;
            a[0] = (ulong)(a + 4); a[1] = (ulong)(a + 7); a[2] = (ulong)work; a[3] = workSize;                                                                                    // the two streams, and the work memory
            a[4] = (ulong)(dst + vertexSize); a[5] = indexSize; a[6] = 2; a[7] = (ulong)dst; a[8] = vertexSize; a[9] = 4;
            ulong* R = stackalloc ulong[RegisterWords]; new Span<ulong>(R, RegisterWords).Clear();
            R[0] = (ulong)a; R[1] = (ulong)src; R[2] = (ulong)data.Length; R[31] = (ulong)top;
            new McMachine().F_7100f8c320(R); new ReadOnlySpan<byte>(dst, page.Length).CopyTo(page); return (int)R[0];
        }
        finally { NativeMemory.AlignedFree(all); }
        static int Up(int n) => n + 0xfff & ~0xfff;
    }
}
