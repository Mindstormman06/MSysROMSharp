using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Animation;

/// <summary>Compares every animation event file of the game with what the exe's own readers say about it (tools/AnimationFiles/aevexe.py).</summary>
static class AnimationEventCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    public static int Run(string[] args)
    {
        var reference = new Dictionary<ulong, ulong>();
        var b = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("AnimationEventReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var keys = Keys(args[1]);
        var files = ASCheck.Files(args[1], ".baev").GroupBy(f => BitConverter.ToUInt64(SHA256.HashData(f.Data.Span))).ToDictionary(g => g.Key, g => g.First());
        int bad = 0;
        Parallel.ForEach(files, f =>
        {
            string? why;
            try { why = !reference.TryGetValue(f.Key, out ulong want) ? "is not in the reference" : BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(Text(new AnimationEventFile(f.Value.Data), keys)))) != want ? "differs" : null; }
            catch (Exception e) { why = e.ToString(); }
            if (why != null && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{f.Value.Path} {why}");
        });
        int missing = reference.Keys.Count(k => !files.ContainsKey(k));
        Console.WriteLine($"{files.Count:N0} animation event files, {files.Count - bad:N0} read as the exe reads them, {bad} not; {missing} of the reference not found");
        // the exe wants this version and this text
        int refused = 0; var first = files.Values.First().Data;
        foreach (int at in new[] { BitConverter.ToInt32(first.Span[0x20..]) + 9, BitConverter.ToInt32(first.Span[0x20..]) + 10, 0x30 })
        {
            var other = first.ToArray(); other[at]++;
            try { _ = new AnimationEventFile(other); } catch (ResourceLoadException) { refused++; }
        }
        Console.WriteLine($"{refused} of 3 files with another version or name are refused");
        return bad + missing == 0 && files.Count > 0 && refused == 3 ? 0 : 1;
    }

    /// <summary>--aev-text romfs part-of-a-path</summary>
    public static int Print(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var (path, data) = ASCheck.Files(args[1], ".baev").OrderBy(f => f.Path, StringComparer.Ordinal).First(f => f.Path.Contains(args[2]));
        Console.Write(path + "\n" + Text(new AnimationEventFile(data), Keys(args[1])));
        return 0;
    }

    static uint Hash(string s) => Encoding.UTF8.GetBytes(s).Aggregate(0x811c9dc5, (h, b) => (h ^ b) * 0x1000193);

    /// <summary>The names of all animations, and the ids of all event nodes.</summary>
    static Dictionary<uint, string> Keys(string romfs)
    {
        var all = ASCheck.Files(romfs).AsParallel().SelectMany(f => new ASFile(f.Data).Nodes.SelectMany(n => n.Type switch
        {
            ASNodeType.Event => [n.Guid.ToString("D")],
            ASNodeType.SkeletalAnimation or ASNodeType.MaterialAnimation or ASNodeType.BoneVisibilityAnimation or ASNodeType.ShapeAnimation when n["Animation"].Source == ASValueSource.Value => [(string)n["Animation"].Value],
            _ => Array.Empty<string>(),
        })).Distinct().ToList();
        all.Sort(string.CompareOrdinal);
        var keys = new Dictionary<uint, string>(); foreach (var k in all) keys.TryAdd(Hash(k), k); return keys;
    }

    static readonly (float From, float To, float Length, bool Starts, bool Ends)[] Times = [(-1, 0, 40, true, false), (0, 10, 40, false, false), (9.5f, 30, 30, false, false), (12, 200, 60, false, true), (-5, 5000, 90, false, false)];

    static string Text(AnimationEventFile f, Dictionary<uint, string> keys)
    {
        var sb = new StringBuilder();
        void L(string s, params IEnumerable<string> more) => sb.Append(string.Join(' ', more.Prepend(s))).Append('\n');
        L("name " + f.Name);
        foreach (var (hash, lists) in f.Index) L($"index {hash:x8} " + (f.Name == "" && keys.TryGetValue(hash, out var k) ? $"{k} {f.IndexOf(k)}" : "?"), lists.Select(i => $"{i}"));
        foreach (string k in new[] { "", "Wait", "no such animation" }) L($"find {k} {f.IndexOf(k)}");
        for (int i = 0; i < f.Lists.Count; i++)
        {
            L($"list {i}");
            for (int j = 0; j < f.Lists[i].Count; j++)
            {
                var e = f.Lists[i][j]; if (e.Times.Count == 0) continue;
                L($" event {j} {e.Name} {e.Id} {(e.IsHold ? 1 : 0)}");
                foreach (var t in e.Times)
                    L($"  at {ASCheck.Hex(t.Start)}{(e.IsHold ? " " + ASCheck.Hex(t.End) : "")} {string.Concat(Times.Select(x => e.Happens(t, x.From, x.To, x.Length, x.Starts, x.Ends) ? '1' : '0'))} {string.Concat(Times.Select(x => e.IsPassed(t, x.From, x.To) ? '1' : '0'))} |", t.Parameters.Select(ASCheck.Plain));
            }
        }
        return sb.ToString();
    }
}
