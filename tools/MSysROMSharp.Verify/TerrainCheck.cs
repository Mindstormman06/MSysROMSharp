using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Terrain;

/// <summary>Compares the terrain of the game with what the exe makes of it (tools/TerrainFiles/terexe.py).</summary>
static class TerrainCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Sha(ReadOnlySpan<byte> d) => Convert.ToHexStringLower(SHA256.HashData(d).AsSpan(0, 8));
    static string Hex(params float[] v) => string.Join(' ', v.Select(x => BitConverter.SingleToUInt32Bits(x).ToString("x8")));
    static string Words(string s) => s == "" ? "-" : Convert.ToHexStringLower(Encoding.Unicode.GetBytes(s));
    static int Raw(TerrainImageType? t) => t is { } x ? (int)x >> 5 | ((int)x & 31) << 3 : 7;

    /// <summary>One area for each file, as requests in terexe.py.</summary>
    static IEnumerable<(TerrainArea Area, TerrainImageInfo Info)> Requests(TerrainScene s)
    {
        var seen = new HashSet<(int, int, uint)>();
        foreach (var i in s.ImageInfos) foreach (var a in s.Areas) if (a.Has(i) && seen.Add((i.Index, a.Depth, i.HasFiles ? a.Path >> 2 * i.ArchiveLevel : 0))) yield return (a, i);
    }

    /// <summary>--terrain romfs [scene [part of a path], to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]);
        if (args.Length > 2)
        {
            var s = sys.LoadTerrainScene($"TerrainArc/{args[2]}.tscb"); if (args.Length == 3) Console.WriteLine(Text(s));
            else foreach (var (a, i) in Requests(s).Where(r => TerrainImage.GetPath(s, r.Area, r.Info)?.Contains(args[3]) == true)) Console.WriteLine(Text(sys, s, a, i));
            return 0;
        }
        var b = File.ReadAllBytes(Here("TerrainReference-1.2.1.bin")); var reference = new Dictionary<ulong, ulong>();
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0; long bytes = 0; var seen = new ConcurrentDictionary<ulong, byte>(); var files = new ConcurrentDictionary<string, byte>(); int images = 0, unasked = 0;
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        void Check(string name, string text)
        {
            ulong key = Key(name); seen.TryAdd(key, 0);
            if (!reference.TryGetValue(key, out ulong want)) Say($"{name} is not in the reference"); else if (Key(text) != want) Say($"{name} differs");
        }
        var paths = Directory.GetFiles(Path.Combine(args[1], "TerrainArc"), "*.tscb").Select(p => "TerrainArc/" + Path.GetFileName(p)).ToArray(); var scenes = new ConcurrentBag<TerrainScene>();
        Parallel.ForEach(paths, Threads, p => { try { var s = sys.LoadTerrainScene(p); scenes.Add(s); Check(p, Text(s)); } catch (Exception e) { Say($"{p} {e}"); } });
        Parallel.ForEach(Partitioner.Create(scenes.SelectMany(s => Requests(s).Select(r => (s, r.Area, r.Info))).ToArray(), true), Threads, r =>
        {
            var (s, a, i) = r; string? path = TerrainImage.GetPath(s, a, i); string name = $"{s.Path}#{path ?? $"image {a.Name} {Raw(i.Type)} 1 -"}";
            try
            {
                var all = sys.LoadTerrainImages(s, a, i); Check(name, Text(path, a, i, all));
                if (path != null) files.TryAdd(path, 0); foreach (var x in all) { Interlocked.Increment(ref images); Interlocked.Add(ref bytes, x.Data.Length); }
            }
            catch (Exception e) { Say($"{name} {e}"); }
        });
        foreach (var s in scenes) foreach (var f in Directory.GetFiles(Path.Combine(args[1], s.Path), "*.ta.zs")) if (!files.ContainsKey($"{s.Path}/{Path.GetFileName(f)}")) unasked++;
        if (unasked > 0) Say($"{unasked} archives belong to no area"); if (seen.Count != reference.Count) Say("some of the reference was not found");
        Console.WriteLine($"{seen.Count - bad}/{reference.Count} as in the exe: {scenes.Count} scenes with {scenes.Sum(s => s.Areas.Count)} areas, {files.Count} archives with {images} images, {bytes / 1e9:f1} GB");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>--terrain-cases [file]: the made-up files of tools/TerrainFiles/tercases.py.</summary>
    public static int Cases(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("TerrainCases-1.2.1.bin.gz")), CompressionMode.Decompress); using var r = new BinaryReader(z);
        int count = r.ReadInt32(), bad = 0; byte[] Bytes() => r.ReadBytes(r.ReadInt32()); string Str() => Encoding.UTF8.GetString(Bytes()); var kinds = new ConcurrentDictionary<string, int>();
        IEnumerable<(string Name, byte[] Scene, int Request, byte[] File, string Text)> All() { for (int i = 0; i < count; i++) yield return (Str(), Bytes(), r.ReadInt32(), Bytes(), Str()); }
        Parallel.ForEach(Partitioner.Create(All(), EnumerablePartitionerOptions.NoBuffering), Threads, c =>
        {
            string text; var sys = new ResourceSystem(new Files(c.File));
            try
            {
                var s = new TerrainScene("TerrainArc/Case.tscb", c.Scene); text = Text(s);
                if (c.Request >= 0) { var (a, i) = Requests(s).ElementAt(c.Request); text = Text(TerrainImage.GetPath(s, a, i), a, i, sys.LoadTerrainImages(s, a, i)); }
            }
            catch (ResourceLoadException e) { text = "refused"; if (c.Text != text && Interlocked.Increment(ref bad) <= 6) Console.WriteLine($"{c.Name}: {e.Message}, but in the exe {c.Text.Split('\n')[0]}"); }
            catch (Exception e) { text = e.ToString(); }
            kinds.AddOrUpdate((c.Request >= 0 ? "images " : "scenes ") + (c.Text == "refused" ? "refused" : "read"), 1, (_, n) => n + 1);
            if (text == c.Text || text == "refused" || Interlocked.Increment(ref bad) > 6) return;
            var (x, y) = (text.Split('\n'), c.Text.Split('\n')); int at = 0; while (at < Math.Min(x.Length, y.Length) - 1 && x[at] == y[at]) at++;
            lock (kinds) Console.WriteLine($"{c.Name}\n  here {string.Join("\n       ", x[at..].Take(3))}\n  exe  {y[at]}");
        });
        Console.WriteLine($"{count - bad}/{count} cases as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))})");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>A file, whatever it is asked for as.</summary>
    sealed class Files(byte[] file) : IFileDevice
    {
        public string Name => "case";
        public bool Exists(string path) => file.Length > 0;
        public bool TryRead(string path, out ReadOnlyMemory<byte> data) { data = file; return file.Length > 0; }
        public IEnumerable<string> Enumerate(string directory, string searchPattern = "*", bool recursive = false) => [];
    }

    static string Text(ResourceSystem sys, TerrainScene s, TerrainArea a, TerrainImageInfo i) => Text(TerrainImage.GetPath(s, a, i), a, i, sys.LoadTerrainImages(s, a, i));
    static string Text(string? path, TerrainArea a, TerrainImageInfo i, IReadOnlyList<TerrainImage> images) => string.Join('\n',
        images.Select(x => $"{x.Area.Name} {i.DataSize} {Sha(x.Data.Span)}").Prepend($"image {a.Name} {Raw(i.Type)} 1 {path ?? "-"}"));

    /// <summary>The lines of terrain.py.</summary>
    static string Text(TerrainScene s)
    {
        var o = new List<string> { $"scene {Hex(s.CenterX, s.CenterZ, s.Size, s.WorldScale, s.HeightScale)} {Hex(s.MinHeight, s.MaxHeight)} {s.KnotLevel} {s.Path}" };
        foreach (var i in s.ImageInfos)
        {
            uint f = (uint)i.LevelCount << 8 | (uint)i.ArchiveLevel << 13 | (uint)i.Dependencies.Count << 24;
            foreach (var (at, on) in new[] { (6, i.IsReadByVertexShader), (7, i.IsReadByFragmentShader), (12, i.IsNearest), (15, i.HasFiles), (16, i.IsCompressed), (17, i.IsRolledOut), (18, i.IsRearranged), (19, i.IsSizePreferential),
                (20, i.IsResidential), (21, i.IsEditable), (22, i.AffectsVertexPositions), (23, i.IsAttachedToTmb) }) if (on) f |= 1u << at;
            var from = Enumerable.Range(0, 3).Select(k => k < i.Dependencies.Count ? Raw(i.Dependencies[k]) : 7).Concat(i.DependencyIndices.Select(k => k & 0xff));
            o.Add($"info {Raw(i.Type)} {i.Index} {i.Width} {i.Margin} {i.FormatNumber} {f:x} {string.Join(' ', from)} | {i.Alignment} {i.TexelsSize} 4 {i.BoundsSize} {i.Resource?.ToString() ?? "-"} "
                + $"{Hex(i.ClearColor.X, i.ClearColor.Y, i.ClearColor.Z, i.ClearColor.W)} {i.Name} {i.Extension} {Words(i.DisplayName)}");
        }
        foreach (var m in s.Materials) o.Add($"material {m.Index} {m.TextureIndex:x8} {Hex(m.ScaleU, m.ScaleV, m.FabricationMicro, m.FabricationTiling, m.HeightCorrection)} {Hex(m.Color.X, m.Color.Y, m.Color.Z, 1)}");
        string Number(TerrainArea? a) => a == null ? "-" : a.Index.ToString();
        foreach (var a in s.Areas)
            o.Add(string.Join(' ', new[] { $"area {a.Index} {a.Name} {Encoding.UTF8.GetByteCount(a.Name)} {MSysROMSharp.Hashing.Crc32.Compute(a.Name):x8} {a.Depth} {a.ChildIndex} {(a.IsVisible ? 1 : 0)} {a.Serial} {a.Path:x} {a.ImageMask:x} {Number(a.Parent)}" }
                .Concat(a.Children.Select(Number)).Concat(a.Images.Select(i => $"{Raw(i.Info?.Type)}:{(i.IsEdited ? 0x10 : 0):x}:{i.RawMin}:{i.RawMax}"))));
        o.Add($"levels {(s.Areas.Count > 0 ? s.Areas.Max(a => a.Depth) : 0)} {string.Join(' ', s.AreaCounts)}");
        var order = s.Areas.OrderBy(a => a.Serial).SelectMany(a => BitConverter.GetBytes(a.Index)).ToArray(); o.Add($"order {Sha(order)} {order.Length / 4}");
        return string.Join('\n', o);
    }
}
