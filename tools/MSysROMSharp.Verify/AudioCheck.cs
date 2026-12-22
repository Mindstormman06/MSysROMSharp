using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MSysROMSharp.Audio;
using MSysROMSharp.FileSystem;

/// <summary>Compares the sound archives with what the exe's own functions say about them (tools/AudioFiles/audioexe.py).</summary>
static class AudioCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    /// <summary>--audio romfs [reference]: every archive of the game, then the made-up ones</summary>
    public static int Run(string[] args)
    {
        var b = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("AudioReference-1.2.1.bin"));
        var reference = Enumerable.Range(0, b.Length / 16).ToDictionary(i => BitConverter.ToUInt64(b, 16 * i), i => BitConverter.ToUInt64(b, 16 * i + 8));
        var sys = ResourceSystem.OpenRomfs(args[1]);
        var files = Directory.GetFiles(Path.Combine(args[1], "Sound", "Resource"), "*.bars*");
        int bad = 0, sounds = 0; var seen = new System.Collections.Concurrent.ConcurrentDictionary<ulong, byte>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 8 }, f =>
        {
            string name = Path.GetFileName(f); if (name.EndsWith(".zs")) name = name[..^3];
            var d = sys.Load("Sound/Resource/" + name).Data; ulong key = Hash(d.Span); seen[key] = 0;
            string text = Text(d); Interlocked.Add(ref sounds, new AudioArchive(d).Count);
            if ((!reference.TryGetValue(key, out ulong want) || Hash(Encoding.UTF8.GetBytes(text)) != want) && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"  FAIL {name}");
        });
        int missing = reference.Keys.Count(k => !seen.ContainsKey(k));
        Console.WriteLine($"{files.Length:N0} sound archives with {sounds:N0} sounds, {files.Length - bad:N0} read as the exe reads them, {bad} not; {missing} of the reference not found");
        using var z = new StreamReader(new GZipStream(File.OpenRead(Here("AudioCases-1.2.1.txt.gz")), CompressionMode.Decompress));
        int n = 0, wrong = 0;
        while (z.ReadLine() is { } l)
        {
            using var j = JsonDocument.Parse(l); var data = Convert.FromHexString(j.RootElement.GetProperty("file").GetString()!); string want = j.RootElement.GetProperty("text").GetString()!, got; try { got = Text(data); } catch (ArgumentOutOfRangeException e) { got = e.StackTrace!.Replace('\n', ' '); }
            if (got != want && ++wrong <= 10)
            {
                var (x, y) = (got.Split('\n'), want.Split('\n')); int i = 0; while (i < x.Length && i < y.Length && x[i] == y[i]) i++;
                Console.WriteLine($"  FAIL case {n} line {i}: '{x.ElementAtOrDefault(i)}', the exe '{y.ElementAtOrDefault(i)}'");
            }
            n++;
        }
        Console.WriteLine($"{n - wrong:N0} of {n:N0} made-up sound archives read as the exe reads them");
        return bad + missing + wrong == 0 && files.Length > 0 && n > 0 ? 0 : 1;
    }

    public static int Print(string[] args) { Console.OutputEncoding = new UTF8Encoding(false); Console.Write(Text(ResourceSystem.OpenRomfs(args[1]).Load("Sound/Resource/" + args[2]).Data)); return 0; }

    static ulong Hash(ReadOnlySpan<byte> d) => BitConverter.ToUInt64(SHA256.HashData(d));

    /// <summary>What audioexe.py writes: Audio.text there.</summary>
    static string Text(ReadOnlyMemory<byte> d)
    {
        AudioArchive a;
        try { a = new AudioArchive(d); } catch (InvalidDataException) { return "refused\n"; }
        var L = new StringBuilder();
        // the names come from the file, whether or not the exe accepts the metadata
        var names = Enumerable.Range(0, a.Count).Select(i =>
        {
            int p = BitConverter.ToInt32(d.Span[(0x10 + 4 * a.Count + 8 * i)..]) + 0x24; var s = d.Span[(p + BitConverter.ToInt32(d.Span[p..]))..];
            return Encoding.UTF8.GetString(s[..s.IndexOf((byte)0)]);
        });
        foreach (string name in names.Concat(["no such sound", "", new string('x', 0x40), new string('x', 0x41)]))
        {
            var x = a.Find(name); L.Append($"sound {name} {(x != null ? 1 : 0)} {(a.Exists(name) ? 1 : 0)}\n");
            if (x?.Metadata is not { } m) { L.Append(" empty 0\n"); continue; }
            L.Append($" flags {(m.IsStreamed ? 1 : 0)} {(m.IsLooped ? 1 : 0)}{(x.Waveform == null ? " no waveform" : "")}\n");
            for (int t = 0; t <= m.TrackCount; t++)
            {
                byte[] ch = t < m.TrackCount ? m.TrackChannels(t) : [];
                L.Append($" track {(t < m.TrackCount ? 1 : 0)} {string.Join(' ', ch)} | {string.Join(' ', Enumerable.Range(0, ch.Length + 1).Select(c => $"{x.GetSampleRate(t, c)} {x.GetSampleCount(t, c)}"))}\n");
            }
            L.Append($" loop {(x.IsLooped ? 1 : 0)} {x.LoopStart} {x.LoopEnd} samples {x.NonTailSampleCount} {(x.Waveform?.HasSamples ?? true ? 1 : 0)}\n");
            foreach (var k in m.Markers) L.Append($" marker {k.Name} {k.Start}\n");
            if (BitConverter.ToInt32(m.Raw.Span[0x18..]) == 0) continue;
            if (m.Music is not { } u) { L.Append(" no music\n"); continue; }
            L.Append($" music {u.LoopTempo} {u.LoopBeat}\n");
            var at = new List<uint> { 0, u.LoopStart, u.LoopEnd, uint.MaxValue };
            for (int i = 0; i < u.TempoCount; i++) { var t = u.Tempo(i); at.Add(t.Start); L.Append($" tempo {t.Start} {Convert.ToHexStringLower(BitConverter.GetBytes(t.Tempo))} {t.Meter} {t.MeterUnit}\n"); }
            L.Append($" beats {string.Join(' ', Enumerable.Range(0, u.BeatCount).Select(i => u.Beat(i).Number))}\n");
            var z = Enumerable.Range(0, u.MeasureCount).Select(u.Measure).ToArray();
            L.Append($" measures {u.LoopMeasure} {string.Join(' ', z)}\n");
            foreach (uint v in at.Concat(z.SelectMany(v => new[] { v - 1, v, v + 1, v + 20000 }))) L.Append($" at {v} {u.FindTempo(v)} {u.FindBeat(v)} {u.FindMeasure(v)}\n");
        }
        return L.ToString();
    }
}
