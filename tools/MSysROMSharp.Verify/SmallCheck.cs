using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Actor;
using MSysROMSharp.Culling;
using MSysROMSharp.Ecosystem;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Forest;
using MSysROMSharp.Layouts;

/// <summary>Compares the smaller kinds of files with what the exe makes of them (tools/SmallFiles/smallexe.py).</summary>
static partial class SmallCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hx(ReadOnlySpan<byte> b) => Convert.ToHexStringLower(SHA256.HashData(b).AsSpan(0, 8));
    static string F(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static string F(Vector3 v) => $"{F(v.X)} {F(v.Y)} {F(v.Z)}";
    static (float X, float Z) Spot(long t) => ((float)(t * 7919 % 48000 / 4.0 - 6000), (float)(t * 104729 % 40000 / 4.0 - 5000));

    static readonly (string Folder, string Name, Func<ResourceSystem, string, IEnumerable<string>> Lines)[] Kinds =
    [
        ("UI/Map/HeightMap", "*", Heights), ("Preload", "*", (s, n) => s.LoadPreloadList(n).Names), ("Game/DestructiblePiece", "*", Pieces), ("Forest/MainField", "TreeInfo*", Forest), ("Forest/MinusField", "TreeInfo*", Forest),
        ("Ecosystem/FieldMapArea", "Sky*", Areas), ("Game/BluePrint/CombinedActorInfo", "*", Blueprint)
    ];

    /// <summary>--small romfs [part of a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.Exists(Here("SmallReference-1.2.1.bin")) ? File.ReadAllBytes(Here("SmallReference-1.2.1.bin")) : [];
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, lines = 0; void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        var jobs = Kinds.SelectMany(k => Directory.GetFiles(Path.Combine(args[1], k.Folder), k.Name).Select(f => (Name: k.Folder + "/" + (Path.GetFileName(f) is var n && n.EndsWith(".zs") ? n[..^3] : n), k.Lines))).Where(j => only == null || j.Name.Contains(only)).ToList();
        var cull = sys.LoadCullAreas(); foreach (int id in Enumerable.Range(0, 0x280).Concat(Enumerable.Range(0x400, cull.Caves.Count))) jobs.Add(($"Cull {id}", (s, n) => Cull(s, cull, id))); jobs.Add(("Cull special", (s, n) => Special(s, cull)));
        if (only != null) jobs = [.. jobs.Where(j => j.Name.Contains(only))];
        Parallel.ForEach(jobs, Threads, j =>
        {
            try
            {
                var l = j.Lines(sys, j.Name).ToList(); Interlocked.Add(ref lines, l.Count); string text = string.Join('\n', l); if (only != null) { lock (jobs) { Console.WriteLine(j.Name + " "); Console.WriteLine(text); } return; }
                if (!reference.TryGetValue(Key(j.Name), out ulong want)) Say($"{j.Name} is not in the reference"); else if (Key(text) != want) Say($"{j.Name} differs");
            }
            catch (Exception e) { Say($"{j.Name} {e}"); }
        });
        if (only != null) return 0; if (jobs.Count != reference.Count) Say($"the reference has {reference.Count}, not {jobs.Count}");
        Console.WriteLine($"{jobs.Count - bad}/{jobs.Count} files as in the exe, {lines} lines"); return bad == 0 ? 0 : 1;
    }

    static IEnumerable<string> Heights(ResourceSystem sys, string n)
    {
        var f = sys.LoadMapHeights(n); if (!MapHeightFile.GetPath(n[17] switch { 'S' => MapHeightLayer.Sky, 'G' => MapHeightLayer.Ground, _ => MapHeightLayer.Depths }, (int.Parse(n[19..21]) - 5) * 1000 - 1, (int.Parse(n[22..24]) - 4) * 1000 - 1).Equals(n)) yield return "path";
        for (int i = 0; i < 300; i += 50) yield return string.Join(' ', Enumerable.Range(i, 50).Select(t => { var (x, z) = Spot(t); var (h, ground) = f.Find(x, z); return ground ? F(h) : "-"; }));
    }
    static IEnumerable<string> Pieces(ResourceSystem sys, string n)
    {
        var f = sys.LoadDestructiblePieces(n); yield return "read 1, used 1"; foreach (var p in f.Pieces) yield return $"piece [{string.Join(',', p.Neighbours)}] {(p.IsFixed ? 1 : 0)} [{string.Join(',', p.NavMeshBodies)}]";
        foreach (var m in f.NavMeshes) yield return $"mesh {m.Body} after {m.PieceCount}";
    }
    static IEnumerable<string> Forest(ResourceSystem sys, string n)
    {
        var map = n.Contains("Minus") ? ForestMap.MinusField : ForestMap.MainField; var kinds = sys.LoadTreeInfo(map).Kinds; yield return "read 1"; int number = 0;
        foreach (var k in kinds) yield return $"kind {k.Model.File} {k.Model.Unit} {k.SecondModel.File} {k.SecondModel.Unit} number {number++} large {(k.IsLarge ? 1 : 0)} distance {k.Distance} {k.Name}";
        var names = ForestFile.GetPlacementNames(map); var counts = new short[12];
        for (int file = 0; file < names.Count; file++)
        {
            var f = sys.LoadTrees(map, names[file]); yield return $"trees {f.Count}"; var b = new MemoryStream(); var w = new BinaryWriter(b);
            for (int i = 0; i < f.Count; i++)
            {
                var t = f[i]; int model = kinds[t.Kind].Model.File, place = file == 0 ? model : (model >> 1) + 2 + 2 * file; w.Write(t.Hash); foreach (float v in new[] { t.Position.X, t.Position.Y, t.Position.Z, t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Scale }) w.Write(v);
                w.Write((ushort)((t.Flag1 ? 1 : 0) | (t.Flag2 ? 2 : 0))); w.Write((byte)t.Kind); w.Write(t.Brightness); w.Write((short)(model == -1 || t.IsActorOnly ? -1 : counts[place < 9 ? place : 0]++)); if (i % 256 == 255 || i == f.Count - 1) { yield return Hx(b.ToArray()); b.SetLength(0); }
            }

            var first = new List<int>(); var count = new List<int>(); for (int l = 0; l < 4; l++) for (int r = 0; r < 8; r++) for (int c = 0; c < 10; c++) for (int p = 0; p < 16; p++) { var (a, m) = f.GetCell(l, r, c, p); first.Add(a); count.Add(m); }
            yield return $"cells {Hx(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(first)))} {Hx(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(count)))}";
            yield return "sorted " + Hx(MemoryMarshal.AsBytes(Enumerable.Range(0, f.Count).Select(i => f[i].Hash).Order().ToArray().AsSpan()));
        }
        var models = ForestFile.GetModelNames(map).Select(m => sys.LoadTreeModels(map, m)).ToList(); int[] units = map == ForestMap.MainField ? [0, 1, 2, 3, 1, 3, 1, 3] : [.. Enumerable.Range(0, 9)];
        for (int i = 0; i < models.Count; i++) for (int u = 0; u < units.Length; u++) if (units[u] == i) yield return $"model {u} file {i} shape {(int)models[i].Shape} units {models[i].Units.Count} at c";
        foreach (var (m, name) in models.Zip(ForestFile.GetModelNames(map)))
        {
            yield return name; yield return $"shape {(int)m.Shape}"; int i = 0;
            foreach (var u in m.Units) { yield return $"tree {F(u.Bounds.Min)} {F(u.Bounds.Max)} | {string.Join(' ', MemoryMarshal.Cast<byte, uint>(m.RawUnits.Span.Slice(TreeModelFile.UnitSize * i, TreeModelFile.UnitSize)).ToArray().Select(v => v.ToString("x8")))}"; i++; }
        }
        for (int t = 0; t < 400; t++)
        {
            var (x, z) = Spot(t); var p = new Vector3(x, map == ForestMap.MainField ? t * 613 % 5000 - 1500 : -(t * 613 % 3500) + 100, z); float half = (0.5f + t % 7 / 4f) * 0.5f; var (l, r, c, part) = TreePlacementFile.GetCellAt(map, p);
            Vector3 low = new(-3, 0, -2.5f), high = new(3, 7.25f, 2.5f), s = half * (high - low), m = (low + high) * 0.5f; yield return $"at {((l * 8 + r) * 10 + c) * 16 + part} {F(p + (m - s))} {F(p + m + s)}";
        }
    }
    static IEnumerable<string> Areas(ResourceSystem sys, string n)
    {
        var f = Enumerable.Range(0, 5).Select(i => sys.LoadFieldMapAreas((FieldMapAreaLayer)i)).ToList(); var h = sys.LoadAreaHeights(); float[] margins = [150, 60, 400];
        for (int t = 0; t < 6000; t++) { var (x, z) = Spot(t); yield return "area " + string.Join(' ', f.Select(a => a.Find(x, z).ToString("x4"))); }
        for (int t = 0; t < 4000; t++) { var (x, z) = Spot(t); yield return $"sky {F(h.GetSkyRate(new(x, t * 613 % 4000 / 2f - 300, z), margins[t % 3]))} {F(h.GetSecondHeight(x, z))}"; }
    }
    static string Seen(ResourceSystem sys, CullAreas all, CullArea area, Vector3 p, ref CullArea? last, ref CullFile? file)
    {
        string path = last?.Id == area.Id ? "same" : area.Path; if (last?.Id != area.Id) file = sys.LoadCull(area); last = area; var (l, x, y, z) = area.GetCell(p); var found = file == null ? [] : all.GetVisible(area, file, p).OrderBy(f => f.Key).ToList();
        var b = new MemoryStream(); var w = new BinaryWriter(b); foreach (var (id, full) in found) { w.Write(id); w.Write((byte)(full ? 3 : 2)); }
        return $"{path} {area.Id} cell {l} {x} {y} {z}: {found.Count} {Hx(b.ToArray())}";
    }
    static IEnumerable<string> Cull(ResourceSystem sys, CullAreas all, int k)
    {
        CullArea? last = null; CullFile? file = null; bool below = k >= 0x140; int sq = k % 0x140;
        if (k < 0x280)
        {
            int x = (sq / 4 % 10 - 5) * 1000 + 500 * (sq & 1), z = (sq / 40 - 4) * 1000 + 500 * (sq >> 1 & 1);
            for (long t = 0; t < 12; t++) { bool f = t % 4 == 3; float y = t * 613 % 3000 + 0.5f; Vector3 p = new((float)(x + t * 7919 % 2000 / 4.0 + .125), below && !f ? -y : y, (float)(z + t * 104729 % 2000 / 4.0 + .125)); yield return Seen(sys, all, all.Find(p, null, 0, f ? below : null), p, ref last, ref file); }
        }
        else
        {
            var c = all.Caves[k - 0x400]; var o = c.Area.Origin; yield return $"on {(c.IsEnabled ? 1 : 0)}";
            for (long t = 0; t < 12; t++) { Vector3 p = new((float)(o.X + t * 7919 % 2200 / 4.0 - 25), (float)(o.Y + t * 613 % 2200 / 4.0 - 25), (float)(o.Z + t * 104729 % 2200 / 4.0 - 25)); yield return Seen(sys, all, all.Find(p, c.InstanceIds.Count > 0 && c.InstanceIds[0] != 0 ? c.InstanceIds[0] : null), p, ref last, ref file); }
        }
    }
    static IEnumerable<string> Special(ResourceSystem sys, CullAreas all)
    {
        CullArea? last = null; CullFile? file = null;
        for (long t = 0; t < 400; t++) { Vector3 p = new((float)(-4525 + t * 7919 % 4800 / 4.0 - 600), (float)(250 + t * 613 % 4000 / 4.0 - 500), (float)(3570 + t * 104729 % 4800 / 4.0 - 600)); yield return Seen(sys, all, all.Find(p, null, t % 5 != 0 ? 1u << (int)(t % 4) : 0xffff), p, ref last, ref file); }
    }
    static IEnumerable<string> Blueprint(ResourceSystem sys, string n)
    {
        var d = sys.Load(n).Data; yield return $"valid {Valid(d)}"; int count = 1;
        for (int i = 0; i < 12; i++) { var b = d.ToArray(); b[i] ^= (byte)(count++ % 3 is var k && k == 0 ? 1 : k == 1 ? 0x10 : 0x80); yield return $"with byte {i} changed: {Valid(b)}"; }
        static int Valid(ReadOnlyMemory<byte> d) { try { return new CombinedActorInfo(d).Actors.Count > 0 ? 1 : 0; } catch (ResourceLoadException) { return 0; } }
    }
}
