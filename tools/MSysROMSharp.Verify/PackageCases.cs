using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MSysROMSharp.Compression.MeshCodec;
using MSysROMSharp;

/// <summary>
/// The outside of a .mc file: <c>--package-cases [cases.txt]</c> replays the files tools/McLift/mcframes.py built (every kind of
/// zstd frame, broken frames, broken MCPK headers) and compares how the decode ended, the zstd error and the output with
/// what the exe did. The work slot and the stack start out full of garbage, as in the game after an earlier file.
/// </summary>
static unsafe class PackageCases
{
    private const int Work = McDecompressor.EngineWorkSize, Stack = 0x10000;
    private static string Here([CallerFilePath] string src = "") => Path.GetDirectoryName(src)!;

    public static int Run(string[] a)
    {
        var lines = File.ReadAllLines(a.Length > 1 ? a[1] : Path.Combine(Here(), "PackageCases-1.2.1.txt"));
        var fails = new ConcurrentBag<string>();
        var kinds = new ConcurrentDictionary<string, int>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool trace = a.Contains("--trace");     // one at a time, naming each case first
        Parallel.For(0, lines.Length, new ParallelOptions { MaxDegreeOfParallelism = trace ? 1 : Environment.ProcessorCount }, i =>
        {
            if (trace) Console.Error.WriteLine(i + 1);
            var p = lines[i].Split(' ');
            try
            {
                using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(p[0])), CompressionMode.Decompress);
                var o = new MemoryStream();
                z.CopyTo(o);
                var (result, value, hash) = Replay(o.ToArray());
                string got = $"{result} {value:x} {hash}", want = $"{p[1]} {p[2]} {p[3]}";
                if (got != want) fails.Add($"line {i + 1}: {got}, exe {want}");
                else kinds.AddOrUpdate(result, 1, (_, n) => n + 1);
            }
            catch (Exception e) { fails.Add($"line {i + 1}: {e.GetType().Name}: {e.Message}, exe {p[1]} {p[2]}"); }
        });
        foreach (var x in fails.OrderBy(x => x, StringComparer.Ordinal).Take(40)) Console.WriteLine("  FAIL " + x);
        Console.WriteLine($"  {lines.Length} files: {kinds.Values.Sum()} end as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}) in {sw.Elapsed.TotalSeconds:F1}s");
        Console.WriteLine(fails.IsEmpty ? "ALL PASSED" : $"{fails.Count} FAILURES");
        return fails.IsEmpty ? 0 : 1;
    }

    private static (string, ulong, string) Replay(byte[] file)
    {
        byte* src = (byte*)NativeMemory.AlignedAlloc((nuint)file.Length + 0x1000, 0x1000), work = (byte*)NativeMemory.AlignedAlloc(Work + Stack, 0x1000), dst = null;
        try
        {
            new Span<byte>(src, file.Length + 0x1000).Clear();
            file.CopyTo(new Span<byte>(src, file.Length));
            new Random(5).NextBytes(new Span<byte>(work, Work + Stack));
            byte* top = work + Work + Stack;
            if (!McMachine.CheckHeader(src, (uint)file.Length, top, out uint size)) return ("header", 0, "-");
            dst = (byte*)NativeMemory.AlignedAlloc(size + 0x1000u, 0x1000);
            new Span<byte>(dst, checked((int)size + 0x1000)).Clear();
            McMachine m;
            try { m = McMachine.DecodePackage(dst, size, src, (uint)file.Length, work, top); }
            catch (ResourceLoadException) { return ("refused", 0, "-"); }
            return m.ExitCode switch
            {
                0 => ("ok", 0, Convert.ToHexStringLower(SHA256.HashData(new ReadOnlySpan<byte>(dst, (int)size)))),
                2 => ("mesh", (uint)m.ExitValue, "-"),
                3 => ("zstd", (ulong)m.ExitValue, "-"),
                _ => ("dctx", 0, "-"),
            };
        }
        finally { NativeMemory.AlignedFree(src); NativeMemory.AlignedFree(work); NativeMemory.AlignedFree(dst); }
    }
}
