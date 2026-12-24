using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Byml;
using MSysROMSharp.Effects;
using MSysROMSharp.FileSystem;

/// <summary>Compares the particle effects with what the exe makes of them (tools/EffectFiles/effectexe.py).</summary>
static class EffectCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static readonly float[] Times = [0f, .13f, .47f, .81f, 1f];
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hx(ReadOnlySpan<byte> b) => Convert.ToHexStringLower(SHA256.HashData(b).AsSpan(0, 8));
    static string F(float f) => (float.IsNaN(f) ? 0x7fc00000 : BitConverter.SingleToUInt32Bits(f)).ToString("x8");

    /// <summary>--effects romfs [a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("EffectReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, sets = 0, emitters = 0, models = 0, shaders = 0, noShader = 0, noTexture = 0; const string end = ".Nin_NX_NVN.esetb.byml"; var names = Directory.GetFiles(Path.Combine(args[1], "Effect"), "*.esetb.byml*").Select(f => Path.GetFileName(f).Split(".Nin_NX")[0]).Distinct().ToList();
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        Parallel.ForEach(names.Where(n => only == null || n == only), Threads, n =>
        {
            try
            {
                var file = sys.LoadEffectFile("Effect/" + n + end); string text = string.Join('\n', Lines(file)); if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(text); return; }
                if (!reference.TryGetValue(Key(n), out ulong want)) Say($"{n} is not in the reference"); else if (Key(text) != want) Say($"{n} differs");
                var all = file.Particles.EmitterSets.SelectMany(s => s.AllEmitters).ToList(); Interlocked.Add(ref sets, file.Particles.EmitterSets.Count); Interlocked.Add(ref emitters, all.Count); Interlocked.Add(ref models, file.Particles.Models.Count);
                if (!file.EmitterSetNames.SequenceEqual(file.Particles.EmitterSets.Select(s => s.Name))) Say($"{n}: the names of its effects are not those of the list");
                foreach (var e in all)
                {
                    foreach (var s in e.Shaders) if (s is { } x) if (file.Particles.Shaders.Find(x, sys.ResidentEffects.Particles.Shaders) == null) Interlocked.Increment(ref noShader); else Interlocked.Increment(ref shaders);
                    foreach (var s in e.ComputeShaders) if (s is { } x) if (file.Particles.ComputeShaders.Find(x, sys.ResidentEffects.Particles.ComputeShaders) == null) Interlocked.Increment(ref noShader); else Interlocked.Increment(ref shaders);
                    foreach (var t in e.Textures) if (t.Id is { } id && file.GetTextureName(id) == null) Interlocked.Increment(ref noTexture);
                }
            }
            catch (Exception e) { Say($"{n} {e}"); }
        });
        if (only != null) return 0; if (names.Count != reference.Count) Say($"the reference has {reference.Count}");
        var list = sys.EffectFiles; foreach (string n in list.FileNames.Concat(list.ResidentFileNames)) if (!sys.Exists(EffectFileList.GetFilePath(n))) Say($"{n} of the list is missing");
        foreach (string n in list.Names) if (!sys.Exists(list.GetPath(n)!)) Say($"{n} of the list has no file");
        Console.WriteLine($"{names.Count - bad}/{names.Count} as in the exe: {sets} effects, {emitters} emitters, {models} models, {shaders} shaders found and {noShader} not, {noTexture} textures without a name"); return bad == 0 ? 0 : 1;
    }

    /// <summary>--blur romfs: the ways of the weapons (tools/EffectFiles/blurexe.py).</summary>
    public static int Blur(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("BlurReference-1.2.1.bin")); for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, arcs = 0, poses = 0; var names = Directory.GetFiles(Path.Combine(args[1], "Effect/Blur"), "*.wbr*").Select(f => Path.GetFileName(f).Split('.')[0]).Distinct().ToList();
        Parallel.ForEach(names, Threads, n =>
        {
            var file = sys.LoadSwordBlur($"Effect/Blur/{n}.wbr"); Interlocked.Add(ref arcs, file.Arcs.Count); Interlocked.Add(ref poses, file.Arcs.Sum(a => a.Poses.Count));
            string text = string.Join('\n', file.Arcs.Select(a =>
            {
                float f = a.FirstFrame, l = a.LastFrame; string found = string.Join(' ', new[] { 0f, (float)(a.FirstFrame - 1.01), f - 1, f, l + 1, (float)(a.LastFrame + 1.01), (f + l) / 2, 1e9f, float.NaN }.Select(t => file.Find(a.AnimationName, t) is { } x ? file.Arcs.ToList().IndexOf(x) : -1));
                return $"{a.AnimationName} {a.FirstFrame} {a.LastFrame} {a.Poses.Count} {Hx(MemoryMarshal.AsBytes<SwordBlurPose>(a.Poses.ToArray()))} {found}";
            }));
            if (!reference.TryGetValue(Key(n), out ulong want) || Key(text) != want) if (Interlocked.Increment(ref bad) <= 5) Console.WriteLine($"{n} differs\n{text[..Math.Min(300, text.Length)]}");
        });
        Console.WriteLine($"{names.Count - bad}/{names.Count} blur files as in the exe: {arcs} arcs, {poses} poses"); return bad == 0 && names.Count == reference.Count ? 0 : 1;
    }

    /// <summary>--effect-cases romfs: made-up and broken files (tools/EffectFiles/effectcases.py). [the name of a case] prints its text, that of the exe first.</summary>
    public static int Cases(string[] args)
    {
        string? only = args.Length > 2 && args[2] != "" ? args[2] : null; using var z = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 ? args[3] : Here("EffectCases-1.2.1.bin.gz")), CompressionMode.Decompress));
        byte[] Part() => z.ReadBytes(z.ReadInt32()); string Word() => Encoding.UTF8.GetString(Part()); int count = z.ReadInt32(), bad = 0, strict = 0, lenient = 0; var kinds = new ConcurrentDictionary<string, int>();
        var files = Enumerable.Range(0, count).Select(_ => Part()).ToArray(); count = z.ReadInt32();
        // a case: a file and what is changed in it
        var cases = Enumerable.Range(0, count).Select(_ => (Name: Word(), File: z.ReadInt32(), Changes: Enumerable.Range(0, z.ReadInt32()).Select(_ => (At: z.ReadInt32(), Data: Part())).ToArray(), Want: Word())).ToList();
        Parallel.ForEach(cases.Where(c => only == null || c.Name == only), Threads, c =>
        {
            var data = files[c.File].ToArray(); foreach (var (at, d) in c.Changes) d.CopyTo(data, at);
            string why = "", here; try { here = string.Join('\n', Lines(new EffectFile(new ByamlDocument(data)))); } catch (ResourceLoadException e) { why = e.Message; here = "refused"; } catch (Exception e) { here = e.ToString(); }
            if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(c.Want + "\n==== here\n" + here + "\n" + why); return; }
            bool broken = c.Name.StartsWith("broken"); kinds.AddOrUpdate((broken ? "broken" : "made up") + (c.Want is "refused" or "stops" ? " " + c.Want : ""), 1, (_, n) => n + 1); if (here == c.Want || here == "refused" && c.Want == "stops") return;
            if (broken && here == "refused") { Interlocked.Increment(ref strict); if (args.Length > 4) Console.WriteLine($"{c.Name} strict: {why}"); return; } if (broken && c.Want == "stops") { Interlocked.Increment(ref lenient); return; }
            if (Interlocked.Increment(ref bad) > 12) return; string[] a1 = c.Want.Split('\n'), b1 = here.Split('\n'); int k = 0; while (k < a1.Length && k < b1.Length && a1[k] == b1[k]) k++;
            string Cut(string[] l) => k >= l.Length ? "nothing" : l[k].Length > 700 ? l[k][..700] : l[k]; Console.WriteLine($"{c.Name} differs in line {k} {why}\n  the exe: {Cut(a1)}\n  here:    {Cut(b1)}");
        });
        if (only != null) return 0;
        Console.WriteLine($"{count} cases ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}): {count - bad - strict - lenient} as in the exe, {strict} refused here that the exe goes on with, {lenient} that only stop the exe, {bad} differ"); return bad == 0 ? 0 : 1;
    }

    static string At(EmitterKeys k, IEnumerable<float> times) => string.Join(" / ", times.Select(t => Value(k.At(t, out bool e), e)));
    // where the game sets nothing, the exe's side has 1, 2, 3
    static string Value(Vector3? v, bool ended) => (v is { } x ? $"{F(x.X)} {F(x.Y)} {F(x.Z)}" : "00000001 00000002 00000003") + (ended ? " 1" : " 0");

    static List<string> Lines(EffectFile file)
    {
        var o = new List<string>(); var p = file.Particles; var ids = new SortedSet<ulong> { 0, 1 };
        foreach (var s in p.EmitterSets)
        {
            o.Add($"set {s.Name} endless {(s.IsEndless ? 1 : 0)} fade {(s.NeedsFade ? 1 : 0)} children {(s.HasChildren ? 1 : 0)} emitters {s.AllEmitters.Count} path {s.Path ?? "-"}"); int k = 0;
            foreach (var e in s.AllEmitters) { Lines(e, k++, e.Parent == null ? s.Emitters.ToList().IndexOf(e) : e.Parent.Children.ToList().IndexOf(e), o); foreach (var t in e.Textures) ids.Add(t.Id ?? ulong.MaxValue); }
        }
        foreach (var s in p.Primitives) o.Add("shape " + Shape(s));
        foreach (var s in p.TrimmingPrimitives) o.Add("trimming " + Shape(s));
        foreach (var m in p.Models) o.Add($"model {m.Id:x} {m.Model.Name} {m.Texture0} {m.Texture1}");
        o.Add("shaders " + string.Join(' ', new[] { p.Shaders.File, p.ComputeShaders.File }.Where(f => !f.IsEmpty).Select(f => { int n = MemoryMarshal.Read<int>(f.Span[0x1c..]); return $"{n}:{Hx(f.Span[..n])}"; })));
        foreach (var l in new[] { p.Shaders.OwnKeys, p.Shaders.SharedKeys, p.ComputeShaders.OwnKeys, p.ComputeShaders.SharedKeys }) o.Add("list " + (l == null ? "none" : $"{l.Keys.Count} of {l.KeySize}: {Hx(l.Keys.SelectMany(k => k.ToArray()).ToArray())}"));
        foreach (ulong i in ids) o.Add($"texture {i:x} {file.GetTextureName(i) ?? "-"}");
        return o;
    }
    static string Shape(ParticlePrimitive s)
    {
        var parts = new[] { s.Positions, s.Normals, s.Tangents, s.Colors, s.TextureCoordinates }; int stride = 0; var offsets = new int[5]; for (int i = 0; i < 5; i++) if (parts[i] != null) { offsets[i] = stride; stride += 16; }
        var v = Enumerable.Range(0, s.VertexCount).SelectMany(i => parts.Where(a => a != null).Select(a => a![i])).ToArray();
        return $"{s.Id:x} {s.VertexCount} vertices {Hx(MemoryMarshal.AsBytes<Vector4>(v))} {s.Indices.Count} indices {Hx(MemoryMarshal.AsBytes<uint>(s.Indices.ToArray()))} offsets {stride:x} {string.Join(' ', offsets.Select(x => x.ToString("x")))}";
    }
    static void Lines(Emitter e, int k, int number, List<string> o)
    {
        o.Add($"emitter {k} {e.Name} child {(e.Parent != null ? 1 : 0)} number {number} children {e.Children.Count} life {e.MaxParticleLife} rate {F(e.MaxEmissionRate)} data {Hx(e.RawData.Span[..0x1080])} shape {e.EmissionPrimitive?.Id.ToString("x") ?? "-"} trimming {e.TrimmingPrimitive?.Id.ToString("x") ?? "-"}");
        int[] sizes = [0, 0x1c, 0x28, 0x60, 0x4c]; o.Add("plugin " + (e.Plugin is { } g ? $"{(int)g.Kind} {Hx(g.RawData.Span[..sizes[(int)g.Kind]])}" : "none")); int start = o.Count;
        void Field<T>(string name, int size, params Func<T, EmitterFieldValue>[] values) where T : EmitterField
        {
            if (e.Fields.OfType<T>().FirstOrDefault(f => f is not CustomField c || c.IsWind == (name == "FGWD")) is not { } f) return;
            o.Add($"{name} {Hx(f.RawData.Span[..size])}"); foreach (var v in values) o.Add(" of life " + At(v(f).Keys, Times));
        }
        Field<NoiseField>("FRND", 0xd4, f => f.Power); Field<RandomField>("FRN1", 0xa8, f => f.Power); Field<MagnetField>("FMAG", 0xb4, f => f.Power); Field<SpinField>("FSPN", 0x13c, f => f.Rotation, f => f.Outward); Field<CollisionField>("FCOL", 0x14);
        Field<ConvergenceField>("FCOV", 0xac, f => f.Ratio); Field<PositionField>("FPAD", 0xa8, f => f.Way); Field<CurlNoiseField>("FCLN", 0x24); Field<CustomField>("FGWD", 0); Field<CustomField>("FCSF", 0x44);
        if (o.Count == start) o.Add("no fields");
        foreach (var a in e.Animations)
        {
            var n = a.Keys.Keys; double last = n.Count > 0 ? n[^1].Time : 0;
            o.Add($"curve {(int)a.Kind} {Hx(a.RawData.Span)} " + string.Join(" / ", new[] { 0, last * .3, last * .61, last, last * 1.7 }.Select(t => Value(a.At((float)t, out bool end), end))));
        }
        ParticleTable[] tables = [e.Color0Table, e.Alpha0Table, e.Color1Table, e.Alpha1Table, e.ScaleTable, .. e.ShaderTables];
        for (int i = 0; i < 10; i++) if (tables[i].Count is > 1 and <= 8) o.Add($"table {i} {At(tables[i].Keys, Times)}");
    }
}
