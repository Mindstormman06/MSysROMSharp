using System.Buffers.Binary;
using System.Text;
using MSysROMSharp.Hashing;

namespace MSysROMSharp.Audio;

/// <summary>
/// A sound archive (.bars) as aal::AudioResource reads it (create 0x7100e61278, readAssetInfo_ 0x710121b3f8, existsAsset 0x7102a5c400):
/// sounds found by the CRC32 of their name, each with its metadata and usually a waveform.
/// The exe never checks the size that the file states, and eight archives of the game state one byte too few.
/// </summary>
public sealed class AudioArchive
{
    private const uint Magic = 0x53524142;                         // "BARS"
    private readonly ReadOnlyMemory<byte> _data;
    private readonly int _pairs, _extra;

    public AudioArchive(ReadOnlyMemory<byte> data)
    {
        _data = data;
        var s = data.Span;
        // Anything else the exe takes for a sharc archive with loose .bameta and .bwav files; the game has none of those
        if (U32(s, 0) != Magic) throw new InvalidDataException("not a sound archive: no BARS at the start");
        if (Audio.BigEndian(s[8..])) throw new InvalidDataException("the game refuses big-endian sound archives");
        Version = BinaryPrimitives.ReadUInt16LittleEndian(s[10..]);
        if (Version is not (0x101 or 0x102)) throw new InvalidDataException($"the game refuses sound archives of version {Version:x}; it takes 101 and 102");
        Count = (int)U32(s, 12);
        _pairs = 0x10 + 4 * Count;
        _extra = _pairs + 8 * Count + 4;
        if (Version == 0x102) ExistingCount = (int)U32(s, _extra - 4);
    }

    public int Version { get; }
    public int Count { get; }
    /// <summary>The number of names in the list that only <see cref="Exists"/> looks at. Version 0x101 has none.</summary>
    public int ExistingCount { get; }

    /// <summary>The CRC32 of the name of sound number <paramref name="index"/>. They are in ascending order.</summary>
    public uint NameHash(int index) => U32(_data.Span, 0x10 + 4 * Check(index, Count));
    /// <summary>Entry number <paramref name="index"/> of the list that <see cref="Exists"/> looks at: the CRC32 of a name.</summary>
    public uint ExistingHash(int index) => U32(_data.Span, _extra + 4 * Check(index, ExistingCount));

    /// <summary>
    /// The sound of a name. Null if the archive does not have it, or if the name is longer than 64 bytes, which the exe does not look for.
    /// The exe goes on to other archives then (aal::ResourceMgr::searchResource 0x71007c3428).
    /// </summary>
    public AudioAsset? Find(string name)
    {
        var b = Encoding.UTF8.GetBytes(name);
        return b.Length <= 0x40 && Search(0x10, Count, Crc32.Compute(b)) is var i and >= 0 ? this[i] : null;
    }

    /// <summary>
    /// Whether the archive says that it has the name (existsAsset). It answers from a list of its own, not from the sounds: most
    /// sounds are not in it.
    /// </summary>
    public bool Exists(string name) => ExistingCount != 0 && Search(_extra, ExistingCount, Crc32.Compute(name)) >= 0;

    public AudioAsset this[int index]
    {
        get
        {
            var s = _data.Span;
            int p = _pairs + 8 * Check(index, Count);
            uint meta = U32(s, p), wave = U32(s, p + 4);
            return new AudioAsset(AudioMetadata.Is(s[(int)meta..]) ? new AudioMetadata(_data[(int)meta..]) : null, wave == uint.MaxValue ? null : new Waveform(_data[(int)wave..]));
        }
    }

    /// <summary>The exe's search. In a list that is not sorted it misses entries, just as in the game.</summary>
    private int Search(int at, int count, uint hash)
    {
        var s = _data.Span;
        if (count == 0) return -1;
        for (uint low = 0, high = (uint)count, i = high >> 1; ;)
        {
            uint h = U32(s, at + 4 * (int)i);
            if (h == hash) return (int)i;
            uint end;
            if (h < hash) (end, low) = (low, i);
            else (end, high) = (high, i);
            if (end == i) return -1;
            i = low + high >> 1;
            if (i >= count) return -1;          // the exe would read on behind the list
        }
    }

    private static int Check(int i, int count) => (uint)i < (uint)count ? i : throw new ArgumentOutOfRangeException(nameof(i));
    private static uint U32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt32LittleEndian(s[at..]);
}

/// <summary>A sound: what aal::AssetInfo has after AudioResource::readAssetInfo_. Its methods are those of aal::AssetInfo.</summary>
/// <param name="Metadata">Null if there is no "AMTA" of version 5: the exe leaves the sound empty then, though it says that it found it.</param>
/// <param name="Waveform">Null if the archive has none: then it is only in Voice or Sound/Resource, under the sound's name with ".bwav".</param>
public sealed record AudioAsset(AudioMetadata? Metadata, Waveform? Waveform)
{
    /// <summary>The sample rate of a channel of a track; 0 if there is none (0x7100d80460).</summary>
    public uint GetSampleRate(int track = 0, int channel = 0) =>
        First(track) is int f && Waveform is { IsValid: true } w && f + channel is var c && c >= 0 && c < w.ChannelCount ? w.Channel(Math.Max(c, 0)).SampleRate : 0;

    /// <summary>
    /// The samples of the whole sound (aal::AssetInfo::getNonPrefetchSampleCount 0x7100e600e0). For tracks after the first the exe checks the right channel but then reads
    /// that of the first track with the same number.
    /// </summary>
    public uint GetSampleCount(int track = 0, int channel = 0) =>
        First(track) is int f && Waveform is { IsValid: true } w && f + channel is var c && c >= 0 && c < w.ChannelCount ? w.Channel(Math.Max(channel, 0)).SampleCount : 0;

    /// <summary>The samples without the silence at the end (getNonTailSampleCount 0x7100e6006c).</summary>
    public uint NonTailSampleCount => GetSampleCount() - (Metadata?.TailSampleCount ?? 0);
    public bool IsLooped => Metadata?.IsLooped ?? false;
    public uint LoopStart => Waveform is { IsValid: true } w ? w.LoopStart : 0;
    public uint LoopEnd => Waveform is { IsValid: true } w ? w.LoopEnd : 0;

    private int? First(int track)
    {
        if (Metadata is not { } m || track < 0 || track >= m.TrackCount) return null;
        int n = 0;
        for (int i = 0; i < track; i++) n += m.TrackChannels(i).Length;
        return n;
    }
}

internal static class Audio
{
    /// <summary>The byte order check of the exe's audio files: only FE FF is refused, every other value passes.</summary>
    internal static bool BigEndian(ReadOnlySpan<byte> s) => s[0] == 0xfe && s[1] == 0xff;
}
