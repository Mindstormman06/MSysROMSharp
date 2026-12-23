using System.Runtime.InteropServices;

namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// The .txtg part: what txtg::Decompressor (0x7102681d40, 0x7102681dbc) does with one image, which is a zstd frame without dictionary. It calls the same
/// ZSTD_readDecompressedSize (0x7100a68ea0) and ZSTD_decompressMultiFrame (0x71007bd0b0) as the .zs decoder. This goes in through the small function in front of
/// the latter (0x7100a68dd4), which also sets a zstd context up.
/// </summary>
internal sealed unsafe partial class McMachine
{
    private const int TxtgContextSize = 0x28000, TxtgStackSize = 0x10000;

    /// <summary>Memory to unpack with: a context and a stack.</summary>
    internal sealed class TxtgMemory : IDisposable
    {
        internal readonly byte* Context = (byte*)NativeMemory.AlignedAlloc(TxtgContextSize + TxtgStackSize, 0x1000);
        public void Dispose() => NativeMemory.AlignedFree(Context);
    }

    /// <summary>The size an image unpacks to, or null if the frame doesn't say.</summary>
    internal static ulong? GetImageSize(ReadOnlySpan<byte> frame)
    {
        fixed (byte* p = frame) return p == null ? null : GetContentSize(p, (ulong)frame.Length) is var n && n >= ulong.MaxValue - 1 ? null : n;
    }

    /// <summary>Unpacks an image. False if the frame is broken; what came before the broken place is then in <paramref name="output"/>.</summary>
    internal static bool DecodeImage(ReadOnlySpan<byte> frame, Span<byte> output, TxtgMemory memory)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        new Span<byte>(memory.Context, TxtgContextSize).Clear();
        fixed (byte* src = frame, dst = output)
        {
            byte none = 0;
            R[0] = (ulong)(dst == null ? &none : dst);
            R[1] = (ulong)output.Length;
            R[2] = (ulong)src;
            R[3] = (ulong)frame.Length;
            R[4] = (ulong)memory.Context;
            R[31] = (ulong)(memory.Context + TxtgContextSize + TxtgStackSize);
            new McMachine().F_7100a68dd4(R);
        }
        return (int)R[0] >= 0;
    }
}
