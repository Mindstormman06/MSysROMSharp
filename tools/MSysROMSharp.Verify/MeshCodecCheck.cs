using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MSysROMSharp.Compression;

/// <summary>
/// Decodes every .bfres.mc in a romfs and checks what the engine would see:
/// output length == MCPK header size; when the BFRES asks for FMSH buffers (+0xEE bit 3), the
/// u32 pair at align8(BFRES file size) is {buffer offset, header size}, the offset is
/// alignUp(that + 0x120, max(FMSH align0, align1)) and both buffers end inside the output.
/// With a reference file (lines "path sha256", from running the TotK 1.2.1 exe's
/// nn::mc::Decompress under emulation) it also checks every output byte for byte.
/// usage: Verify --meshcodec &lt;romfs&gt; [reference.txt] [--write-hashes out.txt]
/// The reference defaults to MeshCodecReference-1.2.1.txt beside this source file
/// (made by tools/McLift/mcref.py; pass "-" for none).
/// </summary>
static class MeshCodecCheck
{
    static string DefaultReference([CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, "MeshCodecReference-1.2.1.txt");

    public static int Run(string[] a)
    {
        string romfs = a.Length > 1 ? a[1] : @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
        string? refPath = null, writePath = null;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--write-hashes") writePath = a[++i];
            else refPath = a[i];
        }
        refPath ??= File.Exists(DefaultReference()) ? DefaultReference() : null;
        if (refPath == "-") refPath = null;
        var refs = new Dictionary<string, string>(StringComparer.Ordinal);
        if (refPath != null)
            foreach (var line in File.ReadLines(refPath))
            {
                var parts = line.Split(' ');
                if (parts.Length == 2) refs[parts[0]] = parts[1];
            }

        var files = Directory.EnumerateFiles(romfs, "*.bfres.mc", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(romfs, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Console.WriteLine($"== MeshCodec: decoding {files.Count} .bfres.mc files{(refs.Count > 0 ? $" against {refs.Count} reference hashes" : "")}");

        var fails = new ConcurrentBag<string>();
        var hashes = new ConcurrentDictionary<string, string>();
        int withMesh = 0, without = 0, matched = 0, done = 0, overAligned = 0;
        long bytes = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, f =>
        {
            try
            {
                var raw = File.ReadAllBytes(Path.Combine(romfs, f));
                int expect = MeshCodecPackage.GetDecompressedSize(raw);
                var pkg = new MeshCodecPackage(raw);
                var d = pkg.Data;
                Interlocked.Add(ref bytes, d.Length);
                if (d.Length != expect) fails.Add($"{f}: output {d.Length} != header size {expect}");
                if (!d.AsSpan(0, 4).SequenceEqual("FRES"u8)) fails.Add($"{f}: not FRES");
                if (pkg.HasMeshBuffers)
                {
                    Interlocked.Increment(ref withMesh);
                    uint fileSize = BitConverter.ToUInt32(d, 0x1C);
                    int p = (int)((fileSize + 7) & ~7u);
                    int a0 = pkg.MeshAlignment;
                    int dst = (int)((p + a0 + 0x11fL) & -(long)a0);
                    if (pkg.MeshHeaderOffset != p) fails.Add($"{f}: header offset {pkg.MeshHeaderOffset} != align8(fileSize) {p}");
                    if (BitConverter.ToUInt32(d, p) != (uint)dst || pkg.IndexBufferOffset != dst) fails.Add($"{f}: buffer offset {BitConverter.ToUInt32(d, p)} != {dst}");
                    if (BitConverter.ToUInt32(d, p + 4) != (uint)expect) fails.Add($"{f}: size field {BitConverter.ToUInt32(d, p + 4)} != {expect}");
                    if (pkg.IndexBufferOffset + pkg.IndexBufferSize > pkg.VertexBufferOffset) fails.Add($"{f}: index buffer overlaps vertex buffer");
                    if (pkg.VertexBufferOffset + pkg.VertexBufferSize > d.Length) fails.Add($"{f}: vertex buffer ends past the output");
                    // offsets are relative; the engine buffer is aligned to max(0x20, 1 << (flags & 0xF))
                    if (a0 > Math.Max(0x20, 1 << (int)(pkg.Flags & 0xF))) Interlocked.Increment(ref overAligned);
                }
                else Interlocked.Increment(ref without);
                if (refs.Count > 0 || writePath != null)
                {
                    var h = Convert.ToHexStringLower(SHA256.HashData(d));
                    hashes[f] = h;
                    if (refs.Count > 0)
                    {
                        if (!refs.TryGetValue(f, out var e)) fails.Add($"{f}: no reference hash");
                        else if (e != h) fails.Add($"{f}: output differs from the exe reference");
                        else Interlocked.Increment(ref matched);
                    }
                }
            }
            catch (Exception e) { fails.Add($"{f}: {e.GetType().Name}: {e.Message} @ {string.Join(" <- ", (e.StackTrace ?? "").Split('\n').Take(4).Select(l => l.Trim()))}"); }
            int n = Interlocked.Increment(ref done);
            if (n % 1000 == 0) Console.WriteLine($"  {n}/{files.Count} ({sw.Elapsed.TotalSeconds:F0}s)");
        });
        foreach (var x in fails.OrderBy(x => x, StringComparer.Ordinal).Take(50)) Console.WriteLine("  FAIL " + x);
        if (writePath != null)
            File.WriteAllLines(writePath, hashes.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} {k.Value}"));
        Console.WriteLine($"  {files.Count} files: {withMesh} with FMSH buffers, {without} BFRES only; {bytes / (1 << 20)} MiB out in {sw.Elapsed.TotalSeconds:F1}s");
        if (refs.Count > 0) Console.WriteLine($"  {matched} byte-identical to the exe reference");
        Console.WriteLine($"  {overAligned} files whose FMSH alignment exceeds the engine's minimum buffer alignment");
        Console.WriteLine(fails.IsEmpty ? "ALL PASSED" : $"{fails.Count} FAILURES");
        return fails.IsEmpty ? 0 : 1;
    }
}
