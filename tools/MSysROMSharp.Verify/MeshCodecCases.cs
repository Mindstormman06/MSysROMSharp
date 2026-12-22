using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MSysROMSharp.Compression;
using MSysROMSharp.Compression.MeshCodec;

/// <summary>
/// The nn::mc paths no romfs file uses, and proof that uninitialised memory does not matter.
/// <list type="bullet">
/// <item><c>--meshcodec-cases &lt;romfs&gt; [cases.txt]</c> replays the cases tools/McLift/mcfuzz.py ran through the exe
/// (patched FMSH blocks that select other selectors, index modes, codec parameters; codec 0/1 streams; corrupt
/// streams) in the same memory layout, and compares the result code and the output hash.</item>
/// <item><c>--meshcodec-poison &lt;romfs&gt;</c> decodes every file twice with the work buffer, the stack, the output buffer and
/// the bytes after the file filled with two different garbage patterns. Every output byte must either equal the normal
/// output in both runs, or be exactly the garbage the output buffer was filled with: a byte the codec never writes
/// (vertex padding), or a copy of one (the codec copies whole vertices, padding included).</item>
/// </list>
/// </summary>
static unsafe class MeshCodecCases
{
    private const int Page = 0x10000, Work = McDecompressor.EngineWorkSize, Stack = 0x10000;
    private static long Up(long v, long a) => (v + a - 1) & -a;
    private static string Here([CallerFilePath] string src = "") => Path.GetDirectoryName(src)!;

    /// <summary>The FMSH block of a .bfres.mc, or null when the BFRES does not ask for one.</summary>
    private static byte[]? Fmsh(string path)
    {
        var pkg = new MeshCodecPackage(File.ReadAllBytes(path));
        return pkg.HasMeshBuffers ? pkg.MeshBlock.ToArray() : null;
    }

