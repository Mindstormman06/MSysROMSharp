namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// The .zs half: sead::ParallelZstdDecompressor. The lifted entry points are two stretches of tryDecompFromDevice
/// (0x7100a6863c), on either side of the output buffer's allocation:
/// <list type="number">
/// <item>0x7100a686f8: lays out the work buffer, reads the first chunk, reads the frame's size and dictionary id, finds the
/// dictionary in the tree addZsDic built, and applies the caller's size limit and alignment;</item>
/// <item>0x7100a6889c: decodes. A file smaller than a chunk goes through 0x7100a68dd4 (one call of
/// ZSTD_decompressMultiFrame, 0x71007bd0b0); a larger one is handed over chunk by chunk to 0x7100a152a0
/// (a state machine around ZSTD_decompressContinue).</item>
/// </list>
/// The exe runs the second kind on a thread of its own while the caller reads the next chunk into the other half of the
/// work buffer. Here both happen in turn, which cannot change the result: the thread only sees whole chunks.
/// </summary>
internal sealed unsafe partial class McMachine
{
    /// <summary>Size of the object as far as its last field used (+0x728).</summary>
    internal const int DecompressorSize = 0x730;
    /// <summary>The work buffer ares::System gives each decompressor (0x7101129c08).</summary>
    internal const int ZsWorkSize = 0x200000;
    /// <summary>The read size it is constructed with (0x7101129c90).</summary>
    internal const uint ZsChunkSize = 0xd0000;
    internal const int DictionaryObjectSize = 0x6860;
    private const int NodeOffset = 0x90, NodeSize = 0x28, NodeCount = 0x20;

    // tryDecompFromDevice's frame: sub sp, sp, #0x100; add x29, sp, #0xa0
    private const int ZsFrameSize = 0x100, ZsFramePointer = 0xa0, ZsFrameHeader = ZsFramePointer - 0x28;

    private byte* _file;
    private long _left;

    /// <summary>sead::FileHandle::tryRead on a file in memory: a short read at the end is not an error.</summary>
    private ulong ReadChunk(uint* read, byte* buffer, uint size)
    {
        uint n = (uint)Math.Min(size, _left);
        Buffer.MemoryCopy(_file, buffer, size, n);
        _file += n;
        _left -= n;
        _readEnd = buffer + n;
        *read = n;
        return 1;
    }

    /// <summary>The fields the constructor (0x7101129fb8, base 0x710112a250) sets that decoding uses: the chunk size and an empty
    /// tree with 32 free nodes.</summary>
    internal static void InitDecompressor(byte* self)
    {
        new Span<byte>(self, DecompressorSize).Clear();
        *(byte**)(self + 0x78) = self + NodeOffset;
        *(int*)(self + 0x8c) = NodeCount;
        for (int i = 0; i < NodeCount - 1; i++) *(byte**)(self + NodeOffset + i * NodeSize) = self + NodeOffset + (i + 1) * NodeSize;
        *(uint*)(self + 0x590) = ZsChunkSize;
    }

