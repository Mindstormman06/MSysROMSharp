using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Audio;

/// <summary>
/// The metadata of a sound ("AMTA", a .bameta file). Only what code of the exe reads is here. There is more in the files: values about
/// loudness and send settings, for which no reader was found.
/// </summary>
public sealed class AudioMetadata
{
    private const ulong Magic = 0x0500feff41544d41;                // "AMTA", little-endian, version 5
    private readonly ReadOnlyMemory<byte> _data;

    /// <param name="data">Starts with the metadata; what comes after it is not looked at.</param>
    public AudioMetadata(ReadOnlyMemory<byte> data)
    {
        if (!Is(data.Span)) throw new InvalidDataException("not the metadata of a sound: the game wants AMTA, little-endian, version 5");
        _data = data;
    }

    internal static bool Is(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt64LittleEndian(s) == Magic;

    /// <summary>The file from here on, for what this class does not read.</summary>
    public ReadOnlyMemory<byte> Raw => _data;
    public string Name => Text(0x24 + (int)U32(0x24));
    /// <summary>The number that the exe hands on with the name (atom::Clip::initialize 0x71009cafa8). In the game's files: the CRC32 of the name.</summary>
    public uint NameHash => U32(0x28);
    public uint Flags => U32(0x2c);
    /// <summary>The sound is played from its own file, whose name is <see cref="Name"/> with ".bwav" (SoundControllerProxy::setupAsset 0x71009c9bb0).</summary>
    public bool IsStreamed => (Flags & 1) != 0;
    /// <summary>For streamed sounds: the start of the waveform is there too (0x710121b3f8, where it is a file with ".prefetch.bwav").</summary>
    public bool HasPrefetch => (Flags & 2) != 0;
    public bool IsLooped => (Flags & 4) != 0;
    /// <summary>The waveform goes to the Opus decoder.</summary>
    public bool IsOpus => (Flags & 0x10) != 0;

    /// <summary>The silent samples at the end, if the file has the number (bit 4 of the word at the start of its values; the values that are there follow in the order of their bits).</summary>
    public uint? TailSampleCount => U32(0x10) is var o and not 0 && U32((int)o) is var bits && (bits & 0x10) != 0 ? U32((int)o + 4 * System.Numerics.BitOperations.PopCount(bits & 0x1f)) : null;

    public int TrackCount => _data.Span[0x30];

    /// <summary>A number for each channel of a track, in the order in which the waveform has them (0x7100d805a8).</summary>
    public byte[] TrackChannels(int track)
    {
        var s = _data.Span;
        if ((uint)track >= (uint)TrackCount) throw new ArgumentOutOfRangeException(nameof(track));
        int p = 0x31;
        for (; track > 0; track--) p += 1 + 2 * s[p];
        var r = new byte[s[p]];
        for (int i = 0; i < r.Length; i++) r[i] = s[p + 1 + 2 * i];
        return r;
    }

    public IReadOnlyList<AudioMarker> Markers
    {
        get
        {
            if (U32(0x14) is not (var o and not 0)) return [];
            var r = new AudioMarker[(int)U32((int)o)];
            for (int i = 0, p = (int)o + 4; i < r.Length; i++, p += 0x10) r[i] = new AudioMarker(Text(p + 4 + (int)U32(p + 4)), U32(p + 8));
            return r;
        }
    }

    /// <summary>Null if there is none, or if it is not "MINF", little-endian, version 0x101 (ResMusicInfo::isValid 0x71019f8488).</summary>
    public MusicInfo? Music => U32(0x18) is var o and not 0 && MusicInfo.Is(_data.Span[(int)o..]) ? new MusicInfo(_data[(int)o..]) : null;

    private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_data.Span[at..]);
    private string Text(int at) { var s = _data.Span[at..]; return Encoding.UTF8.GetString(s[..s.IndexOf((byte)0)]); }
    public override string ToString() => Name;
}

