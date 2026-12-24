using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MSysROMSharp.Audio;
using static System.Buffers.Binary.BinaryPrimitives;

/// <summary>Compares the samples and the Opus packets of the sound files with what the exe and the console's library make of them (tools/SoundFiles/waveexe.py).</summary>
static class WaveCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xedb88320 : c >> 1; return c; })];
    static uint Crc(ReadOnlySpan<byte> d) { uint c = ~0u; foreach (byte b in d) c = c >> 8 ^ Table[(byte)(c ^ b)]; return ~c; }
    record struct Opus(uint Start, bool Long, int Count, uint Sum);
    record struct Pcm(int Count, uint Sum, AdpcmContext End, (uint At, AdpcmContext Loop, AdpcmContext There)[] Positions);

    /// <summary>--waves romfs</summary>
    public static int Run(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(Here("WaveReference-1.2.1.gz")), CompressionMode.Decompress); var r = new BinaryReader(z); var rows = new List<(string, Pcm[]?, Opus[][]?)>();
        AdpcmContext C() => new(r.ReadUInt16(), r.ReadInt16(), r.ReadInt16());
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            int l = r.ReadUInt16(); int codec = r.ReadByte(); string name = new(r.ReadChars(l)); int channels = r.ReadByte(); Pcm[]? p = codec == 1 ? new Pcm[channels] : null; Opus[][]? o = codec == 2 ? new Opus[channels][] : null;
            for (int c = 0; c < channels; c++)
                if (o != null) { o[c] = new Opus[4]; for (int i = 0; i < 4; i++) o[c][i] = new(r.ReadUInt32(), r.ReadByte() != 0, r.ReadInt32(), r.ReadUInt32()); }
                else { int count = r.ReadInt32(); uint sum = r.ReadUInt32(); var end = C(); var q = new (uint, AdpcmContext, AdpcmContext)[r.ReadByte()]; for (int i = 0; i < q.Length; i++) q[i] = (r.ReadUInt32(), C(), C()); p![c] = new(count, sum, end, q); }
            rows.Add((name, p, o));
        }
        int sounds = 0, positions = 0, lists = 0, bad = 0; void Bad(string s) { if (Interlocked.Increment(ref bad) < 9) Console.WriteLine(s); }
        Parallel.ForEach(rows, row =>
        {
            var (name, p, o) = row; var w = new Waveform(File.ReadAllBytes(Path.Combine(args[1], name)));
            for (int c = 0; c < (p?.Length ?? o!.Length); c++)
                if (p != null)
                {
                    var s = w.Samples(c); Interlocked.Increment(ref sounds); var ch = w.Channel(c); var end = default(AdpcmContext); Adpcm.Decode(ref end, w.Coefficients(c), w.Data.Span.Slice((int)ch.SamplesOffset, Adpcm.SizeOf(s.Length)), s);
                    if (s.Length != p[c].Count || Crc(MemoryMarshal.AsBytes(s.AsSpan())) != p[c].Sum || end != p[c].End) Bad($"{name} channel {c}: the samples differ");
                    foreach (var (at, loop, there) in p[c].Positions)
                    {
                        Interlocked.Increment(ref positions); if (w.ContextAt(c, at) is var x && x != there) Bad($"{name} channel {c} at {at}: {there} in the exe, {x} here");
                        if (ch.Loops.Count == 1 && ch.Loops[0].Context != loop) Bad($"{name} channel {c}: the loop differs");
                    }
                }
                else foreach (var x in o![c])
                    {
                        Interlocked.Increment(ref lists); var m = new MemoryStream(); var b = new BinaryWriter(m); int n = 0;
                        foreach (var k in w.OpusPackets(c, x.Start, x.Long)) { MemoryMarshal.TryGetArray(k.Data, out var a); b.Write(a.Offset); b.Write(a.Count); b.Write(k.Position); b.Write(k.Resets); b.Write(k.IsSilent); b.Write(k.SkippedAtStart); b.Write(k.SkippedAtEnd); n++; }
                        if (n != x.Count || Crc(m.ToArray()) != x.Sum) Bad($"{name} channel {c} from {x.Start}: {x.Count} packets in the exe, {n} here");
                    }
        });
        Console.WriteLine($"{rows.Count} sound files: {sounds} channels of samples, {positions} positions in them, {lists} lists of Opus packets; {bad} differ");
        // the rest of the game's sound files: all of them can be read to the end
        int all = 0, empty = 0, cut = 0; long packets = 0, samples = 0;
        Parallel.ForEach(new[] { "Sound", "Voice" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(args[1], d), "*.bwav", SearchOption.AllDirectories)), f =>
        {
            var d = File.ReadAllBytes(f); if (d.Length == 0) { Interlocked.Increment(ref empty); return; } var w = new Waveform(d);
            try
            {
                for (int c = 0; c < w.ChannelCount; c++)
                    if (w.Channel(c).Codec == WaveformCodec.Opus) { int n = w.OpusPackets(c).Count(); Interlocked.Add(ref packets, n); if (n != w.Channel(c).SampleCount / 960 + 1) Bad($"{f}: {n} packets, {w.Channel(c).SampleCount} samples"); } else Interlocked.Add(ref samples, w.Samples(c).Length);
                Interlocked.Increment(ref all);
            }
            catch (MSysROMSharp.ResourceLoadException e) { Interlocked.Increment(ref cut); Console.WriteLine($"{Path.GetFileName(f)}: {e.Message}"); }
        });
        Console.WriteLine($"{all} sound files read to the end ({empty} empty, {cut} not whole): {samples} samples, {packets} Opus packets; {bad} wrong"); return bad == 0 && cut <= 1 ? 0 : 1;
    }
}
