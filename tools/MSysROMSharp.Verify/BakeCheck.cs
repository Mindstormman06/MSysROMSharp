using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Archive;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;
using MSysROMSharp.Models;

/// <summary>Compares the baked light files with what the exe makes of them (tools/BakeFiles/bakeexe.py).</summary>
static class BakeCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hx(ReadOnlySpan<byte> b) => Convert.ToHexStringLower(SHA256.HashData(b).AsSpan(0, 8));
    static string F(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");

    /// <summary>--bake romfs [a file, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); if (args.Length > 2) { Console.OutputEncoding = new UTF8Encoding(false); foreach (string l in Lines(sys.LoadBake(args[2]))) Console.WriteLine(l); return 0; }
        var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("BakeReference-1.2.1.bin")); for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var names = new[] { "Bake/Scene", "Bake/Model" }.SelectMany(d => Directory.GetFiles(Path.Combine(args[1], d)).Select(f => d + "/" + Path.GetFileName(f).Replace(".zs", ""))).ToList(); int bad = 0, models = 0, noTexture = 0;
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        Parallel.ForEach(names, Threads, n =>
        {
            try
            {
                var f = sys.LoadBake(n); if (!reference.TryGetValue(Key(n), out ulong want)) Say($"{n} is not in the reference"); else if (Key(string.Join('\n', Lines(f))) != want) Say($"{n} differs");
                foreach (var e in f.Elements) { Interlocked.Add(ref models, e.Models.Count); foreach (string t in e.TextureNames) if (!sys.Exists($"TexToGo/{t}.txtg")) Interlocked.Increment(ref noTexture); }
            }
            catch (Exception e) { Say($"{n} {e}"); }
        });
        if (names.Count != reference.Count) Say($"the reference has {reference.Count}"); Console.WriteLine($"{names.Count - bad}/{names.Count} files as in the exe, {models} models, {noTexture} textures missing"); return bad == 0 ? 0 : 1;
    }

    /// <summary>--bake-cases: files that were changed.</summary>
    public static int Cases(string[] args)
    {
        var want = File.ReadAllBytes(Here("BakeCases-1.2.1.bin")); using var z = new GZipStream(File.OpenRead(Here("BakeCases-1.2.1.gz")), CompressionMode.Decompress); var r = new BinaryReader(z); int same = 0, refused = 0, outside = 0, stop = 0, bad = 0;
        for (int i = 0; i < want.Length / 8; i++)
        {
            var d = r.ReadBytes(r.ReadInt32()); ulong w = BitConverter.ToUInt64(want, 8 * i); string text, why = "";
            try { text = string.Join('\n', Lines(new BakeFile(Archive(d)))); } catch (ResourceLoadException e) { text = "refused"; why = e.Message; }
            if (args.Length > 1) { if (i.ToString() == args[1]) Console.WriteLine(text + why); continue; }
            if (w == 0) stop++; else if (Key(text) == w) { if (text == "refused") refused++; else same++; }
            else if (text == "refused" && why.EndsWith("outside of the file")) outside++; else if (bad++ < 12) Console.WriteLine($"case {i}: {(w == Key("refused") ? "refused by the exe" : "taken by the exe")}, here {(text == "refused" ? "refused: " + why : "taken")}");
        }
        Console.WriteLine($"{same} as in the exe, {refused} refused by both, {stop} stop the exe, {outside} read outside of the file by the exe, {bad} differ"); return bad == 0 ? 0 : 1;
    }
    /// <summary>An archive with only this file.</summary>
    static SarcArchive Archive(byte[] d)
    {
        var name = Encoding.ASCII.GetBytes("bkdat.byaml\0"); var m = new MemoryStream(); var w = new BinaryWriter(m); uint h = 0; foreach (byte c in name[..^1]) h = h * 0x65 + c;
        w.Write("SARC"u8); w.Write((ushort)0x14); w.Write((ushort)0xfeff); w.Write(0x100 + d.Length); w.Write(0x100); w.Write(0x100); w.Write("SFAT"u8); w.Write((ushort)0xc); w.Write((ushort)1); w.Write(0x65); w.Write(h); w.Write(0x01000000); w.Write(0); w.Write(d.Length);
        w.Write("SFNT"u8); w.Write(8); w.Write(name); w.Write(new byte[0x100 - m.Length]); w.Write(d); return new(m.ToArray());
    }

    static IEnumerable<string> Lines(BakeFile f)
    {
        yield return $"external {(f.HasExternalTextures ? 1 : 0)}";
        foreach (var e in f.Elements)
        {
            yield return $"element type {e.DataType} space {e.BindingSpace} textures [{string.Join(", ", e.TextureNames.Select(t => $"'{t}'"))}] models {e.Models.Count} materials {e.Models.Sum(m => m.Materials.Count)} of {e.OriginalMaterialCount}"; var found = new SortedDictionary<ulong, int>(); int i = 0; var table = new MemoryStream(); var w = new BinaryWriter(table);
            foreach (var m in e.Models)
            {
                yield return $"model {m.Guid} {m.ModelName} first {m.FirstMaterial} of {m.OriginalMaterialCount}"; foreach (var a in m.Materials) yield return $"{F(a.Scale.X)} {F(a.Scale.Y)} {F(a.Offset.X)} {F(a.Offset.Y)} {a.TextureIndex} {a.OriginalIndex} {a.Name}";
                if (Murmur64.Hash(m.Guid, 0) is not 0 and var key && ReferenceEquals(e.Find(m.Guid), m)) found.Add(key, i); i++; foreach (var v in m.GetTexcoordTable()!) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }
            }
            var b = new MemoryStream(); var q = new BinaryWriter(b); foreach (var (k, n) in found) { q.Write(k); q.Write(n); } yield return "found " + Hx(b.ToArray()); if (e.OriginalMaterialCount > 0) yield return "table " + Hx(table.ToArray());
        }
    }
}