/// <param name="Name">For music often what happens there, such as "Loop Start".</param>
/// <param name="Start">The sample it stands at (MarkerArray::getStart 0x7102262fe8).</param>
public readonly record struct AudioMarker(string Name, uint Start);

/// <param name="Start">The sample from which on it counts.</param>
/// <param name="Tempo">In beats per minute.</param>
/// <param name="Meter">The first number of the meter: 3 for 3/4.</param>
/// <param name="MeterUnit">The second number of the meter: 4 for 3/4.</param>
public readonly record struct MusicTempo(uint Start, float Tempo, ushort Meter, ushort MeterUnit);
/// <param name="Start">The sample it stands at.</param>
/// <param name="Number">Its number in the measure, from 1 on.</param>
public readonly record struct MusicBeat(uint Start, uint Number);

/// <summary>The tempos, beats and measures of a piece of music (aal::ResMusicInfo).</summary>
public sealed class MusicInfo
{
    private const ulong Magic = 0x0101feff464e494d;                // "MINF", little-endian, version 0x101
    private readonly ReadOnlyMemory<byte> _data;
    internal MusicInfo(ReadOnlyMemory<byte> data) => _data = data;
    internal static bool Is(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt64LittleEndian(s) == Magic;

    /// <summary>If it is the same as <see cref="LoopEnd"/>, the music does not loop (0x71022b9d40).</summary>
    public uint LoopStart => U32(0x18);
    public uint LoopEnd => U32(0x1c);

    public int TempoCount => Count(0x2c);
    /// <summary>The number of the tempo where the loop starts; 0xffff in files without a loop.</summary>
    public int LoopTempo => Second(0x2c);
    public MusicTempo Tempo(int i) { int p = At(0x2c, i, 12); return new(U32(p), BinaryPrimitives.ReadSingleLittleEndian(_data.Span[(p + 4)..]), U16(p + 8), U16(p + 10)); }
    public int BeatCount => Count(0x38);
    /// <summary>The number of the beat where the loop starts; 0xffff in files without a loop.</summary>
    public int LoopBeat => Second(0x38);
    public MusicBeat Beat(int i) { int p = At(0x38, i, 8); return new(U32(p), U32(p + 4)); }
    public int MeasureCount => Count(0x3c);
    /// <summary>The number of the measure where the loop starts; 0xffff in files without a loop.</summary>
    public int LoopMeasure => Second(0x3c);
    /// <summary>The sample where a measure starts.</summary>
    public uint Measure(int i) => U32(At(0x3c, i, 4));

    /// <summary>The tempo, beat or measure that the exe takes for a sample (0x710228713c, 0x71022871cc, 0x71022b9f78).</summary>
    public int FindTempo(uint sample) => Search(0x2c, 12, sample);
    public int FindBeat(uint sample) => Search(0x38, 8, sample);
    public int FindMeasure(uint sample) => Search(0x3c, 4, sample);

    private int Search(int list, int size, uint sample)
    {
        uint high = (uint)Count(list), low = 0;
        if (high == 0) return 0;
        int at = At(list, 0, size);
        for (uint i = high >> 1; ;)
        {
            uint v = U32(at + (int)i * size), end;
            if (v == sample) return (int)i;
            if (v < sample) (end, low) = (low, i);
            else (end, high) = (high, i);
            if (end == i) return (int)i;
            i = low + high >> 1;
        }
    }

    // each list: an offset from where the offset stands; there: the number of entries, where the loop starts, the entries
    private int Count(int list) => U32(list) is var o and not 0 ? U16(list + (int)o) : 0;
    private int Second(int list) => U32(list) is var o and not 0 ? U16(list + (int)o + 2) : 0;
    private int At(int list, int i, int size) => (uint)i < (uint)Count(list) ? list + (int)U32(list) + 4 + i * size : throw new ArgumentOutOfRangeException(nameof(i));
    private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_data.Span[at..]);
    private ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_data.Span[at..]);
}
