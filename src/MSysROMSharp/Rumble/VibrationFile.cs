using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.IO;

namespace MSysROMSharp.Rumble;

/// <summary>How the motor of a controller shakes at one moment (nn::hid::VibrationValue): two vibrations at once.</summary>
/// <param name="AmplitudeLow">The strength of the low one, 0 to 1.</param>
/// <param name="FrequencyLow">Its frequency in Hz.</param>
/// <param name="AmplitudeHigh">The strength of the high one, 0 to 1.</param>
/// <param name="FrequencyHigh">Its frequency in Hz.</param>
public readonly record struct VibrationValue(float AmplitudeLow, float FrequencyLow, float AmplitudeHigh, float FrequencyHigh)
{
    /// <summary>What a controller gets when nothing is played.</summary>
    public static VibrationValue None => new(0, 160, 0, 320);
}

/// <summary>
/// A vibration for the controllers (.bnvib), as nn::hid::ParseVibrationFile and RetrieveVibrationValue of the console's own library read it. The files are in
/// <see cref="ArchivePath"/>, and the game loads them all when it starts (engine::rumble::RumbleModule::prepare_ 0x7101061d40).
/// </summary>
public sealed class VibrationFile
{
    /// <summary>The archive with all vibrations.</summary>
    public const string ArchivePath = "Rumble/Common.bnvib.sarc";
    /// <summary>How many values there are for a second.</summary>
    public const int SamplingRate = 200;

    // the table at 0xb3a6b4 of the library: 2^(i / 32), rounded
    private static ReadOnlySpan<uint> Steps =>
    [
        0x3f800000, 0x3f82cd85, 0x3f85aac5, 0x3f88980b, 0x3f8b95c4, 0x3f8ea43c, 0x3f91c3d7, 0x3f94f4f1, 0x3f9837ef, 0x3f9b8d37, 0x3f9ef534, 0x3fa27043, 0x3fa5feda, 0x3fa9a15e, 0x3fad5843, 0x3fb123f6,
        0x3fb504f7, 0x3fb8fbb1, 0x3fbd08a2, 0x3fc12c49, 0x3fc5672c, 0x3fc9b9bf, 0x3fce2489, 0x3fd2a81a, 0x3fd744fe, 0x3fdbfbb5, 0x3fe0ccde, 0x3fe5b906, 0x3feac0c6, 0x3fefe4bd, 0x3ff52581, 0x3ffa83b2,
    ];
    private readonly FileData _values;

    /// <summary>How many values it has.</summary>
    public int Count { get; }
    /// <summary>Whether it goes on until it is stopped.</summary>
    public bool IsLoop { get; }
    /// <summary>The value that it goes back to.</summary>
    public int LoopStart { get; }
    /// <summary>The value behind the last one before it goes back. <see cref="Count"/> for a file that is played once.</summary>
    public int LoopEnd { get; }
    /// <summary>For how many values there is nothing before it goes back.</summary>
    public int LoopInterval { get; }

    /// <exception cref="ResourceLoadException">The library refuses the file.</exception>
    public VibrationFile(ReadOnlyMemory<byte> data)
    {
        var f = new FileData(data, "vibration"); uint head = f.U32(0); ushort format = f.U16(4), rate = f.U16(6);
        if (head < 4) throw f.Broken("its head is too short"); if (format != 3) throw f.Broken($"the unknown format {format}"); if (rate != SamplingRate) throw f.Broken($"{rate} values for a second");
        if (head >= 12)
        {
            uint start = f.U32(8), end = f.U32(12); if (start > end) throw f.Broken("a loop that ends before it starts"); int interval = head >= 16 ? f.I32(16) : 0; if (interval < 0) throw f.Broken("a loop interval below zero");
            (IsLoop, LoopStart, LoopEnd, LoopInterval) = (true, (int)start, (int)end, interval);
        }
        int at = (int)(head + 8); if (at < 0 || at > data.Length) throw f.Broken("it ends early"); uint size = f.U32(at - 4); Count = (int)(size >> 2);
        if (!IsLoop) LoopEnd = Count; else if ((uint)LoopEnd > size >> 2) throw f.Broken("a loop beyond the end"); if ((int)(size + at) > data.Length || (int)(size + at) < 0) throw f.Broken("it ends early");
        _values = new FileData(f.Slice(at, size), "vibration");
    }

    /// <summary>One of the values.</summary>
    public VibrationValue this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count); var v = _values.Span(4L * index, 4);
            return new(v[0] / 255f, Frequency(v[1]), v[2] / 255f, Frequency(v[3])); static float Frequency(byte b) => BitConverter.UInt32BitsToSingle(Steps[b & 0x1f]) * (10 << (b >> 5));
        }
    }

    /// <summary>
    /// The values one after another as nn::hid::VibrationPlayer plays them, one for each 5 ms; without an end if it is a loop. In the <see cref="LoopInterval"/> it is <see cref="VibrationValue.None"/>.
    /// </summary>
    public IEnumerable<VibrationValue> Play()
    {
        int last = 0;
        for (int at = 0; ; last = at++)
        {
            if (!IsLoop) { if (at >= Count) yield break; } else if (at < -LoopInterval || at >= LoopEnd) at = LoopInterval > 0 ? -LoopInterval : LoopStart;
            if (last < 0 && at == 0) at = LoopStart;
            yield return at >= 0 && at < Count ? this[at] : VibrationValue.None;
        }
    }
}

/// <summary>What shakes when the game asks for a rumble by name (engine::rsdb::RumbleCallTable, 0x71010249d4).</summary>
/// <param name="Name">The name.</param>
/// <param name="FileName">The file in <see cref="VibrationFile.ArchivePath"/>.</param>
/// <param name="Gain">The strengths are multiplied with this.</param>
/// <param name="Delay">How long it waits before it begins. No rumble of the game has this.</param>
/// <param name="Length">After how long it stops. 0: at its end. No rumble of the game has this.</param>
public sealed record RumbleCall(string Name, string FileName, float Gain, float Delay, float Length)
{
    internal static RumbleCall Read(ByamlIter row) => new(row.TryGetStringByKey("Name", out var n) ? n : "", row.TryGetStringByKey("BnvibFileName", out var f) ? f : "PresetDon.bnvib",
        row.TryGetFloatByKey("Gain", out float g) ? g : 1, row.TryGetFloatByKey("Delay", out float d) ? d : 0, row.TryGetFloatByKey("Length", out float l) ? l : 0);
}

/// <summary>All vibrations of the game.</summary>
public sealed class RumbleLibrary
{
    /// <summary>The vibrations by the name of their file.</summary>
    public IReadOnlyDictionary<string, VibrationFile> Vibrations { get; }
    /// <summary>The rumbles that the game asks for by name.</summary>
    public IReadOnlyList<RumbleCall> Calls { get; }

    /// <param name="archive"><see cref="VibrationFile.ArchivePath"/></param>
    /// <param name="calls">RSDB/RumbleCall.Product.*.rstbl.byml</param>
    public RumbleLibrary(SarcArchive archive, ByamlDocument calls)
    {
        var files = new Dictionary<string, VibrationFile>(); Vibrations = files; foreach (var e in archive.Entries) if (e.Name is { } n && archive.TryGetFile(e.Index, out var d)) files[n] = new(d);
        var list = new List<RumbleCall>(); Calls = list; var rows = calls.Root; for (int i = 0; i < rows.Size; i++) if (rows.TryGetIterByIndex(i, out var row)) list.Add(RumbleCall.Read(row));
    }

    public RumbleCall? FindCall(string name) => Calls.FirstOrDefault(c => c.Name == name);
}
