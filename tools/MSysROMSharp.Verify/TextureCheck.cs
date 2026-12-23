using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Archive;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Textures;

/// <summary>Compares every texture of the game with what the exe and the graphics driver make of it (tools/TextureFiles/texexe.py).</summary>
static class TextureCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hex(ReadOnlySpan<byte> hash) => Convert.ToHexStringLower(hash[..8]);
    /// <summary>The hash of memory as texexe.py writes it: as a number.</summary>
    static string Sha(ReadOnlySpan<byte> d) => BitConverter.ToUInt64(SHA256.HashData(d)).ToString("x16");

    static List<string> Paths(string romfs) => new[] { ("TexToGo", "*.txtg"), ("TexToGo", "*.bntx.zs"), ("UI", "*.bntx.zs"), ("UI/LayoutArchive", "*.blarc.zs") }
        .SelectMany(x => Directory.EnumerateFiles(Path.Combine(romfs, x.Item1), x.Item2, SearchOption.AllDirectories)).OrderByDescending(p => new FileInfo(p).Length)
        .Select(p => Path.GetRelativePath(romfs, p).Replace('\\', '/')).Select(p => p.EndsWith(".zs") ? p[..^3] : p).ToList();

    static IEnumerable<(string Name, Texture? Texture)> Load(ResourceSystem sys, string path)
    {
        if (path.EndsWith(".txtg")) return [(path, sys.LoadTexture(path["TexToGo/".Length..^5]))];
        if (path.EndsWith(".bntx")) return [(path, path.StartsWith("TexToGo/") && !sys.Exists(path[..^5] + ".txtg") ? sys.LoadTexture(path["TexToGo/".Length..^5]) : sys.LoadTextures(path).Textures[0])];
        var archive = sys.OpenArchive(path);
        return archive.Entries.Where(e => e.Name!.EndsWith(".bntx")).SelectMany(e => archive.TryGetFile(e.Index, out var d) ? new TextureArchive(d).Textures.Select((t, i) => ($"{path}//{e.Name}#{i}", (Texture?)t)) : []);
    }

    /// <summary>--textures romfs [part of a path, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]); var paths = Paths(args[1]);
        if (args.Length > 2)
        {
            foreach (var p in paths.Where(p => p.Contains(args[2])).Take(5)) foreach (var (n, t) in Load(sys, p)) Console.WriteLine($"{n}\n{Text(t)}");
            return 0;
        }
        var b = File.ReadAllBytes(Here("TextureReference-1.2.1.bin")); var reference = new Dictionary<ulong, ulong>();
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, sizes = 0; long bytes = 0; var kinds = new ConcurrentDictionary<string, int>(); var seen = new ConcurrentDictionary<ulong, byte>();
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        Parallel.ForEach(Partitioner.Create(paths, EnumerablePartitionerOptions.NoBuffering), Threads, path =>
        {
            try
            {
                foreach (var (name, t) in Load(sys, path))
                {
                    ulong key = Key(name); seen.TryAdd(key, 0);
                    if (!reference.TryGetValue(key, out ulong want)) Say($"{name} is not in the reference");
                    else if (Key(Text(t)) != want) Say($"{name} differs");
                    if (t == null) continue;
                    if (!t.IsComplete) Say($"{name} is not complete");
                    // the size that a .bntx says was worked out by Nintendo's converter, the other is the driver's rule
                    if (t.PackedLayout != null && t.LayerSize * t.LayerCount == t.Memory.Length) Interlocked.Increment(ref sizes);
                    Interlocked.Add(ref bytes, t.Memory.Length); kinds.AddOrUpdate(Path.GetExtension(path), 1, (_, n) => n + 1);
                }
            }
            catch (Exception e) { Say($"{path} {e}"); }
        });
        foreach (var k in reference.Keys.Where(k => !seen.ContainsKey(k)).Take(1)) Say("some textures of the reference were not found");
        Console.WriteLine($"{seen.Count - bad}/{reference.Count} textures as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}), {bytes / 1e9:f1} GB of memory; {sizes} .bntx sizes also follow from the driver's rule");
        return bad == 0 && seen.Count == reference.Count ? 0 : 1;
    }

    /// <summary>The files of a case, and which were asked for. A .bntx is put into a zstd frame that packs nothing.</summary>
    sealed class Files(Dictionary<string, byte[]> files) : IFileDevice
    {
        public readonly List<string> Asked = [];
        public string Name => "case";
        string Ask(string path) { string p = path.EndsWith(".zs") ? path[..^3] : path; if (path.StartsWith("Tex") && Asked.LastOrDefault() != p) Asked.Add(p); return p; }
        public bool Exists(string path) => files.ContainsKey(Ask(path)) && path.EndsWith(".zs") == Ask(path).EndsWith(".bntx");
        public bool TryRead(string path, out ReadOnlyMemory<byte> data)
        {
            data = default; string p = Ask(path); if (!files.TryGetValue(p, out var d)) return false;
            if (p == path) { data = d; return true; }
            var o = new List<byte> { 0x28, 0xb5, 0x2f, 0xfd, 0xa0 }; o.AddRange(BitConverter.GetBytes(d.Length));
            for (int i = 0; i < d.Length; i += 0x20000) { int n = Math.Min(0x20000, d.Length - i); o.AddRange(BitConverter.GetBytes(n << 3 | (i + n == d.Length ? 1 : 0))[..3]); o.AddRange(d.AsSpan(i, n)); }
            data = o.ToArray(); return true;
        }
        public IEnumerable<string> Enumerate(string directory, string searchPattern = "*", bool recursive = false) => [];
    }

    /// <summary>--texture-cases [file]: the made-up files of tools/TextureFiles/texcases.py.</summary>
    public static int Cases(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("TextureCases-1.2.1.bin.gz")), CompressionMode.Decompress); using var r = new BinaryReader(z);
        int count = r.ReadInt32(), bad = 0; byte[] Bytes() => r.ReadBytes(r.ReadInt32()); string Str() => Encoding.UTF8.GetString(Bytes());
        var kinds = new ConcurrentDictionary<string, int>();
        IEnumerable<(string Name, Dictionary<string, byte[]> Files, string Text)> All()
        {
            for (int i = 0; i < count; i++) { string name = Str(); var f = new Dictionary<string, byte[]>(); for (int n = r.ReadInt32(); n > 0; n--) f[Str()] = Bytes(); yield return (name, f, Str()); }
        }
        Parallel.ForEach(Partitioner.Create(All(), EnumerablePartitionerOptions.NoBuffering), Threads, c =>
        {
            string text; var device = new Files(c.Files);
            try
            {
                var t = new ResourceSystem(device).LoadTexture(c.Name); var asked = device.Asked; text = $"asked {string.Join(' ', asked)}\n";
                bool own = t != null && asked.Count == 1; if (own) text += t!.IsComplete ? "result 0\n" : "result -\n";
                text += Text(t); kinds.AddOrUpdate(t == null ? "no texture" : own ? t.IsComplete ? ".txtg" : ".txtg in part" : ".bntx", 1, (_, n) => n + 1);
            }
            catch (ResourceLoadException e) when (e.Message.Contains("past the memory")) { text = "past"; kinds.AddOrUpdate("too large", 1, (_, n) => n + 1); }
            catch (Exception e) { text = e.ToString(); }
            // the exe's error code is not in the library, only that there is one
            string want = System.Text.RegularExpressions.Regex.Replace(c.Text, @"(?m)^result -\d+$", "result -");
            if (text == want || Interlocked.Increment(ref bad) > 6) return;
            var (a, b) = (text.Split('\n'), want.Split('\n')); int at = 0; while (at < Math.Min(a.Length, b.Length) - 1 && a[at] == b[at]) at++;
            lock (kinds) Console.WriteLine($"{c.Name}\n  here {string.Join("\n       ", a[at..].Take(4))}\n  exe  {b[at]}\n  {(a.Length > 2 ? a[1] : "")} {b[Math.Min(1, b.Length - 1)]} {b[Math.Min(2, b.Length - 1)]}");
        });
        Console.WriteLine($"{count - bad}/{count} cases as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))})");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>The lines of texexe.py.</summary>
    static string Text(Texture? t)
    {
        if (t == null) return "none";
        var o = new List<string>(); int target = (int)t.Target; bool planes = t.Target is TextureTarget.Planes;
        o.Add($"entry {t.Name} {t.Dimension} 0 {t.LevelCount} 1 {(int)t.Format:x} {t.GpuAccess} {t.Width} {t.Height} {t.Depth} {t.LayerCount} {(t.PackedLayout is { } p ? p.ToString("x") : "-")} {t.Memory.Length} {t.Alignment} {string.Join(' ', t.Channels.Select(c => (int)c))} {t.ViewDimension}");
        o.Add($"texture {t.Width} {t.Height} {(planes ? t.LayerCount : t.Depth)} {t.LevelCount} {t.FormatInfo.Nvn} {target} 0 4");
        o.Add($"view {string.Join(' ', t.Channels.Select(c => (int)c))} 0 {t.LevelCount} {(t.ViewDimension == 2 ? "- -" : $"0 {t.LayerCount}")} {t.FormatInfo.Nvn} {(int)t.ViewTarget}");
        o.Add($"memory {t.Memory.Length} {t.Alignment} {Sha(t.Memory.Span)}");
        for (int level = 0; level < t.LevelCount; level++)
        {
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var s = t.GetSurface(0, level);
            for (int layer = 0; layer < Math.Max(t.LayerCount, 1); layer++) all.AppendData(t.ReadTexels(layer, level));
            o.Add($"level {level} {s.Width} {s.Height} {s.Depth} {s.RowSize} {(long)s.RowSize * s.RowCount} at {s.Offset} {(t.LayerCount > 1 ? t.GetSurface(1, level).Offset - s.Offset : 0)} {Hex(all.GetHashAndReset())}");
        }
        return string.Join('\n', o);
    }
}
