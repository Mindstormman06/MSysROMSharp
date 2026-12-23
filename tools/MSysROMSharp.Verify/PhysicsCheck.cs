using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Archive;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;
using MSysROMSharp.Param;
using MSysROMSharp.Banc;
using MSysROMSharp.Physics;

/// <summary>Compares every physics file of the game with what the exe's own code makes of it (tools/PhysicsFiles/physexe.py).</summary>
static class PhysicsCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    /// <summary>Where physexe.py puts a file.</summary>
    const ulong Address = 0x7600000000;

    static ulong Hash(ReadOnlySpan<byte> d) => BitConverter.ToUInt64(SHA256.HashData(d));
    static string Hex(ReadOnlySpan<byte> d) => Convert.ToHexStringLower(d);
    static string Table<T>(IReadOnlyList<T> l) where T : unmanaged => $"{l.Count} {Hash(MemoryMarshal.AsBytes<T>(l.ToArray())):x16}";
    static bool Wanted(string name) => Path.GetExtension(name) is ".bphsh" or ".bphnm" or ".bphsc" or ".bphcl" or ".bphhb";

    /// <summary>All physics files, those in packs too.</summary>
    static void Each(string romfs, Action<string, ReadOnlyMemory<byte>> what, string part = "")
    {
        var sys = ResourceSystem.OpenRomfs(romfs);
        var paths = Directory.EnumerateFiles(romfs, "*.zs", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(romfs, p).Replace('\\', '/')[..^3]).Where(p => p.EndsWith(".pack") || Wanted(p) && p.Contains(part)).Order(StringComparer.Ordinal).ToList();
        Parallel.ForEach(Partitioner.Create(paths, EnumerablePartitionerOptions.NoBuffering), Threads, path =>
        {
            var data = sys.Load(path).Data;
            if (!path.EndsWith(".pack")) { what(path, data); return; }
            var pack = new SarcArchive(data);
            foreach (var e in pack.Entries) if (e.Name is { } n && Wanted(n) && (path + "//" + n).Contains(part) && pack.TryGetFile(e.Index, out var inner)) what(path + "//" + n, inner);
        });
    }

    /// <summary>--physics romfs [reference]</summary>
    public static int Run(string[] args)
    {
        var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("PhysicsReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var seen = new ConcurrentDictionary<ulong, byte>(); var kinds = new ConcurrentDictionary<string, int>(); int bad = 0; var shown = new Dictionary<int, int> { [0] = 0, [1] = 0 }; long values = 0, triangles = 0;
        Each(args[1], (path, data) =>
        {
            ulong key = Hash(data.Span); if (!seen.TryAdd(key, 0)) return;
            string? why; kinds.AddOrUpdate(Path.GetExtension(path), 1, (_, n) => n + 1);
            try
            {
                var (text, files, t) = Text(Path.GetExtension(path), data);
                why = !reference.TryGetValue(key, out ulong want) ? "is not in the reference" : Hash(Encoding.UTF8.GetBytes(text)) != want ? "differs" : null;
                foreach (var f in files) Interlocked.Add(ref values, new Walk(f).Run()); Interlocked.Add(ref triangles, t);
            }
            catch (Exception e) { why = e.ToString(); }
            if (why != null) { Interlocked.Increment(ref bad); if (Interlocked.Increment(ref CollectionsMarshal.GetValueRefOrAddDefault(shown, why[0] == 'i' ? 0 : 1, out _)) <= 20) Console.WriteLine($"{path} {why}"); }
        });
        int missing = reference.Keys.Count(k => !seen.ContainsKey(k));
        Console.WriteLine($"{seen.Count:N0} physics files ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value:N0} {k.Key}"))}), {seen.Count - bad:N0} read as the exe reads them, {bad} not; {missing} of the reference not found");
        Console.WriteLine($"{triangles:N0} triangles; {values:N0} values reached from the first object of each Havok file");
        return bad + missing == 0 && seen.Count > 0 ? 0 : 1;
    }

    /// <summary>--physics-cases [cases]: files made up by physcases.py, for what the game's own files do not have.</summary>
    public static int Cases(string[] args)
    {
        using var r = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("PhysicsCases-1.2.1.bin.gz")), CompressionMode.Decompress)); int n = r.ReadInt32(), bad = 0;
        for (int i = 0; i < n; i++)
        {
            string kind = r.ReadString(); var data = r.ReadBytes(r.ReadInt32()); ulong want = r.ReadUInt64(); string? why;
            try { why = Hash(Encoding.UTF8.GetBytes(Text(kind, data).Text)) == want ? null : "differs"; } catch (Exception e) { why = e.ToString(); }
            if (why != null && bad++ < 10) Console.WriteLine($"case {i} {kind} {why}");
        }
        Console.WriteLine($"{n - bad} of {n} made-up physics files read as the exe reads them"); return bad == 0 && n > 0 ? 0 : 1;
    }

    /// <summary>--physics-text romfs part-of-a-path, or --physics-text file unpacked-file, or --physics-text cases number [cases]</summary>
    public static int Print(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args[1] == "file") { Console.Write(Text(Path.GetExtension(args[2]), File.ReadAllBytes(args[2])).Text); return 0; }
        if (args[1] == "cases")
        {
            using var r = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 ? args[3] : Here("PhysicsCases-1.2.1.bin.gz")), CompressionMode.Decompress)); r.ReadInt32(); byte[] d = []; string kind = "";
            for (int i = 0; i <= int.Parse(args[2]); i++) { kind = r.ReadString(); d = r.ReadBytes(r.ReadInt32()); r.ReadUInt64(); }
            Console.Write(Text(kind, d).Text); return 0;
        }
        var found = new ConcurrentDictionary<string, string>(); Each(args[1], (path, data) => { if (found.Count < 3) found[path] = Text(Path.GetExtension(path), data).Text; }, args[2]);
        foreach (var (p, t) in found) Console.Write(p + "\n" + t); return 0;
    }

    /// <summary>--physics-dump romfs file: all physics files, each once and unpacked, for physexe.py.</summary>
    public static int Dump(string[] args)
    {
        var seen = new HashSet<ulong>(); using var o = new BinaryWriter(File.Create(args[2]));
        Each(args[1], (path, data) => { ulong key = Hash(data.Span); lock (o) { if (!seen.Add(key)) return; o.Write(path); o.Write(key); o.Write(data.Length); o.Write(data.Span); } });
        Console.WriteLine($"{seen.Count:N0} files"); return 0;
    }

    static (string Text, List<HavokFile> Files, long Triangles) Text(string kind, ReadOnlyMemory<byte> data)
    {
        var b = new StringBuilder(); var files = new List<HavokFile>(); long triangles = 0;
        // of a number that is none (NaN) only that
        static string Numbers(ReadOnlySpan<float> l) { string s = ""; foreach (float x in l) s += float.IsNaN(x) ? "0000c07f" : Hex(BitConverter.GetBytes(x)); return s; }
        void Say(string s) => b.Append(s).Append('\n');
        uint U(uint at) => BitConverter.ToUInt32(data.Span[(int)at..]);
        // the objects of a Havok file in the memory of the game, and which of them something is
        string Memory(HavokFile f, uint at)
        {
            files.Add(f); uint x = at + 8;
            for (; ; ) { if (data.Span.Slice((int)x + 4, 4).SequenceEqual("DATA"u8)) break; x += System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.Span[(int)x..]) & 0x3fffffff; }
            return $"{f.Data.Length} {Hash(f.Image(Address + x + 8)):x16}";
        }
        string At(HavokValue? v) => v is { } x ? x.Offset.ToString("x") : "none";
        void Shape(ShapeFile f, uint start)
        {
            Say($"materials {Table(f.Materials)} {Table(f.HitMasks)}"); if (f.Shape == null) { Say("no shape"); return; }
            Say($"shape {At(f.Shape)} {Memory(f.Havok!, start + U(start + 0xc))}");
            var t = f.Triangles(); triangles += t.Count; var p = new float[t.Count * 9]; var tags = new int[t.Count];
            for (int i = 0; i < tags.Length; i++) { var x = t[i]; new[] { x.A.X, x.A.Y, x.A.Z, x.B.X, x.B.Y, x.B.Z, x.C.X, x.C.Y, x.C.Z }.CopyTo(p, i * 9); tags[i] = x.Tag; }
            for (int i = 0; i < p.Length; i++) p[i] = float.IsSubnormal(p[i]) ? 0 : p[i] + 0f;      // the exe moves the points by 0, which makes a -0 a 0
            Say($"triangles {Table(p)} {Table(tags)}");
        }
        void Params(uint list, List<AglObject> objects, Func<AglObject, string>? more = null)
        {
            Say($"list {list:x8} {objects.Count}");
            foreach (var o in objects) Say($"{o.NameHash:x8}{string.Concat(o.Fields.Select((f, i) => $" {f.Hash:x8}={(f.Type == AglParameterType.StringReference ? "'" + Hex(o.Values[i]) : f.Name is "base_rotate" or "aim_axis" or "up_axis" ? Numbers(MemoryMarshal.Cast<byte, float>(o.Values[i])) : Hex(o.Values[i]))}"))}{more?.Invoke(o)}");
        }
        switch (kind)
        {
            case ".bphsh": Shape(new ShapeFile(data), 0); break;
            case ".bphnm":
                var n = new NavMeshFile(data); if (n.Havok == null || n.Error != null) { Say("nothing"); break; }
                Say($"nav mesh {At(n.NavMesh)} {At(n.ClusterGraph)} {Memory(n.Havok, U(0xc))}");
                if (n.Transform is { } m) Say($"place {n.SectionUid:x} {Hex(MemoryMarshal.AsBytes(new ReadOnlySpan<Matrix34Copy>(in Unsafe.As<MSysROMSharp.Banc.Matrix34, Matrix34Copy>(ref m))))}");
                Say($"actors {Table(n.ActorHashes)}"); break;
            case ".bphcl":
                var c = new ClothFile(data); bool whole = !data.Span.StartsWith("Phive\0\x01\0"u8);
                Say(c.Container == null ? "no cloth" : $"cloth {At(c.Container)} {string.Join(' ', c.Cloths.Select(x => At(x)))} {Memory(c.Havok!, whole ? 0 : U(0xc))}");
                foreach (var (name, objects) in c.Lists) Params(Crc32.Compute(name), objects); break;
            case ".bphhb":
                var h = new HelperBoneFile(data); Params(0, [h.Counts]);
                foreach (var (name, objects) in h.Lists)
                    Params(Crc32.Compute(name), objects, name is not ("driver_bone_list" or "pose_driven_list") ? null : o => { var (q, v) = h.FrameOf(o); return " " + Numbers([q.X, q.Y, q.Z, q.W, v.X, v.Y, v.Z]); });
                break;
            case ".bphsc":
                var s = new StaticCompoundFile(data); Say($"compound {s.Name}"); Say($"groups {Table(s.Groups)}"); Say($"actors {Table(s.Actors)}"); Say($"instances {Table(s.Instances)}"); Say($"materials {Table(s.Materials)} {Table(s.HitMasks)}");
                if (s.WaterField is { } w) Say($"field {Hex(MemoryMarshal.AsBytes<Vector3>([w.Size, w.Translation]))} {w.Width} {w.Height} {Hash(w.PlaceData.Span):x16} {(w.BottomData is { } d2 ? Hash(d2.Span) : 0):x16} {(w.MaterialData is { } d3 ? Hash(d3.Span) : 0):x16}");
                uint k = data.Span[6] < 2 ? 2u : 4;
                for (int i = 0; i < s.Bodies.Count; i++) { var x = s.Bodies[i]; Say($"body {(x.IsSensor ? 1 : 0)} {x.Group} {x.Layer} {At(x.Shape)} {Memory(x.Shape.File, U(0xc + 4 * (k + 7 + (uint)i)))}"); }
                Say($"water {Table(s.WaterBoxes)} {Table(s.WaterCylinders)} {Table(s.WaterFalls)} {Table(s.WaterHashes)}");
                uint e = k + 7 + (uint)s.Bodies.Count + (s.WaterBoxes.Count > 0 ? 1u : 0) + (s.WaterCylinders.Count > 0 ? 1u : 0) + (s.WaterFalls.Count > 0 ? 1u : 0) + 1;
                foreach (var x in s.ExternalMeshes) { Say($"mesh {Table<StaticCompoundExternalMeshPlace>([x.Place])}"); if (x.Shape != null) Shape(x.Shape, U(0xc + 4 * (e < 0x60 ? e : 0))); e++; }
                Water(s);
                Say($"find {string.Join(' ', Wanted(s).Select(x => s.FindActor(x) is { } a ? a.Hash.ToString("x") : "none"))}"); break;
        }
        return (b.ToString(), files, triangles);

        // the shapes made of the water, and what phive::CreateStaticCompoundBody makes
        void Water(StaticCompoundFile s)
        {
            string N(params ReadOnlySpan<float> v) { var t = new StringBuilder(); foreach (float x in v) t.Append(float.IsNaN(x) ? "0000c07f" : Hex(MemoryMarshal.AsBytes<float>([x]))); return t.ToString(); }
            string M(Matrix34 m) => N(MemoryMarshal.Cast<Matrix34, float>(MemoryMarshal.CreateReadOnlySpan(in m, 1)));
            string Surface(StaticCompoundSurface x) => $"{x switch
            {
                StaticCompoundFlatSurface f => $"box material {f.Material:x} {f.SubMaterial:x} flow {(int)f.Flow:x} speed {N(f.Speed)} factor {N(f.SpeedFactor)}",
                StaticCompoundRoundSurface c => $"cylinder material {c.Material:x} {c.SubMaterial:x} radial {N(c.RadialSpeed)} {N(c.CenterRadialSpeed)} swirl {N(c.SwirlSpeed)} {N(c.CenterSwirlSpeed)}",
                _ => $"edge material {x.Material:x} speed {N(((StaticCompoundEdgeSurface)x).Speed)}",
            }} size {N(x.HalfX, x.HalfZ, x.Bottom, x.Top)} places {x.CountX} {x.CountZ} {Hash(MemoryMarshal.AsBytes(x.Places.Span)):x16} bottoms {(x.Bottoms.IsEmpty ? "none" : Hash(MemoryMarshal.AsBytes(x.Bottoms.Span)).ToString("x16"))}";
            string Block(StaticCompoundWaterBlock b) => $"solid {N(b.HalfSize.X)} {N(b.HalfSize.Y)} {N(b.HalfSize.Z)} radius {N(b.Radius)} material {b.Material:x} 0";
            for (int i = 0; i < s.WaterFallShapes.Count; i++)
            {
                var f = s.WaterFallShapes[i]; Say($"surface fall {i} {Block(f.Fall)}"); Say($"surface edge {i} {Surface(f.Edge)}"); Say($"surface top {i} {Surface(f.Top)}"); if (f.Lava != null) Say($"surface lava {i} {Block(f.Lava)}");
            }
            for (int i = 0; i < s.WaterBoxShapes.Count; i++) Say($"surface box {i} {Surface(s.WaterBoxShapes[i])}");
            for (int i = 0; i < s.WaterCylinderShapes.Count; i++) Say($"surface cylinder {i} {Surface(s.WaterCylinderShapes[i])}");
            foreach (var x in s.RigidBodies)
            {
                float last = x.Kind is StaticCompoundRigidBodyKind.WaterBox or StaticCompoundRigidBodyKind.WaterCylinder ? 0 : 1;
                string shape = x.Kind switch
                {
                    StaticCompoundRigidBodyKind.WaterFallTop => $"top {x.Index}", StaticCompoundRigidBodyKind.WaterFallStart => $"edge {x.Index}", StaticCompoundRigidBodyKind.WaterFall => $"fall {x.Index}",
                    StaticCompoundRigidBodyKind.WaterBox => $"box {x.Index}", StaticCompoundRigidBodyKind.WaterCylinder => $"cylinder {x.Index}", StaticCompoundRigidBodyKind.Ground => $"ground {x.Index}",
                    StaticCompoundRigidBodyKind.ExternalMesh => s.ExternalMeshes[x.Index].Shape?.Shape == null ? "none" : $"mesh {x.Index}", StaticCompoundRigidBodyKind.Dummy => $"sphere radius {N(0.1f)}",
                    _ => $"field size {N(s.WaterField!.Size.X * 0.5f, s.WaterField.Size.Z * 0.5f, s.WaterField.Size.Y * -0.5f, s.WaterField.Size.Y * 0.5f)} places {s.WaterField.Width} {s.WaterField.Height}",
                };
                Say($"made {x.Name} {(x.IsSensor ? $"sensor {x.Layer}" : $"entity {x.Layer} {(x.SubLayer is { } u ? (int)u : 77)}")} {(x.IsKeyframed ? "keyframed" : "static")} {M(x.Transform)} {shape}{(x.IsSensor ? "" : $" {(x.IsFixed ? "fixed" : "moving")} {(x.IgnoresForceField ? "ignores" : "feels")} {N(1, 1, 1, 1, last)} {(x.Kind == StaticCompoundRigidBodyKind.Ground ? "7f" : "ff")}ffffffffffffffffffffffffffffff")}");
            }
            var parts = new List<string>();
            foreach (var a in s.Actors)
            {
                if (a.IsLinked == 0 || a.FirstInstance < 0 || a.Group >= 0x40) continue;
                for (int i = a.FirstInstance; i <= a.LastInstance && i < s.Instances.Count; i++)
                {
                    var x = s.Instances[i]; int body = -1;
                    for (int j = 0; j < s.Bodies.Count && body < 0; j++) if (s.Bodies[j] is var y && y.IsSensor == (x.IsSensor != 0) && y.Layer == x.Layer && (y.Group < 0x40 ? y.Group : 0) == a.Group) body = j;
                    if (body >= 0) parts.Add($"{body}:{x.ShapeInstance}{(s.IsOnAtStart(i) ? '+' : '-')}");
                }
            }
            if (parts.Count > 0) Say($"switch {string.Join(' ', parts)}");
            for (int g = 0; g < s.GroupWater.Count; g++) foreach (var x in s.GroupWater[g]) Say($"link {g} {x.Hash:x} {(x.Body < 0 ? "none" : s.RigidBodies[x.Body].Name)} 1 {M(x.Transform)}");
        }

        static IEnumerable<ulong> Wanted(StaticCompoundFile s) => s.Actors.Take(20).SelectMany(a => new[] { a.Hash, a.Hash + 1 }).Append(0ul);
    }
    [InlineArray(12)] struct Matrix34Copy { float _0; }

    /// <summary>Goes over all that is reached from the first object of a file: every link has to lead to an object of the right type, every text and number has to be readable.</summary>
    sealed class Walk(HavokFile file)
    {
        readonly HashSet<(int, HavokType)> _seen = []; readonly Stack<HavokValue> _todo = []; long _count;
        static readonly ConcurrentDictionary<HavokType, bool> Plain = [];
        static bool IsPlain(HavokType t) => Plain.TryGetValue(t, out bool p) ? p : Plain[t] = t.Kind switch
        {
            HavokKind.Pointer or HavokKind.String => false, HavokKind.Array => t.FixedCount != 0 && IsPlain(t.SubType!), HavokKind.Record => t.Members.All(m => !m.IsSerialized || IsPlain(m.Type)), _ => true,
        };

        public long Run() { if (file.Root is { } r) _todo.Push(r); while (_todo.TryPop(out var v)) Visit(v); return _count; }

        void Visit(HavokValue v)
        {
            _count++;
            switch (v.Type.Kind)
            {
                case HavokKind.Record: foreach (var m in v.Type.Members) if (m.IsSerialized) Visit(v[m.Name]); break;
                case HavokKind.Array:
                    if (v.Type.Link == HavokLink.None && v.Type.FixedCount == 0) break;
                    int n = v.Count; if (n == 0) break; _ = v[n - 1].Bytes;
                    if (IsPlain(v.Type.SubType!)) { Visit(v[0]); if (n > 1) Visit(v[n - 1]); _count += n - Math.Min(n, 2); } else foreach (var x in v.Elements) Visit(x);
                    break;
                case HavokKind.Pointer: if (v.Type.Link is HavokLink.Pointer or HavokLink.RelativePointer && v.Target is { } t && _seen.Add((t.Offset, t.Type))) _todo.Push(t); break;
                case HavokKind.String: if (v.Type.Link == HavokLink.Text) _ = v.ToText(); break;
                case HavokKind.Bool: _ = v.ToBoolean(); break;
                case HavokKind.Int: _ = v.ToInt64(); break;
                case HavokKind.Float: _ = v.ToDouble(); break;
            }
        }
    }
}