    /// <summary>sead::ZstdResource: builds the ZSTD_DDict for a dictionary file. False when the exe refuses it (corrupt tables).</summary>
    internal static bool CreateDictionary(byte* ddict, byte* data, uint size, byte* stackTop)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        ulong* resource = stackalloc ulong[4];      // only +0x10, the result, is written
        resource[2] = 0;
        R[0] = (ulong)ddict;
        R[19] = (ulong)resource;
        R[21] = size;
        R[22] = (ulong)data;
        R[31] = (ulong)stackTop;
        new McMachine().F_71024a0220(R);
        return resource[2] != 0;
    }

    /// <summary>addZsDic; <paramref name="ddict"/> may be null, as for a dictionary the exe refused.</summary>
    internal static void AddDictionary(byte* self, byte* ddict, byte* stackTop)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        R[0] = (ulong)self;
        R[1] = (ulong)ddict;
        R[31] = (ulong)stackTop;
        new McMachine().F_7101126c84(R);
    }

    /// <summary>Walks the tree as tryDecompFromDevice does. Returns false when the id has no node.</summary>
    internal static bool FindDictionary(byte* self, uint id, out byte* ddict)
    {
        byte* node = *(byte**)(self + 0x70);
        while (node != null)
        {
            uint k = *(uint*)(node + 0x18);
            if (k == id) { ddict = *(byte**)(node + 0x20); return true; }
            node = *(byte**)(node + (k > id ? 0 : 8));
        }
        ddict = null;
        return false;
    }

    /// <summary>ZSTD_getFrameHeader (0x7100a68fd0). Returns its result: 0, the bytes it needs, or a negated ZSTD_ErrorCode.</summary>
    internal static long GetFrameHeader(byte* src, ulong size, out FrameHeader header)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        FrameHeader h = default;
        R[0] = (ulong)&h;
        R[1] = (ulong)src;
        R[2] = size;
        new McMachine().F_7100a68fd0(R);
        header = h;
        return (long)R[0];
    }

    /// <summary>ZSTD_readDecompressedSize (0x7100a68ea0): the first frame's content size, ~0 unknown, ~1 error.</summary>
    internal static ulong GetContentSize(byte* src, ulong size)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        R[0] = (ulong)src;
        R[1] = size;
        new McMachine().F_7100a68ea0(R);
        return R[0];
    }

    /// <summary>0x7100880e70, for ares::System::readDecompressedSize (0x71008803a0): -1 when there is no size.</summary>
    internal static int GetSizeHint(byte* src, uint size)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        R[0] = (ulong)src;
        R[1] = size;
        new McMachine().F_7100880e70(R);
        return (int)R[0];
    }

    /// <summary>ZSTD_frameHeader.</summary>
    internal struct FrameHeader
    {
        public ulong ContentSize, WindowSize;
        public uint BlockSizeMax, FrameType, HeaderSize, DictionaryId, HasChecksum, Unused;
    }

    internal enum ZsResult { Ok, Refused, Failed }

    /// <summary>One decode. <see cref="Open"/> runs up to the allocation of the output, <see cref="Decode"/> from there.</summary>
    internal ref struct ZsJob
    {
        private readonly McMachine _m;
        private readonly byte* _self, _sp;
        private readonly ulong* R;
        /// <summary>Content size of the first frame, and the size the engine allocates for it.</summary>
        public uint Size, BufferSize;
        public FrameHeader Header;
        /// <summary>After a failed decode: -1 or -2 (output too small) from the one-shot decoder, a negative number from the chunked one, 0 when the data ended early.</summary>
        public int Error;

        /// <param name="registers"><see cref="RegisterCount"/> words the caller keeps on its stack.</param>
        /// <param name="self">A copy of the decompressor object. Its tree nodes stay where they are.</param>
        /// <param name="file">The whole .zs file.</param>
        /// <param name="size">Its length.</param>
        /// <param name="work">A buffer of <see cref="ZsWorkSize"/>, 8-byte aligned.</param>
        /// <param name="stackTop">Initial sp.</param>
        public ZsJob(ulong* registers, byte* self, byte* file, long size, byte* work, byte* stackTop)
        {
            _m = new McMachine { _file = file, _left = size };
            _self = self;
            _sp = stackTop - ZsFrameSize;
            R = registers;
            new Span<ulong>(R, RegisterWords).Clear();
            *(byte**)(self + 0x598) = work;
            *(byte**)(self + 0x5a0) = self + 0x5b0;     // stands in for the thread's vtable; see BLR_DIRECT in lift.py
        }

        public ZsResult Open(uint maxSize, uint alignment)
        {
            byte* args = stackalloc byte[0x40];
            new Span<byte>(args, 0x40).Clear();
            *(uint*)(args + 0x28) = maxSize;
            *(uint*)(args + 0x2c) = alignment;
            R[19] = (ulong)_self;
            R[20] = (ulong)args;
            R[29] = (ulong)(_sp + ZsFramePointer);
            R[31] = (ulong)_sp;
            _m.F_7100a686f8(R);
            Size = (uint)R[24];
            BufferSize = (uint)R[26];
            if (_m.ExitCode != 0) return ZsResult.Refused;
            Header = *(FrameHeader*)(_sp + ZsFrameHeader);
            return ZsResult.Ok;
        }

        public ZsResult Decode(byte* output)
        {
            R[22] = 0;
            R[28] = (ulong)output;
            bool chunked = *(uint*)(_sp + 0x34) >= ZsChunkSize;
            _m.F_7100a6889c(R);
            if (_m.ExitCode == 0) return ZsResult.Ok;
            Error = chunked ? *(int*)(_self + 0x720) : (int)R[0];
            return ZsResult.Failed;
        }
    }

    internal const int RegisterCount = RegisterWords;
}
