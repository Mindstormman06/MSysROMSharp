using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Models;
using MSysROMSharp.Shaders;

/// <summary>Compares the shader files with what the exe makes of them (tools/ShaderFiles/shaderexe.py).</summary>
static class ShaderCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hx(ReadOnlySpan<byte> b) => Convert.ToHexStringLower(SHA256.HashData(b).AsSpan(0, 8));
    static string Hx(IEnumerable<string> lines) => Hx(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
    static string Hex(ReadOnlySpan<uint> key) => Convert.ToHexStringLower(MemoryMarshal.AsBytes(key));
    const int Part = 2048;
    static readonly ShaderStage[] Stages = Enum.GetValues<ShaderStage>(); static readonly ShaderInterface[] Kinds = Enum.GetValues<ShaderInterface>();

    /// <summary>--shaders romfs [a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 && args[2] != "" ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(args.Length > 3 ? args[3] : Here("ShaderReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, done = 0, programs = 0; var work = new List<(string Name, Func<List<string>> Text)>(); string Short(string f) => Path.GetFileName(f).Split('.')[0];
        foreach (string f in Directory.GetFiles(Path.Combine(args[1], "Shader"), "*.bfsha.zs")) work.Add((Short(f), () => { var a = sys.LoadShaders(Short(f)); Interlocked.Add(ref programs, a.Models.Sum(m => m.ProgramCount)); return Lines(a); }));
        foreach (string p in new[] { ApplicationPackage.FilePath, AglShaderArchive.EnginePath, AglShaderArchive.ModelScenePath, AglShaderArchive.TerrainPath })
            foreach (string n in sys.OpenArchive(p).Entries.Where(e => e.Name!.EndsWith(".sharcb")).Select(e => e.Name!)) work.Add(($"{Short(p)}/{n}", () => { var a = sys.LoadEngineShaders(p, n); Interlocked.Add(ref programs, a.Programs.Sum(x => x.VariationCount)); return Lines(a); }));
        foreach (string f in Directory.GetFiles(Path.Combine(args[1], "UI/LayoutArchive"), "*.blarc.zs"))
            if (sys.LoadLayoutArchive(Short(f)).Shaders is { } s) { work.Add((Short(f) + "/shaders", () => Lines(s.Programs))); work.Add((Short(f) + "/table", () => Lines(s.Table))); }
        const string end = ".Nin_NX_NVN.esetb.byml";
        foreach (string n in Directory.GetFiles(Path.Combine(args[1], "Effect"), "*.esetb.byml.zs").Select(f => Path.GetFileName(f)[..^(end.Length + 3)])) if (only == null || only.StartsWith(n + "/"))
        {
            var p = sys.LoadEffectFile("Effect/" + n + end).Particles; int k = 0; foreach (var s in new[] { p.Shaders, p.ComputeShaders }) if (!s.File.IsEmpty) work.Add(($"{n}/{k++}", () => { Interlocked.Add(ref programs, s.Programs!.Count); return Lines(s.Programs!); }));
        }
        Parallel.ForEach(work.Where(w => only == null || w.Name == only), Threads, w =>
        {
            try
            {
                string text = string.Join('\n', w.Text()); if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(text); return; }
                Interlocked.Increment(ref done); if (!reference.TryGetValue(Key(w.Name), out ulong want) || Key(text) != want) if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{w.Name} differs");
            }
            catch (Exception e) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{w.Name} {e}"); }
        });
        if (only != null) return 0; if (done != reference.Count) { bad++; Console.WriteLine($"the reference has {reference.Count} files"); }
        // the package has what its list says, and nothing else of this kind
        var pack = sys.LoadApplicationPackage(); foreach (string n in pack.ShaderFileNames) if (pack.GetShaders(Short(n)) == null) { bad++; Console.WriteLine($"{n} of the package is missing"); }
        if (pack.ShaderFileNames.Count() != pack.Archive.Entries.Count(e => e.Name!.EndsWith(".sharcb"))) { bad++; Console.WriteLine("the package has shaders that are not in its list"); }
        Console.WriteLine($"{done - Math.Min(bad, done)}/{done} shader files as in the exe: {programs} programs"); return bad == 0 ? 0 : 1;
    }

    /// <summary>--materials romfs [a file, to print the text]: the shader of each material of all models (tools/ShaderFiles/materialexe.py)</summary>
    public static int Materials(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 && args[2] != "" ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(args.Length > 3 ? args[3] : Here("MaterialReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var shaders = Directory.GetFiles(Path.Combine(args[1], "Shader"), "*.bfsha.zs").Select(f => Path.GetFileName(f).Split('.')[0]).ToDictionary(n => n, n => new Lazy<ShaderArchive>(() => sys.LoadShaders(n))); int bad = 0, done = 0, all = 0, without = 0;
        var files = Directory.GetFiles(args[1], "*.bfres*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(args[1], f).Replace('\\', '/')).Select(f => f.EndsWith(".mc") ? f[..^3] : f.EndsWith(".zs") ? f[..^3] : f).Where(f => !f.Contains("ExternalBinaryString"));
        Parallel.ForEach(files.Where(f => only == null || f == only), Threads, f =>
        {
            try
            {
                var o = new List<string>(); foreach (var x in sys.LoadModel(f).Models.SelectMany(x => x.Materials)) { o.Add(Text(x, shaders, out bool found)); Interlocked.Increment(ref all); if (!found) Interlocked.Increment(ref without); }
                string text = string.Join('\n', o); if (only != null) { Console.WriteLine(text); return; } Interlocked.Increment(ref done);
                if (!reference.TryGetValue(Key(f), out ulong want) || Key(text) != want) if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{f} differs");
            }
            catch (Exception e) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{f} {e}"); }
        });
        if (only != null) return 0; if (done != reference.Count) { bad++; Console.WriteLine($"the reference has {reference.Count} files, here are {done}"); }
        Console.WriteLine($"{done - Math.Min(bad, done)}/{done} models get the shaders that the exe takes: {all} materials, {without} without a program"); return bad == 0 ? 0 : 1;
    }
    static string Text(Material m, Dictionary<string, Lazy<ShaderArchive>> shaders, out bool found)
    {
        var s = m.RenderState; int B(bool x) => x ? 1 : 0; string F(float x) => BitConverter.SingleToUInt32Bits(x).ToString("x8"); string mix = string.Concat(new[] { (int)s.ColorSource, (int)s.AlphaSource, (int)s.ColorDestination, (int)s.AlphaDestination, (int)s.ColorOperation, (int)s.AlphaOperation }.Select(x => x.ToString("x2")));
        string t = $"{m.Name} mode {(int)s.Mode} faces {(int)s.DisplayFaces} hint {(int)s.PriorityHint} priority {s.Priority} pass {(int)s.Pass} kind {(int)s.Kind} flags {(int)s.Flags:x} depth {B(s.TestsDepth)} {B(s.WritesDepth)} {(int)s.DepthFunction} alpha {B(s.TestsAlpha)} {(int)s.AlphaFunction} {F(s.AlphaReference)}"
            + $" blend {B(s.IsBlended)} {mix} {Convert.ToHexStringLower(MemoryMarshal.AsBytes(new Span<System.Numerics.Vector4>([s.ConstantColor])))} shader {m.ShaderArchive}/{m.ShadingModel}"; found = false;
        if (!shaders.TryGetValue(m.ShaderArchive, out var a) || a.Value.Find(m) is not { } g) return t;
        var x = new ShaderSelection(g, m); var (first, end) = g.FindRange(x.StaticKey); found = end > first; if (x.FindPrograms().Count() != end - first) throw new Exception("FindPrograms");
        return t + $" {Hex(x.StaticKey)} {first} {end}";
    }

    /// <summary>--shader-cases romfs [a name, to print both sides] [another file of cases] [1: print what is refused too]</summary>
    public static int Cases(string[] args)
    {
        string? only = args.Length > 2 && args[2] != "" ? args[2] : null; using var z = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 && args[3] != "" ? args[3] : Here("ShaderCases-1.2.1.bin.gz")), CompressionMode.Decompress));
        byte[] Part() => z.ReadBytes(z.ReadInt32()); string Word() => Encoding.UTF8.GetString(Part()); int count = z.ReadInt32(), bad = 0, strict = 0, lenient = 0; var kinds = new ConcurrentDictionary<string, int>();
        var files = Enumerable.Range(0, count).Select(_ => Part()).ToArray(); count = z.ReadInt32();
        var cases = Enumerable.Range(0, count).Select(_ => (Name: Word(), File: z.ReadInt32(), Changes: Enumerable.Range(0, z.ReadInt32()).Select(_ => (At: z.ReadInt32(), Data: Part())).ToArray(), Want: Word())).ToList();
        Parallel.ForEach(cases.Where(c => only == null || c.Name == only), Threads, c =>
        {
            var data = files[c.File].ToArray(); foreach (var (at, d) in c.Changes) d.CopyTo(data, at);
            string why = "", here; try { here = string.Join('\n', Encoding.Latin1.GetString(files[c.File], 0, 4) switch { "FSHA" => Lines(new ShaderArchive(data)), "BNSH" => Lines(new ShaderFile(data)), "BAHS" => Lines(new AglShaderArchive(data)), _ => Lines(new ShaderVariationTable(data)) }); }
            catch (Exception e) when (e is ResourceLoadException || e is AggregateException { InnerException: ResourceLoadException }) { why = (e.InnerException ?? e).Message; here = "refused"; } catch (Exception e) { here = e.ToString(); }
            if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(c.Want + "\n==== here\n" + here + "\n" + why); return; }
            bool broken = c.Name.StartsWith("broken"); kinds.AddOrUpdate((broken ? "broken" : "made up") + (c.Want == "stops" ? " stops" : ""), 1, (_, n) => n + 1); if (here == c.Want || here == "refused" && c.Want == "stops" || c.Want.StartsWith('#') && c.Want == "#" + Key(here).ToString("x16")) return;
            if (broken && here == "refused") { Interlocked.Increment(ref strict); if (args.Length > 4) Console.WriteLine($"{c.Name} strict: {why}"); return; } if (broken && c.Want == "stops") { Interlocked.Increment(ref lenient); return; }
            if (Interlocked.Increment(ref bad) > 12) return; string[] a1 = c.Want.Split('\n'), b1 = here.Split('\n'); int k = 0; while (k < a1.Length && k < b1.Length && a1[k] == b1[k]) k++;
            string Cut(string[] l) => k >= l.Length ? "nothing" : l[k].Length > 500 ? l[k][..500] : l[k]; Console.WriteLine($"{c.Name} differs in line {k} {why}\n  the exe: {Cut(a1)}\n  here:    {Cut(b1)}");
        });
        if (only != null) return 0;
        Console.WriteLine($"{count} cases ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}): {count - bad - strict - lenient} as in the exe, {strict} refused here that the exe goes on with, {lenient} that only stop the exe, {bad} differ"); return bad == 0 ? 0 : 1;
    }

    static List<string> Lines(ShaderFile f) => [$"shaders {f.Count} for {f.TargetApiType}", .. Enumerable.Range(0, f.Count).Select(i => $"program {i} {Text(f, i, true)}")];
    static string Text(ShaderFile f, int index, bool slots)
    {
        if (f.Get(index, ShaderCodeType.Binary) is not { } p) return "none"; var o = new List<string> { $"separable {(p.IsSeparable ? 1 : 0)}" };
        foreach (var s in p.Stages) { var c = p[s]!; o.Add($"{(int)s}: {c.Code.Length} {Hx(c.Code.Span)} {c.Control.Length} {Hx(c.Control.Span)} {c.ScratchMemorySize} {c.ScratchMemorySizePerWarp}"); }
        if (slots) foreach (var s in Stages)
        {
            foreach (var k in Kinds) foreach (var (n, _) in p.GetSlots(s, k)) o.Add($"{(int)s} {(int)k} {n} {p.GetSlot(s, k, n)}");
            o.Add(p.GetSlot(s, (ShaderInterface)(int)s, "uNothing").ToString());
        }
        return string.Join(", ", o);
    }
    static List<string> Lines(ShaderVariationTable t)
    {
        var o = new List<string> { $"table {t.Entries.Count}" };
        foreach (var (k, v) in t.Entries) { uint[] other = v.Length == 0 ? [] : [.. v[..^1], v[^1] + 77]; o.Add($"{k:x} {string.Join(' ', v.Select(x => x.ToString("x")))}: {t.Find(k, v)} {t.Find(k + 1, v)} {t.Find(k, other)}"); }
        return o;
    }
    static List<string> Lines(AglShaderArchive a)
    {
        var o = new List<string> { $"archive {a.Name} shaders {a.Shaders.Count}" }; int i = 0;
        foreach (var s in a.Shaders)
        {
            var kinds = new (string, IReadOnlyList<AglShaderSymbol>, Func<string, int>)[] { ("block", s.UniformBlocks, n => s.Find(ShaderInterface.ConstantBuffer, n)), ("storage", s.StorageBlocks, n => s.Find(ShaderInterface.UnorderedAccessBuffer, n)), ("attribute", s.Attributes, n => s.Find(ShaderInterface.Input, n)),
                ("uniform", s.Uniforms, s.FindUniform), ("sampler", s.Samplers, n => s.Find(ShaderInterface.Sampler, n)), ("image", s.Images, n => s.Find(ShaderInterface.Image, n)) };
            bool all = i % 8 == 0 || a.Shaders.Count < 300; int stage = s.Stage switch { ShaderStage.Vertex => 0, ShaderStage.Pixel => 1, ShaderStage.Geometry => 2, _ => 3 };
            o.Add($"shader {i++} stage {stage} code {a.CodeLength - s.Code.Length:x} control {Hx(s.Control.Span)}: " + string.Join(' ', kinds.Select(k => $"{k.Item1} [{string.Join(',', k.Item2.Select(x => $"{x.Name}:{x.Location}" + (k.Item1 is "block" or "storage" ? $":{x.Size}" : "")))}] {(all ? string.Join(' ', k.Item2.Select(x => x.Name).Append("uNothing").Select(k.Item3)) : "")}")));
        }
        var place = a.Shaders.Select((s, k) => (s, k)).ToDictionary(x => x.s, x => x.k); o.Add($"programs {a.Programs.Count}");
        foreach (var p in a.Programs)
        {
            o.Add($"program {p.Name} variations {p.VariationCount} found {a.Programs.ToList().IndexOf(a.Find(p.Name)!)}");
            var l = Enumerable.Range(0, p.VariationCount).Select(v =>
            {
                // one define of the game has the same value twice, so the first variation with these values is the answer
                var values = p.GetValues(v); int found = p.GetVariation(values.ToDictionary()); if (found > v || !p.GetValues(found).SequenceEqual(values)) throw new Exception($"{p.Name} {v}: the variation is not found again");
                return string.Join(' ', values.Select(x => $"{x.Key}={x.Value}")) + " " + string.Join(' ', new[] { ShaderStage.Vertex, ShaderStage.Pixel, ShaderStage.Geometry, ShaderStage.Compute }.Select(s => p.GetShader(v, s) is { } x ? place[x].ToString() : "-"))
                    + (v >= 8 ? "" : string.Concat(new[] { ShaderStage.Vertex, ShaderStage.Pixel, ShaderStage.Geometry, ShaderStage.Compute }.SelectMany(s => p.GetShader(v, s)?.Uniforms.Select(u => u.Name) ?? []).Distinct().Order(StringComparer.Ordinal).Append("uNothing").Select(n => " " + p.FindUniform(v, n))));
            }).ToList();
            o.Add("values " + (l.Count < 30 ? string.Join(" | ", l) : Hx(l)));
        }
        return o;
    }
    static List<string> Lines(ShaderArchive a)
    {
        var o = new List<string> { $"archive {a.Name} path {a.Path} models {a.Models.Count}" };
        foreach (string n in a.Models.Select(m => m.Name).Append("nothing").Append("")) foreach (string t in new[] { n, n.Length > 0 ? n[..^1] : "", n + "x" }) o.Add($"find {t} {(a.Find(t) is { } m ? a.Models.ToList().IndexOf(m) : -1)}");
        foreach (var m in a.Models) { Lines(m, o); int from = o.Count; int parts = (m.ProgramCount + Part - 1) / Part; var l = new string[parts]; Parallel.For(0, parts, Threads, i => l[i] = Programs(m, i * Part)); o.AddRange(l); }
        return o;
    }
    static void Lines(ShadingModel m, List<string> o)
    {
        ShaderStage[] order = [ShaderStage.Vertex, ShaderStage.Geometry, ShaderStage.Pixel, ShaderStage.Compute, ShaderStage.Hull, ShaderStage.Domain];
        o.Add($"model {m.Name} default {m.DefaultProgram} programs {m.ProgramCount} words {m.StaticWords} {m.DynamicWords} stages {m.StageCount} places {string.Join(' ', order.Select(m.StagePlace))}");
        foreach (var (kind, list) in new[] { ("static", m.StaticOptions), ("dynamic", m.DynamicOptions) }) foreach (var x in list)
            o.Add($"{kind} {x.Name} [{string.Join(',', x.Choices)}] values {(x.ChoiceValues.Count > 0 ? string.Join(' ', x.ChoiceValues) : "-")} default {x.DefaultChoice} block {x.BlockOffset} branch {(x.IsBranch ? 1 : 0)} word {x.Word} shift {x.Shift} mask {x.Mask:x}");
        o.Add("attributes " + string.Join(' ', m.Attributes.Select(x => $"{x.Name}:{x.Location}"))); string[] kinds = ["samplers", "images", "uniform blocks", "storage blocks"]; string Symbols(int k, int i) => string.Join('/', Enumerable.Range(0, m.StageCount).Select(s => m.Symbol(k, i, s) is { Length: > 0 } n ? n : "-"));
        for (int k = 0; k < 4; k++) o.Add($"{kinds[k]} {string.Join(' ', m.Resources[k].Select((n, i) => $"{n}={Symbols(k, i)}"))}");
        foreach (var x in m.UniformBlocks.Concat(m.StorageBlocks)) o.Add($"block {x.Name} type {(int)x.Type} size {x.Size} [{string.Join(',', x.Uniforms.Select(u => $"{u.Name}:{u.Offset}"))}] {(x.Defaults.IsEmpty ? "-" : Hx(x.Defaults.Span))}");
        o.Add("keys " + Hx(MemoryMarshal.AsBytes(m.Keys.AsSpan()))); var d = new ShaderSelection(m); o.Add($"defaults {Hex(d.StaticKey)} {Hex(d.DynamicKey)}"); var statics = m.StaticOptions; var dynamics = m.DynamicOptions;
        for (int t = 0; t < (m.ProgramCount > 0 ? 300 : 0); t++)
        {
            var s = t % 5 == 0 ? new ShaderSelection(m) : new ShaderSelection(m, t * 7919 % m.ProgramCount);
            for (int j = 0; j < t % 7; j++)
            {
                if (j == 3) { s.SetStatic("o_nothing", "1"); continue; } if (statics.Count == 0) break;
                var x = statics[(t * 31 + j * 17) % statics.Count]; int n = x.Choices.Count, c = n > 0 ? (t + 3 * j) % (n + (t % 3 == 0 ? 1 : 0)) : 0; s.SetStatic(x.Name, c < n ? x.Choices[c] : "nope");
            }
            for (int j = 0; j < t % 3; j++) { int k = (t + j) % dynamics.Count; s.SetDynamic(k, (t * 5 + j) % dynamics[k].Choices.Count); }
            var (first, end) = m.FindRange(s.StaticKey); int index = m.FindIndex((first, end), s.DynamicKey); if ((s.FindProgram()?.Index ?? -1) != index) throw new Exception("FindProgram");
            o.Add($"pick {t} {Hex(s.StaticKey)} {Hx(MemoryMarshal.AsBytes(s.StaticBranches))} {first} {end} {Hex(s.DynamicKey)} {index}");
        }
    }
    static string Programs(ShadingModel m, int first)
    {
        int n = m.ProgramCount, end = Math.Min(n, first + Part), every = n > Part ? 16 : 1, words = m.StaticWords + m.DynamicWords; List<string> rows = [], plain = [], made = [], code = [];
        for (int i = first; i < end; i++)
        {
            var row = m.Keys.AsSpan(i * words, words); var range = m.FindRange(row[..m.StaticWords]); rows.Add($"{range.First} {range.End} {m.FindIndex(range, row[m.StaticWords..])}");
            var p = m.GetProgram(i); int v = m.Shaders.IndexOfProgram(p.Program); plain.Add($"{v} {p.UsedAttributes} {string.Join(' ', p.Slots.Select(s => s.Length > 0 ? string.Join(',', s) : "-"))}"); if (i % every == 0) made.Add(string.Join(' ', p.FindSlots().Select(s => s.Length > 0 ? string.Join(',', s) : "-")));
        }
        for (int i = first; i < (n > Part ? Math.Min(m.Shaders.Count, first + Part) : m.Shaders.Count); i++) code.Add(Text(m.Shaders, i, i % every == 0));
        return $"programs {rows.Count} of {n} from {first}: rows {Hx(rows)}, places {Hx(plain)}, by name {Hx(made)}, code {Hx(code)}";
    }
}