    public static int Run(string[] a)
    {
        string romfs = a.Length > 1 ? a[1] : @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
        string file = a.Length > 2 ? a[2] : Path.Combine(Here(), "MeshCodecCases-1.2.1.txt");
        var lines = File.ReadAllLines(file);
        var fails = new ConcurrentBag<string>();
        var sources = new ConcurrentDictionary<string, Lazy<byte[]>>();
        int ok = 0, errorResults = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // --trace: one at a time, naming each case first (an access violation in the lifted code ends the process)
        bool trace = a.Contains("--trace");
        Parallel.ForEach(lines, new ParallelOptions { MaxDegreeOfParallelism = trace ? 1 : Environment.ProcessorCount }, line =>
        {
            if (trace) Console.Error.WriteLine(line);
            var p = line.Split(' ');
            string id = (p[0].Length > 80 ? p[0][..24] + "..." : p[0]) + " " + p[1];
            try
            {
                var src0 = p[0][0] == '@' ? Inflate(p[0][1..])
                    : sources.GetOrAdd(p[0], k => new Lazy<byte[]>(() => Fmsh(Path.Combine(romfs, k))!)).Value;
                var (r, hash) = Replay(src0, p[1], int.Parse(p[2]));
                if (r != Convert.ToUInt32(p[3], 16)) fails.Add($"{id}: result 0x{r:x}, exe 0x{p[3]}");
                else if (hash != p[4]) fails.Add($"{id}: output differs from the exe");
                else { Interlocked.Increment(ref ok); if (r != 0 && r != uint.MaxValue) Interlocked.Increment(ref errorResults); }
            }
            catch (Exception e) { fails.Add($"{id}: {e.GetType().Name}: {e.Message}"); }
        });
        foreach (var x in fails.OrderBy(x => x, StringComparer.Ordinal).Take(40)) Console.WriteLine("  FAIL " + x);
        Console.WriteLine($"  {lines.Length} cases: {ok} identical to the exe ({errorResults} of them with an error result) in {sw.Elapsed.TotalSeconds:F1}s");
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

    /// <summary>One arena [OUT | SRC | WORK | STACK], laid out as mcfuzz.py does (sizes come from the unpatched header).</summary>
    private static (uint, string) Replay(byte[] src0, string patches, int groups)
    {
        long outSize = Up((long)(BitConverter.ToUInt32(src0, 0x10) + BitConverter.ToUInt32(src0, 0x14)) + 0x200, Page);
        long srcSize = Up(src0.Length + 64, Page);
        nuint total = (nuint)(outSize + srcSize + Work + Stack);
        byte* arena = (byte*)NativeMemory.AlignedAlloc(total, Page);
        try
        {
            NativeMemory.Clear(arena, total);
            byte* src = arena + outSize;
            src0.CopyTo(new Span<byte>(src, src0.Length));
            if (patches != "-")
                foreach (var q in patches.Split(','))
                {
                    int c = q.IndexOf(':');
                    Convert.FromHexString(q[(c + 1)..]).CopyTo(new Span<byte>(src + Convert.ToInt32(q[..c], 16), (q.Length - c - 1) / 2));
                }
            ulong dstSize = *(uint*)(src + 0x10) + *(uint*)(src + 0x14);
            uint r;
            try { r = McMachine.Decompress(arena, dstSize, src, (ulong)src0.Length, src + srcSize, Work, arena + total, groups); }
            catch (McMachine.GroupLimitReached) { r = uint.MaxValue; }
            // up to the end of buffer 1: the exe's zstd may leave a few junk bytes just past it
            long s0 = *(uint*)(src + 0x10), s1 = *(uint*)(src + 0x14), a1 = src[0x19];
            long end = Math.Min(outSize, Math.Max(s0, ((s0 + a1 - 1) & -a1) + s1));
            return (r, Convert.ToHexStringLower(SHA256.HashData(new ReadOnlySpan<byte>(arena, (int)end))));
        }
        finally { NativeMemory.AlignedFree(arena); }
    }

    public static int Poison(string[] a)
    {
        string romfs = a.Length > 1 ? a[1] : @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
        int step = a.Length > 2 ? int.Parse(a[2]) : 1;
        var files = Directory.EnumerateFiles(romfs, "*.bfres.mc", SearchOption.AllDirectories).Where((_, i) => i % step == 0).ToList();
        var fails = new ConcurrentBag<string>();
        long unwritten = 0, bytes = 0, deepest = 0;
        int withGaps = 0, n = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(files, f =>
        {
            string rel = Path.GetRelativePath(romfs, f);
            try
            {
                var pkg = new MeshCodecPackage(File.ReadAllBytes(f));
                if (!pkg.HasMeshBuffers) return;
                Interlocked.Increment(ref n);
                var clean = pkg.Data.AsSpan(pkg.IndexBufferOffset);
                var x = Garbage(pkg, clean.Length, 1, ref deepest);
                var y = Garbage(pkg, clean.Length, 2, ref deepest);
                long gaps = 0;
                for (int i = 0; i < clean.Length; i++)
                {
                    if (x[i] == clean[i] && y[i] == clean[i]) continue;
                    if (x[i] == OutputFill(1) && y[i] == OutputFill(2)) { gaps++; continue; }
                    fails.Add($"{rel}: byte 0x{i:x} depends on uninitialised memory ({x[i]:x2}/{y[i]:x2}, clean {clean[i]:x2})");
                    break;
                }
                Interlocked.Add(ref bytes, clean.Length);
                Interlocked.Add(ref unwritten, gaps);
                if (gaps > 0) Interlocked.Increment(ref withGaps);
            }
            catch (Exception e) { fails.Add($"{rel}: {e.GetType().Name}: {e.Message}"); }
        });
        foreach (var x in fails.Take(20)) Console.WriteLine("  FAIL " + x);
        Console.WriteLine($"  {n} files decoded twice over garbage: {bytes >> 20} MiB each; {unwritten} bytes in {withGaps} files are padding the codec never writes (or copies of it)");
        Console.WriteLine($"  deepest stack use 0x{deepest:x} bytes; {sw.Elapsed.TotalSeconds:F1}s");
        Console.WriteLine(fails.IsEmpty ? "ALL PASSED" : $"{fails.Count} FAILURES");
        return fails.IsEmpty ? 0 : 1;
    }

    /// <summary>One constant per run: a byte that is garbage, or a copy of garbage, then reads back as exactly this.</summary>
    private static byte OutputFill(int seed) => seed == 1 ? (byte)0xAA : (byte)0x55;

    private static byte Pattern(int seed, long i) => (byte)(((ulong)(i + 1) * 0x9E3779B97F4A7C15UL * (ulong)(2 * seed + 1)) >> 56);

    private static void Fill(byte* p, long n, int seed) { for (long i = 0; i < n; i++) p[i] = Pattern(seed, i); }

    private static byte[] Garbage(MeshCodecPackage pkg, int outLen, int seed, ref long deepest)
    {
        var src0 = pkg.MeshBlock.Span;
        byte* o = (byte*)NativeMemory.AlignedAlloc((nuint)outLen + 0x1000, 0x1000);
        byte* s = (byte*)NativeMemory.AlignedAlloc((nuint)src0.Length + 0x1000, 0x1000);
        byte* w = (byte*)NativeMemory.AlignedAlloc(Work + Stack, 0x1000);
        try
        {
            new Span<byte>(o, outLen + 0x1000).Fill(OutputFill(seed));
            Fill(s, src0.Length + 0x1000, seed);
            Fill(w, Work + Stack, seed);
            src0.CopyTo(new Span<byte>(s, src0.Length));
            uint r = McMachine.Decompress(o, (ulong)(pkg.IndexBufferSize + pkg.VertexBufferSize), s, (ulong)src0.Length, w, Work, w + Work + Stack);
            if (r != 0) throw new InvalidDataException($"result 0x{r:x}");
            long k = 0;
            while (k < Stack && w[Work + k] == Pattern(seed, Work + k)) k++;
            long used = Stack - k, seen;
            while (used > (seen = Interlocked.Read(ref deepest)) && Interlocked.CompareExchange(ref deepest, used, seen) != seen) { }
            return new ReadOnlySpan<byte>(o, outLen).ToArray();
        }
        finally { NativeMemory.AlignedFree(o); NativeMemory.AlignedFree(s); NativeMemory.AlignedFree(w); }
    }
}
