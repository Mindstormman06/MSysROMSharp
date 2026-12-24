using MSysROMSharp.IO;

namespace MSysROMSharp.Audio;

/// <summary>How the samples of a channel are stored.</summary>
public enum WaveformCodec : ushort { Pcm16 = 0, Adpcm = 1, Opus = 2 }

/// <summary>
/// A waveform (.bwav; aal::ResBinaryWaveform 0x7100ec7ccc). The game gives ADPCM and PCM16 to the console's audio renderer as they are, and Opus packet by packet to the
/// console's Opus decoder. <see cref="Samples"/> decodes the first two as the console does; <see cref="OpusPackets"/> gives the packets, which any Opus decoder can take.
/// </summary>
/// <param name="Data">Starts with the waveform; in a sound archive the rest of the archive follows.</param>
public sealed record Waveform(ReadOnlyMemory<byte> Data)
{
    /// <summary>The samples of an Opus packet (0x71022676a8).</summary>
    public const int OpusFrame = 960;
    /// <summary>The game reads Opus files in blocks of this size, or a little less, so that they end with a packet (aal::OpusMgr::initialize 0x71013050f8 with the 0x18000 of aal::System).</summary>
    public const int OpusBlock = 0xc000;
    private readonly FileData _f = new(Data, "waveform");

    /// <summary>"BWAV", not big-endian, version 1. The exe treats a waveform that is not as one without channels.</summary>
    public bool IsValid => _f.U32(0) == 0x56415742 && !Audio.BigEndian(Data.Span[4..]) && _f.U16(6) == 1;
    /// <summary>The same number is in the sound's own file and in the archive (aal::atom::StreamCache::registerClip 0x71009ce754 knows a file by it).</summary>
    public uint Id => _f.U32(8);
    /// <summary>Only the start of a sound that has its own file.</summary>
    public bool IsPrefetch => _f.U16(0xc) != 0;
    public int ChannelCount => _f.U16(0xe);

    /// <summary>The channels one after the other: each has 0x40 bytes and 12 more for each of its loops.</summary>
    public WaveformChannel Channel(int index)
    {
        int p = At(index); var loops = new WaveformLoop[_f.U16(p + 0x38)]; var codec = (WaveformCodec)_f.U16(p);
        for (int i = 0, q = p + 0x40; i < loops.Length; i++, q += 12) loops[i] = new(_f.U32(q), new(_f.U16(q + 4), _f.I16(q + 6), _f.I16(q + 8)));
        return new(codec, _f.U16(p + 2), _f.U32(p + 4), _f.U32(p + 8), _f.U32(p + 0xc), _f.U32(p + 0x30), loops, _f.U16(p + 0x3a), _f.U32(p + 0x3c));
    }
    private int At(int index)
    {
        if ((uint)index >= (uint)ChannelCount) throw new ArgumentOutOfRangeException(nameof(index));
        int p = 0x10; for (; index > 0; index--) p += 0x40 + 12 * _f.U16(p + 0x38); return p;
    }

    /// <summary>False only for a valid waveform whose first channel has no samples (0x7100ec772c).</summary>
    public bool HasSamples => !IsValid || _f.U32(0x18) != 0;
    /// <summary>Where the loop starts that the first channel points to; 0 if it has none (0x71019f8df8).</summary>
    public uint LoopStart => _f.U16(0x4a) < _f.U16(0x48) ? _f.U32(0x50 + 12 * _f.U16(0x4a)) : 0;
    public uint LoopEnd => _f.U32(0x4c);

    /// <summary>The samples of a channel that are in this file, decoded. Not for the Opus file of a sound; the start of one, in an archive, is PCM16.</summary>
    public short[] Samples(int channel)
    {
        var c = Channel(channel); var o = new short[checked((int)c.StoredSampleCount)];
        if (c.Codec == WaveformCodec.Adpcm) { var a = default(AdpcmContext); Adpcm.Decode(ref a, Coefficients(channel), _f.Span(c.SamplesOffset, Adpcm.SizeOf(o.Length)), o); }
        else if (c.Codec == WaveformCodec.Opus && !IsPrefetch) throw _f.Broken("the samples are Opus packets");
        else for (int i = 0; i < o.Length; i++) o[i] = _f.I16(c.SamplesOffset + 2L * i);
        return o;
    }

    /// <summary>
    /// The state of the ADPCM decoder at a sample (0x710126e1cc): that of the last loop that starts there or before, and the samples from there on.
    /// The renderer gets this when a sound goes back to its loop.
    /// </summary>
    public AdpcmContext ContextAt(int channel, uint sample)
    {
        var c = Channel(channel); if (c.Loops.Count == 0) throw _f.Broken("a channel without a loop"); int i = 0; while (i + 1 < c.Loops.Count && c.Loops[i].Start != sample && c.Loops[i + 1].Start <= sample) i++;
        var (start, a) = c.Loops[i]; if (sample > start) Adpcm.Advance(ref a, Coefficients(channel), _f.Span(c.SamplesOffset, Adpcm.SizeOf(checked((int)sample))), start, sample); return a;
    }

    /// <summary>The 16 numbers with which ADPCM is decoded: two for each of the eight predictors. They stay unused for other codecs, except <see cref="Crossfade"/>.</summary>
    public short[] Coefficients(int channel) { int p = At(channel) + 0x10; var o = new short[16]; for (int i = 0; i < 16; i++) o[i] = _f.I16(p + 2 * i); return o; }

