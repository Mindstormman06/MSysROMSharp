namespace MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// The .szs half: sead::ParallelSZSDecompressor. The lifted entry point is tryDecompFromDevice (0x710225ba54) from
/// 0x710225bb44, where the file is open, to its success or failure exits. A file smaller than a chunk goes through
/// 0x710225b750 and the exe's assembly routine decodeSZSNxAsm64_ (0x710225b7cc); a larger one is handed over chunk by chunk
/// to the state machine 0x710225b47c, here in turn instead of on a thread of its own.
/// </summary>
internal sealed unsafe partial class McMachine
{
    /// <summary>The read size and work buffer ares::System::initializeDecompSystem (0x7101129c68) constructs it with.</summary>
    internal const uint SzsChunkSize = 0x80000;
    internal const int SzsWorkSize = 0x200000;
    private const int SzsObjectSize = 0x1f0;

    // tryDecompFromDevice's frame: sub sp, sp, #0xd0; add x29, sp, #0x70
    private const int SzsFrameSize = 0xd0, SzsFramePointer = 0x70;

    private long _size;
    private byte* _readEnd, _output;

    private void SzsInput(byte* at, int count)
    {
        if (at + count > _readEnd) throw new ResourceLoadException("Yaz0 data ends early (the exe reads on behind the file)");
    }

    private static void SzsRoom(uint length, uint left)
    {
        if (length > left) throw new ResourceLoadException("Yaz0 data is longer than its header says (the exe writes past the buffer and aborts)");
    }

    private void SzsBack(byte* at, uint distance)
    {
        if (at - _output < distance) throw new ResourceLoadException("Yaz0 back-reference before the start of the output (the exe reads what lies before the buffer)");
    }

    /// <summary>sead::GetSzsDecompressedSize (0x7100880584): the header's size. It does not look at the magic.</summary>
    internal static uint GetSzsSize(byte* file)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        R[0] = (ulong)file;
        new McMachine().F_7100880584(R);
        return (uint)R[0];
    }

    internal enum SzsResult { Ok, NeedsOutput, TooShort, Refused, ChunkRefused }

    /// <summary>
    /// One run. With a null <paramref name="output"/> it stops where the exe allocates the buffer, with its size in
    /// <paramref name="bufferSize"/>; with one it decodes into it, as the exe does when the caller brings a buffer.
    /// <paramref name="work"/> holds <see cref="SzsWorkSize"/> bytes. <paramref name="error"/> after a refusal: -1 not Yaz0
    /// or data left over, -2 the output is too small.
    /// </summary>
    internal static SzsResult DecodeSzs(byte* file, long fileSize, uint maxSize, uint alignment, byte* output, byte* work, byte* stackTop,
        out uint size, out uint bufferSize, out int error)
    {
        ulong* R = stackalloc ulong[RegisterWords];
        new Span<ulong>(R, RegisterWords).Clear();
        byte* self = stackalloc byte[SzsObjectSize];
        new Span<byte>(self, SzsObjectSize).Clear();
        *(uint*)(self + 0x70) = SzsChunkSize;
        *(byte**)(self + 0x78) = work;
        *(byte**)(self + 0x80) = self + 0x90;       // stands in for the thread's vtable; see BLR_DIRECT in lift.py
        byte* args = stackalloc byte[0x48];
        new Span<byte>(args, 0x48).Clear();
        *(byte**)(args + 0x20) = output;
        *(uint*)(args + 0x28) = maxSize;
        *(uint*)(args + 0x2c) = alignment;
        byte* sp = stackTop - SzsFrameSize;
        R[19] = (ulong)self;
        R[23] = (ulong)work;
        R[28] = (ulong)args;
        R[29] = (ulong)(sp + SzsFramePointer);
        R[31] = (ulong)sp;
        var m = new McMachine { _file = file, _left = fileSize, _size = fileSize, _output = output };
        m.F_710225bb44(R);
        var result = (SzsResult)m.ExitCode;
        bool sized = result != SzsResult.TooShort;
        size = sized ? *(uint*)(sp + 0xc) : 0;
        bufferSize = sized ? *(uint*)(sp + 0x1c) : 0;
        error = result switch { SzsResult.Refused => (int)R[0], SzsResult.ChunkRefused => *(int*)(self + 0x1e8), _ => 0 };
        return result;
    }
}
