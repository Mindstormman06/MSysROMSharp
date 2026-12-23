using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Actor;
using MSysROMSharp.Banc;
using MSysROMSharp.Caves;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Stats;

/// <summary>Compares the caves and the .vsts files of the game with what the exe makes of them (tools/CaveFiles/caveexe.py).</summary>
static class CaveCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Sha(ReadOnlySpan<byte> d) => Convert.ToHexStringLower(SHA256.HashData(d).AsSpan(0, 8));
    static string Sha<T>(ReadOnlySpan<T> d) where T : unmanaged => Sha(MemoryMarshal.AsBytes(d));
    static string Hex(params float[] v) => string.Join(' ', v.Select(x => BitConverter.SingleToUInt32Bits(x).ToString("x8")));
    static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);

    /// <summary>--caves romfs [part of a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        string romfs = Path.GetFullPath(args[1]); var sys = ResourceSystem.OpenRomfs(romfs); string? only = args.Length > 2 ? args[2] : null;
        var b = File.ReadAllBytes(Here("CaveReference-1.2.1.bin")); var reference = new Dictionary<ulong, ulong>();
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0; long bytes = 0, triangles = 0; var seen = new ConcurrentDictionary<ulong, byte>(); var kinds = new ConcurrentDictionary<string, int>(); var files = new ConcurrentDictionary<string, byte>();
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        void Check(string kind, string name, Func<string> text)
        {
            if (only != null) { if (name.Contains(only)) Console.WriteLine($"{name}\n{text()}"); return; }
            ulong key = Key(name); seen.TryAdd(key, 0); kinds.AddOrUpdate(kind, 1, (_, n) => n + 1); files.TryAdd(name, 0);
            try { if (!reference.TryGetValue(key, out ulong want)) Say($"{name} is not in the reference"); else if (Key(text()) != want) Say($"{name} differs"); }
            catch (Exception e) { Say($"{name} {e}"); }
        }
        string[] In(string folder, string what) => [.. Directory.GetFiles(Path.Combine(romfs, folder), what, SearchOption.AllDirectories).Select(p => Path.GetRelativePath(romfs, p).Replace('\\', '/')).Order()];
        var jobs = new List<Action>();
        foreach (var path in In("Cave/cave017", "C.crbin"))
        {
            var c = sys.LoadCave(path); Check("caves", path, () => Text(c));
            foreach (var p in c.Chunks is { } k ? k.Pages : default) jobs.Add(() => Page(sys.LoadCaveChunk, CavePage.GetChunkPath, p, c.Chunks));
            foreach (var p in c.Quads is { } q ? q.Pages : default) jobs.Add(() => Page(sys.LoadCaveQuad, CavePage.GetQuadPath, p, null));
            void Page(Func<CaveFile, CavePageInfo, CavePage> load, Func<CaveFile, CavePageInfo, string> name, CavePageInfo p, CaveChunks? meshes) => Check("pages", name(c, p), () =>
            {
                var page = load(c, p); Interlocked.Add(ref bytes, page.Data.Length); if (page.Data.Length != p.Size || !page.IsComplete) return "the size differs, or it is broken";
                // that meshes and vertices are where the library says is seen from the indices
                if (meshes != null) foreach (var m in meshes.Submeshes) if (meshes.Pages[m.Page] == p)
                {
                    int most = 0; foreach (var i in CaveChunks.GetIndices(page, m)) most = Math.Max(most, i); Interlocked.Add(ref triangles, m.TriangleCount);
                    if ((most + 1) * 0x1c > m.FirstIndex * 2) return "vertices where the indices are";
                }
                if (meshes == null && c.Quads!.GetPageLayout(p.Size) == null) return "no layout";
                return $"page 1 {page.Data.Length} {Sha(page.Data.Span)}";
            });
        }
        foreach (var path in In("CaveBounding", "*.vsts.zs")) jobs.Add(() => Check("bounds of caves", path[..^3], () => Text(sys.LoadCaveBounding(path[..^3]))));
        foreach (var dir in Directory.GetDirectories(Path.Combine(romfs, "GrassStats")))
        {
            string name = Path.GetFileName(dir); var s = sys.LoadGrassStats(name); Check("scenes of grass", $"GrassStats/{name}", () => Text(s));
            for (int x = 0; x < s.CountX; x++) for (int z = 0; z < s.CountZ; z++) { var (ux, uz) = (x, z); jobs.Add(() => { if (sys.LoadGrassStatsUnit(s, ux, uz) is { } u) Check("units of grass", s.GetUnitPath(ux, uz), () => Text(u)); }); }
        }
        var partials = sys.LoadVolumeStatsPartials(); Check("scenes of volumes", "VolumeStats/MainField", () => Text(VolumeStatsWorld.MainField)); Units(VolumeStatsWorld.MainField, null);
        for (int i = 0; i < partials.Count; i++) Units(VolumeStatsWorld.MainField, [.. partials.Select((p, k) => k == i ? p : null)]);
        foreach (var dir in Directory.GetDirectories(Path.Combine(romfs, "VolumeStats")))
        {
            string name = Path.GetFileName(dir); if (name is "MainField" or "WorldParam") continue;
            var w = sys.LoadVolumeStats(name); Check("scenes of volumes", $"VolumeStats/{name}", () => Text(w)); Units(w, null);
        }
        void Units(VolumeStatsWorld w, VolumeStatsPartial?[]? p)
        {
            for (int x = 0; x < w.Count.X; x++) for (int z = 0; z < w.Count.Z; z++)
            {
                var (ux, uz) = (x, z); string path = w.GetUnitPath(x, z, p, out int part); if (p != null && part < 0) continue;
                jobs.Add(() => { if (sys.LoadVolumeStatsUnit(w, ux, uz, p) is { } u) Check("units of volumes", path, () => Text(u, path) + $"\npart {part}"); });
            }
        }
        Parallel.ForEach(Partitioner.Create(jobs, true), Threads, j => j()); if (only != null) return 0;
        var unasked = In("Cave/cave017", "*.*").Concat(In("CaveBounding", "*.zs")).Concat(In("GrassStats", "*.zs")).Concat(In("VolumeStats", "*.zs")).Where(f => !f.EndsWith(".rar") && !f.EndsWith("/context.vsts.zs") && !files.ContainsKey(f.EndsWith(".zs") ? f[..^3] : f)).ToArray();
        if (seen.Count != reference.Count) Say("some of the reference was not found");
        Console.WriteLine($"{seen.Count - bad}/{reference.Count} as in the exe: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}; {bytes / 1e9:f1} GB of pages, {triangles / 1e6:f1} million triangles");
        if (unasked.Length > 0) Console.WriteLine($"{unasked.Length} files that the game can't ask for: {string.Join(", ", unasked.Take(3))}…");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>--cave-cases [file]: the made-up files of tools/CaveFiles/cavecases.py.</summary>
    public static int Cases(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("CaveCases-1.2.1.bin.gz")), CompressionMode.Decompress); using var r = new BinaryReader(z);
        int count = r.ReadInt32(), bad = 0; byte[] Bytes() => r.ReadBytes(r.ReadInt32()); string Str() => Encoding.UTF8.GetString(Bytes()); var kinds = new ConcurrentDictionary<string, int>();
        IEnumerable<(string Name, string[] How, byte[] File, string Text)> All() { for (int i = 0; i < count; i++) yield return (Str(), Str().Split('\n'), Bytes(), Str()); }
        Parallel.ForEach(Partitioner.Create(All(), EnumerablePartitionerOptions.NoBuffering), Threads, c =>
        {
            string text, kind = c.Name.Split(' ')[0]; var h = c.How;
            try
            {
                int I(int i) => int.Parse(h[i]); float F(int i) => BitConverter.UInt32BitsToSingle(Convert.ToUInt32(h[i], 16));
                text = kind switch
                {
                    "path" => RuntimePath.Fix(h[0], I(1)),
                    "actor" => RuntimePath.Cave(h[0]),
                    "cave" => Text(new CaveFile("Cave/cave017/Case/C.crbin", c.File)),
                    "page" => CavePage.Read((CavePacking)I(0), c.File) is var p ? $"page 1 {p.Data.Length} {Sha(p.Data.Span)}" : "",
                    "bounds" => Text(new CaveBounding(c.File)),
                    "grid" => Text(new GrassStatsScene(h[0], c.File, F(1))),
                    "grass" => Text(new GrassStatsUnit(c.File)),
                    "world" => World(new VolumeStatsWorld(VolumeStatsWorld.GetName("Banc/GameBancParam/" + h[0])!, c.File), h, null),
                    "surface" => World(VolumeStatsWorld.MainField, h, [.. h[2].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(',')).Select(s => s[0] == "" ? null :
                        new VolumeStatsPartial(s[1], s[2] == "1", new(int.Parse(s[3]), 0, int.Parse(s[4])), new(int.Parse(s[5]), 0, int.Parse(s[6]))))]),
                    "volume" => Text(new VolumeStatsUnit(VolumeStatsWorld.MainField, I(0), I(1), c.File), h[2]),
                    _ => "unknown"
                };
            }
            catch (ResourceLoadException e) { text = "refused"; if (c.Text != text && Interlocked.Increment(ref bad) <= 6) Console.WriteLine($"{c.Name}: {e.Message}, but in the exe {c.Text.Split('\n')[0]}"); }
            catch (Exception e) { text = e.ToString(); }
            kinds.AddOrUpdate(kind + (c.Text == "refused" ? " refused" : " read"), 1, (_, n) => n + 1);
            if (text == c.Text || text == "refused" || Interlocked.Increment(ref bad) > 6) return;
            var (x, y) = (text.Split('\n'), c.Text.Split('\n')); int at = 0; while (at < Math.Min(x.Length, y.Length) - 1 && x[at] == y[at]) at++;
            lock (kinds) Console.WriteLine($"{c.Name}\n  here {string.Join("\n       ", x[at..].Take(3))}\n  exe  {y[at]}");
        });
        Console.WriteLine($"{count - bad}/{count} cases as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))})");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>The numbers of a world, and for places in the second line: the path of a unit, or the number of an area.</summary>
    static string World(VolumeStatsWorld w, string[] h, VolumeStatsPartial?[]? partials)
    {
        var o = new List<string> { Text(w) };
        foreach (var p in h[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(',').Select(int.Parse).ToArray()))
            if (p.Length == 2) { string path = w.GetUnitPath(p[0], p[1], partials, out int part); o.Add($"{path} {part}"); }
            else o.Add(VolumeStatsUnit.GetAreaIndex(w, p[0], p[1], p[2], p[3], p[4]).ToString());
        return string.Join('\n', o);
    }

    /// <summary>The lines of caveexe.py.</summary>
    static string Text(CaveFile f)
    {
        var o = new List<string> { $"cave 1 1 {(f.Chunks != null || f.Quads != null ? f.PageFolder : "-")}" };
        if (f.Chunks is { } c)
        {
            var nodes = c.Nodes; var children = c.Children; var draws = c.Draws; var parent = new SortedDictionary<int, int>(); int pages = c.Pages.Length;
            for (int i = 0; i < nodes.Length; i++) for (int k = children[i].Begin; k < children[i].End; k++) parent[k] = i;
            List<uint> n = [], d = []; int count = 0;
            void Transform(CaveNodeTransform t) => n.AddRange([Bits(t.Offset.X), Bits(t.Offset.Y), Bits(t.Offset.Z), Bits(t.Scale)]);
            void Back(CaveNodeTransform t) => n.AddRange([Bits(t.InverseOffset.X), Bits(t.InverseOffset.Y), Bits(t.InverseOffset.Z), Bits(t.InverseScale)]);
            void Meshes(ReadOnlySpan<CaveSubmesh> all, int instance) { foreach (var m in all) { d.AddRange([m.Page < pages ? m.Page : 0u, (uint)instance, (uint)m.FirstIndex, (uint)m.IndexCount]); count++; } }
            var kinds = new List<byte>();
            for (int i = 0; i < nodes.Length; i++)
            {
                var x = nodes[i]; var t = c.GetTransform(x); n.AddRange([7, draws[i].ShaderValue]); Transform(t); Transform(x.Level == 0 ? t : c.GetTransform(new((ushort)(x.X >> 1), (ushort)(x.Y >> 1), (ushort)(x.Z >> 1), (ushort)(x.Level - 1)))); Back(t);
                foreach (var m in c.GetSubmeshes(i)) { d.Clear(); Meshes(new(in m), i); kinds.AddRange(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(d))); kinds.AddRange(BitConverter.GetBytes((ushort)m.Kind)); }
            }
            o.Add($"nodes {nodes.Length} {Sha<uint>(CollectionsMarshal.AsSpan(n))} {count} {Sha(CollectionsMarshal.AsSpan(kinds))}"); n.Clear(); d.Clear(); count = 0; int at = 0;
            foreach (var (i, p) in parent)
            {
                var t = c.GetTransform(nodes[p]); n.AddRange([7, draws[i].ShaderValue]); Transform(t); Transform(t); Back(t); Meshes(c.GetSubmeshes(p, CaveChunks.GetOctant(nodes[i])), at++);
            }
            if (at > 0) o.Add($"octants {at} {Sha<uint>(CollectionsMarshal.AsSpan(n))} {count} {Sha<uint>(CollectionsMarshal.AsSpan(d))}");
        }
        if (f.Quads is { } q)
        {
            var nodes = q.Nodes; List<ulong> pages = [], none = []; List<uint> a = [], b = [];
            for (int i = 0; i < nodes.Length; i++)
            {
                var quads = q.GetQuads(i); if (quads.Length == 0) continue; var cell = q.GetCell(nodes[i]);
                foreach (var x in quads)
                {
                    pages.Add((ulong)x.Page); a.AddRange([(uint)(cell.Coarser & 0xffff) | (uint)cell.Finer << 16, (uint)i, (uint)cell.X, (uint)cell.Y, (uint)cell.Z, Bits(cell.Scale)]);
                    b.AddRange([(uint)CaveQuads.GetIndexCount(x, cell.Detail), (uint)cell.Detail, (uint)x.FirstVertex, (uint)x.Kind, (uint)x.Page, 0]);
                }
            }
            byte[] both = [.. MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(pages)), .. MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(a))]; o.Add($"quads {nodes.Length} {pages.Count} {Sha(both)} {Sha<uint>(CollectionsMarshal.AsSpan(b))}");
        }
        return string.Join('\n', o);
    }

    static string Text(CaveBounding b)
    {
        IReadOnlyList<Matrix34>[] all = [b.Boxes, b.EnvironmentBoxes, .. b.MaskBoxes, .. new IReadOnlyList<Matrix34>[3 - b.MaskBoxes.Count].Select(_ => (IReadOnlyList<Matrix34>)[])];
        return string.Join('\n', all.Select(l => Sha<Matrix34>(l.ToArray())).Prepend($"bounding {string.Join(' ', all.Select(l => l.Count))} | {Hex(b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z)} 1"));
    }

    static string Text(GrassStatsScene s) =>
        $"grid {Hex(s.Center.X, s.Center.Y, s.Center.Z)} {s.CountX:x8} {s.CountY:x8} {s.CountZ:x8} {Hex(s.Origin.X, s.Origin.Y, s.Origin.Z)} {s.FirstCellX:x8} {0:x8} {s.FirstCellZ:x8}";
    static string Text(GrassStatsUnit u)
    {
        var flags = new ushort[128 * 128]; var plants = new GrassPlants[128 * 128]; for (int z = 0, i = 0; z < 128; z++) for (int x = 0; x < 128; x++, i++) (flags[i], plants[i]) = (u.GetFlags(x, z), u.GetPlants(x, z));
        return $"grass 1 0 {u.DataSize:x} {Sha<ushort>(flags)} {Sha<GrassPlants>(plants)}";
    }

    static string Text(VolumeStatsWorld w)
    {
        static string Three(Int3 v) => $"{v.X} {v.Y} {v.Z}"; return $"world 1 {Three(w.UnitSize)} {Three(w.Origin)} {Three(w.Count)} {w.AreaSize} {Three(w.Margin)}";
    }

    /// <summary>As in caveexe.py.</summary>
    struct Rand(ulong seed) { ulong _s = seed; public int Next(int n) { _s = unchecked(_s * 0x5851F42D4C957F2D + 0x14057B7EF767814F); return (int)((_s >> 33) % (ulong)n); } }

    static string Text(VolumeStatsUnit u, string name)
    {
        var o = new List<string> { "unit 1 0" }; var areas = new string[128];
        for (int i = 0; i < 128; i++)
        {
            if (i >= u.Areas.Count) { areas[i] = "- - - - - - - - - - - 0 0 0 00000000 00000000 00000000"; continue; }
            var a = u.Areas[i]; var p = a.Position; string At(int x) => x < 0 ? "-" : x.ToString("x"); areas[i] = $"{string.Join(' ', Enumerable.Range(0, 8).Select(k => At(a.GetNodesOffset(k))))} {At(a.VoxelInfoOffset)} {At(a.SurfaceOffset)} {At(a.EntryOffset)} {p.X} {p.Y} {p.Z} {Hex(p.X, p.Y, p.Z)}";
        }
        o.Add($"areas 128 {Sha(Encoding.UTF8.GetBytes(string.Join('\n', areas)))}"); var R = new Rand((ulong)(Encoding.UTF8.GetByteCount(name) * 1000003L + u.X * 1009L + u.Z)); int hits = 0; var found = new List<byte>(); var last = new List<Int3>(); var points = new Int3[24]; Span<int> q = stackalloc int[3];
        foreach (var a in u.Areas)
        {
            for (int i = 0; i < 24; i++)
            {
                if (i < 6) { for (int k = 0; k < 3; k++) q[k] = R.Next(264) - 4; }
                else
                {
                    q.Clear(); int at = 0; bool going = true;
                    for (int k = 0; k < 8; k++)
                    {
                        var nodes = a.GetNodes(k); uint w = going && at < nodes.Length ? nodes[at] : 0; int c, n = BitOperations.PopCount(w & 0xff);
                        if (n > 0) { uint m = w & 0xff; for (int s = R.Next(n); s > 0; s--) m &= m - 1; c = BitOperations.TrailingZeroCount(m); at = (int)(w >> 8) + BitOperations.PopCount(w & (1u << c) - 1); } else { going = false; c = R.Next(8); }
                        for (int s = 0; s < 3; s++) q[s] |= (c >> s & 1) << 7 - k;
                    }
                }
                points[i] = new(a.Position.X + q[0], a.Position.Y + q[1], a.Position.Z + q[2]);
            }
            foreach (var p in points) { var r = a.Query(p.X, p.Y, p.Z); if (r.HasVoxel) hits++; found.AddRange(Raw(r)); found.AddRange(new byte[0xc]); }
            last.Add(points[23]);
        }
        o.Add($"found {hits} {Sha(CollectionsMarshal.AsSpan(found))}");
        var ats = last.Select((p, i) =>
        {
            var r = u.Query(new(p.X + .25f, p.Y + .25f, p.Z + .25f)); bool yes = (i & 3) switch { 0 => r.HasVoxel, 1 => r.HasSurface, 2 => r.HasEntry, _ => r.HasVoxel && r.HasSurface && r.HasEntry }; return $"{(yes ? 1 : 0)} {Convert.ToHexStringLower(Raw(r))}";
        }).ToArray();
        o.Add($"at {ats.Length} {Sha(Encoding.UTF8.GetBytes(string.Join('\n', ats)))}"); return string.Join('\n', o);
    }
    /// <summary>As the exe leaves it in memory.</summary>
    static byte[] Raw(VolumeStatsResult r)
    {
        var b = new byte[0x34]; b[0] = (byte)((r.HasVoxel ? 1 : 0) | (r.HasSurface ? 2 : 0) | (r.HasEntry ? 4 : 0)); BitConverter.TryWriteBytes(b.AsSpan(0x1c), r.Info); b[0x1e] = r.Surface; MemoryMarshal.Write(b.AsSpan(0x20), r.Entry); return b;
    }
}
