using System.Buffers.Binary;

namespace MSysROMSharp.Audio;

/// <summary>
/// A waveform (.bwav; aal::ResBinaryWaveform 0x7100ec7ccc). This is the header: the samples are not decoded.
/// </summary>
/// <param name="Data">Starts with the waveform; in a sound archive the rest of the archive follows.</param>
public sealed record Waveform(ReadOnlyMemory<byte> Data)
{
    /// <summary>"BWAV", not big-endian, version 1. The exe treats a waveform that is not as one without channels.</summary>
    public bool IsValid => U32(0) == 0x56415742 && !Audio.BigEndian(Data.Span[4..]) && U16(6) == 1;
    public int ChannelCount => U16(0xe);

    /// <summary>The channels one after the other: each has 0x40 bytes and 12 more for each of its loops.</summary>
    public WaveformChannel Channel(int index)
    {
        if ((uint)index >= (uint)ChannelCount) throw new ArgumentOutOfRangeException(nameof(index));
        int p = 0x10;
        for (; index > 0; index--) p += 0x40 + 12 * U16(p + 0x38);
        return new(U32(p + 4), U32(p + 8), U32(p + 0x30));
    }

    /// <summary>False only for a valid waveform whose first channel has no samples (0x7100ec772c).</summary>
    public bool HasSamples => !IsValid || U32(0x18) != 0;
    /// <summary>Where the loop starts that the first channel points to; 0 if it has none (0x71019f8df8).</summary>
    public uint LoopStart => U16(0x4a) < U16(0x48) ? U32(0x50 + 12 * U16(0x4a)) : 0;
    public uint LoopEnd => U32(0x4c);

    private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(Data.Span[at..]);
    private ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(Data.Span[at..]);
}

/// <param name="SampleRate">Samples per second.</param>
/// <param name="SampleCount">The samples in this file. A waveform that is only the start of a longer one has fewer than its own file.</param>
/// <param name="SamplesOffset">Where the samples are, from the start of the waveform.</param>
public readonly record struct WaveformChannel(uint SampleRate, uint SampleCount, uint SamplesOffset);
