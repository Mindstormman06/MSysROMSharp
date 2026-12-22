using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Compression;
using MSysROMSharp.Compression.MeshCodec;
using MSysROMSharp.FileSystem;

/// <summary>
/// .zs decoding against the TotK 1.2.1 exe.
/// <list type="bullet">
/// <item><c>--zs &lt;romfs&gt; [reference.bin] [every nth file]</c> decodes every .zs of a romfs, whatever its extension, and compares the
/// content's hash with what the exe produced (tools/McLift/zsref.py).</item>
/// <item><c>--zs-cases &lt;romfs&gt; [cases.txt]</c> replays the files tools/McLift/zsfuzz.py built (frames with and without a dictionary,
/// several frames, size limits, chunked files, broken files, broken dictionaries).</item>
/// </list>
/// </summary>
static class ZsCheck
{
    private const string DefaultRomfs = @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
    private static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    public static int Run(string[] a)
    {
        string romfs = a.Length > 1 ? a[1] : DefaultRomfs;
        var reference = File.ReadAllBytes(a.Length > 2 && a[2] != "-" ? a[2] : Here("ZsReference-1.2.1.bin"));
        int step = a.Length > 3 ? int.Parse(a[3]) : 1;
        var files = Directory.EnumerateFiles(romfs, "*.zs", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(romfs, f).Replace('\\', '/')).ToArray();
        Array.Sort(files, StringComparer.Ordinal);
        Console.WriteLine($"== zstd: decoding {(files.Length + step - 1) / step} of {files.Length} .zs files");
        if (!SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files))).AsSpan().SequenceEqual(reference.AsSpan(0, 32)))
        {
            Console.WriteLine("  the reference was made from a romfs with other files");
            return 1;
        }
        var dictionaries = ResourceSystem.OpenRomfs(romfs).Dictionaries;
        var fails = new ConcurrentBag<string>();
        long bytes = 0;
        int withDictionary = 0, chunked = 0, ok = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.For(0, (files.Length + step - 1) / step, k =>
        {
            int i = k * step;
            try
            {
                var raw = File.ReadAllBytes(Path.Combine(romfs, files[i]));
                var data = ZstdResource.Decompress(raw, dictionaries, out var h, out _);
                Interlocked.Add(ref bytes, data.Length);
                if (h.DictionaryId != 0) Interlocked.Increment(ref withDictionary);
                if (raw.Length >= 0xd0000) Interlocked.Increment(ref chunked);
                if (SHA256.HashData(data).AsSpan(0, 8).SequenceEqual(reference.AsSpan(32 + 8 * i, 8))) Interlocked.Increment(ref ok);
                else fails.Add($"{files[i]}: content differs from the exe");
            }
            catch (Exception e) { fails.Add($"{files[i]}: {e.GetType().Name}: {e.Message}"); }
        });
        foreach (var x in fails.OrderBy(x => x, StringComparer.Ordinal).Take(40)) Console.WriteLine("  FAIL " + x);
        Console.WriteLine($"  {ok} identical to the exe ({withDictionary} with a dictionary, {chunked} read in chunks); {bytes >> 20} MiB out in {sw.Elapsed.TotalSeconds:F1}s");
        Console.WriteLine(fails.IsEmpty ? "ALL PASSED" : $"{fails.Count} FAILURES");
        return fails.IsEmpty ? 0 : 1;
    }

    private static byte[] Inflate(string b64)
    {
        using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
        var o = new MemoryStream();
        z.CopyTo(o);
        return o.ToArray();
    }

    /// <summary>addZsDic on a new decompressor with these ids in turn; its tree in preorder, each node as id:index:colour.</summary>
    private static unsafe string Tree(uint[] ids)
    {
        const int Stack = 0x4000;
        byte* self = stackalloc byte[McMachine.DecompressorSize];
        byte* dicts = stackalloc byte[0x40 * ids.Length];
        byte* stack = (byte*)NativeMemory.AlignedAlloc(Stack, 0x10);
        McMachine.InitDecompressor(self);
        for (int i = 0; i < ids.Length; i++)
        {
            byte* d = dicts + 0x40 * i;         // as much of a ZSTD_DDict as addZsDic reads
            *(byte**)(d + 8) = d + 0x20;
            *(ulong*)(d + 0x10) = 8;
            *(uint*)(d + 0x20) = ZstdDictionaryTable.DictionaryMagic;
            *(uint*)(d + 0x24) = ids[i];
            McMachine.AddDictionary(self, d, stack + Stack);
        }
        NativeMemory.AlignedFree(stack);
        var o = new List<string>();
        void Walk(byte* n)
        {
            if (n == null) return;
            o.Add($"{*(uint*)(n + 0x18)}:{(*(byte**)(n + 0x20) - dicts) / 0x40}:{*(ulong*)(n + 0x10) & 1}");
            Walk(*(byte**)n);
            Walk(*(byte**)(n + 8));
        }
        Walk(*(byte**)(self + 0x70));
        return string.Join(',', o);
    }

    /// <summary>Fills the work buffer and the stack the next decode on this thread will be given.</summary>
    private static unsafe void Poison(byte[] garbage)
    {
        using var w = ZstdDictionaryTable.Workspace.Rent();
        garbage.CopyTo(new Span<byte>(w.Work, garbage.Length));
    }

    /// <summary>Lines: <c>T ids tree</c>, <c>H start-of-file hint</c>, <c>D data created</c> (a dictionary file and whether the exe accepts it) and <c>C data maxSize alignment result sha</c>.</summary>
    public static int Cases(string[] a)
    {
        string romfs = a.Length > 1 ? a[1] : DefaultRomfs;
        var lines = File.ReadAllLines(a.Length > 2 ? a[2] : Here("ZsCases-1.2.1.txt"));
        var fails = new ConcurrentBag<string>();
        var kinds = new ConcurrentDictionary<string, int>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var table = ResourceSystem.OpenRomfs(romfs).Dictionaries;
        int refused = 0;
        foreach (var p in lines.Where(l => l[0] == 'D').Select(l => l.Split(' ')))
        {
            var d = Inflate(p[1]);
            uint id = table.Add(d);
            bool ok = id != 0 || ZstdDictionaryTable.GetDictionaryId(d) == 0;
            if (ok != (p[2] == "1")) fails.Add($"dictionary 0x{ZstdDictionaryTable.GetDictionaryId(d):x}: {(ok ? "accepted" : "refused")}, unlike the exe");
            if (!ok) refused++;
        }
        var trees = lines.Where(l => l[0] == 'T').Select(l => l.Split(' ')).ToArray();
        foreach (var p in trees)
            if (Tree(p[1].Split(',').Select(uint.Parse).ToArray()) != p[2]) fails.Add($"dictionary tree for ids {p[1]} differs from the exe's");
        var hints = lines.Where(l => l[0] == 'H').Select(l => l.Split(' ')).ToArray();
        foreach (var p in hints)
            if (ZstdResource.ReadSizeHint(Inflate(p[1])) is var n && n != int.Parse(p[2])) fails.Add($"size hint of {p[1]}: {n}, exe {p[2]}");
        var garbage = new byte[0x210000];
        new Random(1).NextBytes(garbage);
        var cases = lines.Where(l => l[0] == 'C').ToArray();
        bool trace = a.Contains("--trace");     // one at a time, naming each case first
        Parallel.For(0, cases.Length, new ParallelOptions { MaxDegreeOfParallelism = trace ? 1 : Environment.ProcessorCount }, i =>
        {
            if (trace) Console.Error.WriteLine(i);
            var p = cases[i].Split(' ');
            string got;
            Poison(garbage);
            try { got = "ok " + Convert.ToHexStringLower(SHA256.HashData(ZstdResource.Decompress(Inflate(p[1]), table, out _, out _, uint.Parse(p[2]), int.Parse(p[3])))); }
            catch (ResourceLoadException e) { got = (e.Message.StartsWith("zstd data") ? "failed" : e.Message.Contains("not registered") ? "missing" : "refused") + " -"; }
            catch (Exception e) { got = $"{e.GetType().Name}: {e.Message}"; }
            if (got != p[4] + " " + p[5]) fails.Add($"case {i}: {got}, exe {p[4]} {p[5]}");
            else kinds.AddOrUpdate(p[4], 1, (_, n) => n + 1);
        });
        foreach (var x in fails.OrderBy(x => x, StringComparer.Ordinal).Take(40)) Console.WriteLine("  FAIL " + x);
        Console.WriteLine($"  {hints.Length} size hints; {trees.Length} dictionary trees; {lines.Length - cases.Length - trees.Length - hints.Length} dictionaries ({refused} refused); {cases.Length} files: {kinds.Values.Sum()} end as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}) in {sw.Elapsed.TotalSeconds:F1}s");
        Console.WriteLine(fails.IsEmpty ? "ALL PASSED" : $"{fails.Count} FAILURES");
        return fails.IsEmpty ? 0 : 1;
    }
}
