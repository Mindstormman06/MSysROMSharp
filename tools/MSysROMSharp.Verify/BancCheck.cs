using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp.Actor;
using MSysROMSharp.Banc;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;

/// <summary>Compares maps, and the actor tables they need, with what the exe's own code makes of them (tools/BancFiles).</summary>
static partial class BancCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static uint Short(string text) => BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    static uint Flags2(ActorInfo a) => (a.HasLoadRadius ? 1u : 0) | (a.Flags.HasFlag(ActorInfoFlags.UseForestRenderer) ? 2u : 0) | (a.TraverseForLoadingPause ? 4u : 0);
    static string Line(ActorInfo a, ActorInfoTable t) =>
        $"{a.Name}|{a.ActorName}|{Crc32.Compute(a.ClassName):x8}|{(int)a.CalcPriority}|{(uint)a.Flags:x8}|{t.TagPath(a.Name)}|{(a.CreatePriority is { } p ? $"{(int)p}" : "None")}|{Flags2(a):x}|{a.ModelProjectName}|{a.FmdbName}";

    /// <summary>--actor-info romfs [name]</summary>
    public static int Infos(string[] args)
    {
        var t = ResourceSystem.OpenRomfs(args[1]).ActorInfos; if (args.Length > 2) { Console.WriteLine(Line(t.Find(args[2])!, t)); return 0; }
        var want = File.ReadAllBytes(Here("ActorInfoReference-1.2.1.bin")); int bad = 0;
        for (int i = 0; i < t.Names.Count; i++) if (i * 4 >= want.Length || BitConverter.ToUInt32(want, i * 4) != Short(Line(t.Find(t.Names[i])!, t)) && bad++ < 10) Console.WriteLine("differs: " + Line(t.Find(t.Names[i])!, t));
        Console.WriteLine($"{t.Names.Count - bad:N0} of {want.Length / 4:N0} actors of the tables as the exe has them"); return bad == 0 && t.Names.Count * 4 == want.Length ? 0 : 1;
    }

    static List<string> Paths(string romfs) { string d = Path.Combine(romfs, "Banc"); return Directory.EnumerateFiles(d, "*.bcett.byml.zs", SearchOption.AllDirectories).Select(p => "Banc/" + Path.GetRelativePath(d, p).Replace('\\', '/')[..^3]).Order(StringComparer.Ordinal).ToList(); }

    /// <summary>--banc romfs [reference]: every map of the game.</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]); var paths = Paths(args[1]); var want = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("BancReference-1.2.1.bin")); int bad = 0; long actors = 0;
        if (want.Length != paths.Count * 4) { Console.WriteLine($"the reference is of {want.Length / 4:N0} maps, there are {paths.Count:N0}"); return 1; }
        Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, paths.Count).ToList(), EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = 12 }, i =>
        {
            string? why = null;
            try { var f = sys.LoadBanc(paths[i]); Interlocked.Add(ref actors, f.Actors.Count); if (Short(Text(f)) != BitConverter.ToUInt32(want, i * 4)) why = "differs"; } catch (Exception e) { why = e.ToString(); }
            if (why != null && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{paths[i]} {why}");
        });
        Console.WriteLine($"{paths.Count - bad:N0} of {paths.Count:N0} maps read as the exe reads them, with {actors:N0} actors"); return bad == 0 && paths.Count > 0 ? 0 : 1;
    }

    /// <summary>--banc-cases romfs [folder [cases.gz]]: maps made up by chance (banccases.py). With a folder: also the text of each, to compare with that of bancexe.py --cases.</summary>
    public static int Cases(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]); var all = new List<(Matrix34? Matrix, byte[] Map, uint Hash)>();
        using (var r = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 ? args[3] : Here("BancCases-1.2.1.bin.gz")), CompressionMode.Decompress)))
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                bool turned = r.ReadBoolean(); Matrix34 m = default; for (int i = 0; i < 12; i++) m[i] = r.ReadSingle();
                all.Add((turned ? m : null, r.ReadBytes(r.ReadInt32()), r.ReadUInt32()));
            }
        string Read(int i) => Text(sys.ReadBanc(new ByamlDocument(all[i].Map), all[i].Matrix));
        int bad = 0;
        Parallel.For(0, all.Count, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i =>
        {
            string? why = null; try { string t = Read(i); if (args.Length > 2) File.WriteAllText(Path.Combine(args[2], i + ".txt"), t); if (Short(t) != all[i].Hash) why = "differs"; } catch (Exception e) { why = e.ToString(); }
            if (why != null && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"case {i} {why}");
        });
        Console.WriteLine($"{all.Count - bad:N0} of {all.Count:N0} made-up maps read as the exe reads them"); return bad == 0 && all.Count > 0 ? 0 : 1;
    }

    /// <summary>--banc-functions: the names of the files of a map, sines and cosines (tools/BancFiles/funcexe.py).</summary>
    public static int Functions()
    {
        using var r = new StreamReader(new GZipStream(File.OpenRead(Here("BancFunctions-1.2.1.txt.gz")), CompressionMode.Decompress), Encoding.UTF8); int bad = 0, paths = 0, angles = 0;
        void Test(string what, string want, string got) { if (want != got && bad++ < 20) Console.WriteLine($"{what}\n  exe {want}\n  C#  {got}"); }
        while (r.ReadLine() is { } line)
        {
            if (line.StartsWith("path ", StringComparison.Ordinal))
            {
                var f = line[5..].Split('\t'); string S(int i) => Encoding.UTF8.GetString(Convert.FromHexString(f[i])); paths++;
                Test("_Static of " + f[0], S(1), BancPath.Static(f[0])); Test("_Dynamic of " + f[0], S(2), BancPath.Dynamic(f[0])); Test("file of " + f[0], S(3), BancPath.ToResource(f[0]));
                continue;
            }
            bool sin = line.StartsWith("sin", StringComparison.Ordinal);
            foreach (string x in line[4..].Split(' '))
            {
                var p = x.Split(':'); float v = BitConverter.UInt32BitsToSingle(Convert.ToUInt32(p[0], 16)), want = BitConverter.UInt32BitsToSingle(Convert.ToUInt32(p[1], 16)), got = sin ? SdkMath.Sin(v) : SdkMath.Cos(v); angles++;
                if (!(float.IsNaN(want) && float.IsNaN(got))) Test($"{(sin ? "sin" : "cos")} {p[0]}", p[1], $"{BitConverter.SingleToUInt32Bits(got):x}");
            }
        }
        Console.WriteLine($"{paths:N0} names of maps and {angles:N0} sines and cosines, {bad:N0} differ from the exe's"); return bad == 0 && paths > 0 && angles > 0 ? 0 : 1;
    }

    /// <summary>--banc-text romfs folder map...: the text of maps, to compare with bancexe.py --text</summary>
    public static int Print(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]); foreach (string p in args.Skip(3)) File.WriteAllText(Path.Combine(args[2], p.Replace('/', '_') + ".txt"), Text(sys.LoadBanc(p))); return 0;
    }
}
