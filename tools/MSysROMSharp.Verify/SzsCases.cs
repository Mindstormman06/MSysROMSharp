using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MSysROMSharp;
using MSysROMSharp.Compression;

/// <summary><c>--szs-cases [cases.txt.gz]</c>: replays the Yaz0 files tools/McLift/szfuzz.py made up and had the exe decode.</summary>
static class SzsCases
{
    private static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    public static int Run(string[] a)
    {
        using var r = new StreamReader(new GZipStream(File.OpenRead(a.Length > 1 ? a[1] : Here("SzsCases-1.2.1.txt.gz")), CompressionMode.Decompress));
        var lines = r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fails = new ConcurrentBag<string>();
        var kinds = new ConcurrentDictionary<string, int>();
        Parallel.For(0, lines.Length, i =>
        {
            var p = lines[i].Split(' ');
            using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(p[0])), CompressionMode.Decompress);
            using var m = new MemoryStream();
            z.CopyTo(m);
            string got;
            try
            {
                var data = Yaz0.Decompress(m.ToArray(), out int buffer, uint.Parse(p[1]), int.Parse(p[2]));
                got = $"ok {buffer} {Convert.ToHexStringLower(SHA256.HashData(data))}";
            }
            catch (ResourceLoadException e) { got = (e.Message.Contains("the exe") ? "lost" : "refused") + " 0 -"; }
            catch (Exception e) { got = $"{e.GetType().Name}: {e.Message}"; }
            if (got != string.Join(' ', p[4..])) fails.Add($"case {i} ({m.Length} bytes, limit {p[1]}, alignment {p[2]}): {got}, exe {string.Join(' ', p[4..])}");
            else if (Yaz0.GetDecompressedSize(m.ToArray()) is var h && h != int.Parse(p[3])) fails.Add($"case {i}: size hint {h}, exe {p[3]}");
            else kinds.AddOrUpdate(p[4], 1, (_, n) => n + 1);
        });
        foreach (var x in fails.Take(12)) Console.WriteLine("  FAIL " + x);
        Console.WriteLine($"== Yaz0: {lines.Length} files, {kinds.Values.Sum()} end as in the exe ({string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}), {fails.Count} differ");
        return fails.IsEmpty ? 0 : 1;
    }
}