    /// <summary>
    /// The start of an Opus sound in an archive has some more samples at its end (240), which go over into those of the sound's own file, where that is picked up behind the start
    /// (0x7102267388 and 0x7102267f98): the first is only from here, the last only from the file, and those between are mixed evenly.
    /// </summary>
    public short[] Crossfade(int channel)
    {
        int p = At(channel); if (_f.U16(p) != (ushort)WaveformCodec.Opus || _f.U32(p + 0x14) == 0) return [];
        long at = _f.U32(p + 0x14); var o = new short[_f.Span(at, 2L * _f.U32(p + 0x10)).Length / 2]; for (int i = 0; i < o.Length; i++) o[i] = _f.I16(at + 2 * i); return o;
    }

    /// <summary>
    /// What the game gives to the Opus decoder to play a channel from <paramref name="start"/> on, until the end (aal::OpusDecoder 0x71022676a8 and what is behind it). Each packet makes
    /// <see cref="OpusFrame"/> samples. A few packets before the start are decoded too, so that the decoder is in the right state.
    /// A looped sound starts again at the start of its loop in the same way.
    /// <paramref name="longWarmUp"/> is false if bit 6 of the metadata's <see cref="AudioMetadata.Flags"/> is set: only one packet before the start then, and not four.
    /// </summary>
    public IEnumerable<OpusPacket> OpusPackets(int channel, uint start = 0, bool longWarmUp = true)
    {
        var c = Channel(channel); long h = c.SamplesOffset;
        if (c.Codec != WaveformCodec.Opus) throw _f.Broken("the samples are not Opus");
        // aal::OpusContext::validate 0x7102267634
        if (_f.U32(h) != 0x80000001 || _f.U8(h + 9) != 1 || _f.U32(h + 0xc) is not (8000 or 12000 or 16000 or 24000 or 48000)) throw _f.Broken("the Opus header is not right");
        return Packets(h + 8 + _f.U32(h + 0x10), _f.U32(h + 0x24), _f.U16(h + 0xa), c.SampleCount, start, longWarmUp);
    }
    private IEnumerable<OpusPacket> Packets(long at, long size, int packet, uint count, uint start, bool longWarmUp)
    {
        uint frame = start / OpusFrame, first = longWarmUp ? Math.Max(frame, 4) - 4 : Math.Max(frame, 1) - 1; long end = at + size; if (packet != 0) at += (long)first * packet;
        long block = at; bool lost = false;
        for (uint i = packet != 0 ? first : 0; Next(at) is > 0 and var n; i++, at += n)
        {
            if (at + n > block + OpusBlock) { block = at; if (i > first && i <= frame) lost = true; }
            if (i < first) continue;
            uint from = Math.Min(i <= frame ? start : i * OpusFrame, count), to = Math.Min((from / OpusFrame + 1) * OpusFrame, count);
            if (i < frame) to = Next(at + n) is var next && (next == 0 || at + n + next > block + OpusBlock) ? start : 0;
            yield return new(_f.Slice(at, n), from, i == first, i < frame, i == frame && !lost ? (int)(start % OpusFrame) : 0, to % OpusFrame != 0 ? (int)(OpusFrame - to % OpusFrame) : 0);
        }
        // a packet has its size in front, with the high byte first, and the state that the coder had at the end of it (nn::codec::GetOpusPacketSize)
        int Next(long p)
        {
            if (p >= end) return 0; uint n = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(_f.U32(p)); return n > 1500 ? throw _f.Broken("a packet is too big") : p + 8 + n > end ? 0 : (int)n + 8;
        }
    }
}

/// <param name="Codec">How the samples are stored.</param>
/// <param name="Speaker">Which speaker the channel is for: 0 and 1 are left and right in front, 2 the middle, 3 the low sounds, 4 and 5 left and right behind (0x71009ca3fc).</param>
/// <param name="SampleRate">Samples per second.</param>
/// <param name="SampleCount">The samples of the whole sound (aal::AssetInfo::getNonPrefetchSampleCount), also in an archive that has only the start of it.</param>
/// <param name="StoredSampleCount">The samples in this file: fewer than <paramref name="SampleCount"/> if it has only the start, 0 if it has none.</param>
/// <param name="SamplesOffset">Where the samples are, from the start of the waveform.</param>
/// <param name="Loops">The game's sounds have one each, which starts at 0 if the sound does not loop.</param>
/// <param name="Loop">The loop that is played.</param>
/// <param name="LoopEnd">Where the loop goes back to its start; <see cref="uint.MaxValue"/> if the sound ends instead.</param>
public readonly record struct WaveformChannel(WaveformCodec Codec, ushort Speaker, uint SampleRate, uint SampleCount, uint StoredSampleCount, uint SamplesOffset, IReadOnlyList<WaveformLoop> Loops, ushort Loop, uint LoopEnd);

/// <param name="Start">The first sample of the loop.</param>
/// <param name="Context">The state of the ADPCM decoder there.</param>
public readonly record struct WaveformLoop(uint Start, AdpcmContext Context);

/// <param name="Data">With the 8 bytes that the console's decoder expects in front: the size, the high byte first, and a number to check the decoder's state with.</param>
/// <param name="Position">Where the packet's first sample that is used belongs in the sound. For packets that are not heard: where the sound starts.</param>
/// <param name="Resets">The decoder forgets all before this packet.</param>
/// <param name="IsSilent">Only for the decoder: none of its samples are used.</param>
/// <param name="SkippedAtStart">Samples at the start of the packet that are not used. If a block ends (<see cref="Waveform.OpusBlock"/>) between the first silent packet and the first one that is heard, the exe forgets these, so the sound starts a little too early.</param>
/// <param name="SkippedAtEnd">Samples at the end of the packet that are not used. The exe also has a number here for the last silent packet of a block, which has no effect.</param>
public readonly record struct OpusPacket(ReadOnlyMemory<byte> Data, uint Position, bool Resets, bool IsSilent, int SkippedAtStart, int SkippedAtEnd);
