using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp.Animation;
using MSysROMSharp.FileSystem;
using MSysROMSharp;

/// <summary>
/// Compares every animation sequence of the game with what the exe's own readers say about it (tools/AnimationFiles/asexe.py): a hash
/// of the text form per file, found by a hash of the file.
/// </summary>
static class ASCheck
{
    const int Record = 16;
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    public static int Run(string[] args)
    {
        var reference = new Dictionary<ulong, ulong>();
        var b = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("ASReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += Record) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var files = Files(args[1]).GroupBy(f => BitConverter.ToUInt64(SHA256.HashData(f.Data.Span))).ToDictionary(g => g.Key, g => g.First());
        int bad = 0;
        Parallel.ForEach(files, f =>
        {
            string? why;
            try { why = !reference.TryGetValue(f.Key, out ulong want) ? "is not in the reference" : BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(Text(new ASFile(f.Value.Data))))) != want ? "differs" : null; }
            catch (Exception e) { why = e.ToString(); }
            if (why != null && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{f.Value.Path} {why}");
        });
        int missing = reference.Keys.Count(k => !files.ContainsKey(k));
        Console.WriteLine($"{files.Count:N0} AS files, {files.Count - bad:N0} read as the exe reads them, {bad} not; {missing} of the reference not found");
        // the exe takes one version only
        var other = files.Values.First().Data.ToArray(); other[4]++; bool refused = false;
        try { _ = new ASFile(other); } catch (ResourceLoadException) { refused = true; }
        Console.WriteLine(refused ? "another version is refused" : "another version is NOT refused");
        // files with some words changed, as the exe reads those
        using var cases = new StreamReader(new GZipStream(File.OpenRead(Here("ASCases-1.2.1.txt.gz")), CompressionMode.Decompress));
        var lines = cases.ReadToEnd().Split('\n'); int wrong = 0;
        Parallel.ForEach(lines, line =>
        {
            var part = line.Split(' '); string? got;
            try { got = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text(new ASFile(Change(files[BitConverter.ToUInt64(Convert.FromHexString(part[0]))].Data, part[1])))))[..8]); }
            catch (Exception e) { got = e.ToString(); }
            if (got != part[2] && Interlocked.Increment(ref wrong) <= 10) Console.WriteLine($"case {line[..Math.Min(line.Length, 200)]} gives {got}");
        });
        Console.WriteLine($"{lines.Length:N0} changed files, {lines.Length - wrong:N0} read as the exe reads them, {wrong} not");
        return bad + missing + wrong == 0 && files.Count > 0 && refused ? 0 : 1;
    }

    static byte[] Change(ReadOnlyMemory<byte> data, string words)
    {
        var b = data.ToArray();
        foreach (var w in words.Split(',')) { var x = w.Split(':'); BitConverter.TryWriteBytes(b.AsSpan(Convert.ToInt32(x[0], 16)), Convert.ToUInt32(x[1], 16)); }
        return b;
    }

    /// <summary>--as-text file, or --as-text romfs part-of-a-path</summary>
    public static int Print(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 2) { Console.Write("\n" + Text(new ASFile(File.ReadAllBytes(args[1])))); return 0; }
        var (path, data) = Files(args[1]).OrderBy(f => f.Path, StringComparer.Ordinal).First(f => f.Path.Contains(args[2]));
        Console.Write(path + "\n" + Text(new ASFile(data)));
        return 0;
    }

    internal static List<(string Path, ReadOnlyMemory<byte> Data)> Files(string romfs, string ext = ".asb")
    {
        var sys = ResourceSystem.OpenRomfs(romfs);
        return Directory.EnumerateFiles(romfs, "*.pack.zs", SearchOption.AllDirectories).AsParallel().SelectMany(p =>
        {
            string path = Path.GetRelativePath(romfs, p).Replace('\\', '/');
            var pack = sys.OpenArchive(path[..^3]);
            return pack.Entries.Where(e => e.Name!.EndsWith(ext)).Select(e => (path + '/' + e.Name, pack.GetFile(e.Name!))).ToList();
        }).Concat(Directory.EnumerateFiles(romfs, "*" + ext + "*", SearchOption.AllDirectories).Where(p => p.EndsWith(ext) || p.EndsWith(ext + ".zs")).AsParallel().Select(p => { string path = Path.GetRelativePath(romfs, p).Replace('\\', '/'); return (path, sys.Load(path.EndsWith(".zs") ? path[..^3] : path).Data); })).ToList();
    }

    internal static string Hex(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    internal static string Plain(object? v) => v switch { bool b => b ? "1" : "0", float f => Hex(f), Vector3 u => $"{Hex(u.X)} {Hex(u.Y)} {Hex(u.Z)}", _ => $"{v}" };
    static string Id(Guid g) => Convert.ToHexStringLower(g.ToByteArray());

    // what asexe.py's blackboard and command data hold
    static object Board(ASType t, int part = 0) => t switch { ASType.String => "board", ASType.Int => 7, ASType.Float => part == 0 ? 4.5f : part + 0.5f, ASType.Bool => true, _ => new Vector3(1.5f, 2.5f, 3.5f) };
    static readonly int[] Slot = [0x130, 0x138, 0x140, 0x148, 0x150];

    /// <summary>What is asked for a value, and what comes out for a node without a state; an expression gives null.</summary>
    static (string Asked, object? Value) Get(ASValue v)
    {
        string Asked(int part, int index) => $"{(part > 0 ? 0x150 : 0x140):x}:{index} ";
        switch (v.Source)
        {
            case ASValueSource.Value: return ("", v.Value);
            case ASValueSource.Expression: return ("", null);
            case ASValueSource.Command: return v.Type == ASType.Float ? ($"1:{v.Index} ", 5.5f) : ($"2:{v.Index} ", "command");
            case ASValueSource.Controller:
                var c = v.Controller!; int part = v.VectorPart; float? none = null;
                float target = c.IsCommand ? 5.5f : (float)Board(ASType.Float, part);
                return (c.IsCommand ? $"1:{c.Index} " : Asked(part, c.Index), c.Step(ref none, target, 1));
            default: return (v.Type == ASType.Float ? Asked(v.VectorPart, v.Index) : $"{Slot[(int)v.Type]:x}:{v.Index} ", Board(v.Type, v.VectorPart));
        }
    }
    // an expression that is not evaluated gives nothing
    static object Now(ASValue v) => Get(v).Value ?? v.Type switch { ASType.String => "", ASType.Int => 0, ASType.Float => 0f, _ => false };

    static string Said(ASValue v, ASNode? node = null)
    {
        var (asked, value) = Get(v); string s = asked + (value == null ? "expression" : Plain(value));
        if (node?.KeepsState(v) == true)
            foreach (float start in new[] { float.PositiveInfinity, 3 })
            {
                var c = v.Controller!; float? state = start; float to = c.Step(ref state, c.IsCommand ? 5.5f : (float)Board(ASType.Float, v.VectorPart), 1);
                s += $" {Hex(to)}>{Hex(state!.Value)}";
            }
        return s;
    }

    static string Text(ASFile f)
    {
        var sb = new StringBuilder();
        void L(string s, params IEnumerable<string> more) => sb.Append(string.Join(' ', more.Prepend(s))).Append('\n');

        L($"{f.Version:x} {f.Name} {f.ResultCount}");
        for (int i = 0; i < f.Commands.Count; i++)
        {
            var c = f.Commands[i]; if (f.FindCommand(c.Name) != c || f.FindCommand(c.Name + "!") != null) L("search fails");
            L($"command {c.Name} {i} 0 {Id(c.Guid)} {c.Node} {c.Interpolation} {Said(c.Unread)} {Said(c.IgnoresSame)}", c.Tags);
        }
        foreach (var n in f.Nodes) Node(n);
        for (int i = 0; i < f.Events.Count; i++)
        {
            var all = f.Events[i]; L($"event {i} {all.Count(e => e.End == null)} {all.Count(e => e.End != null)}");
            foreach (var e in all) L($" {e.Name} {e.RuntimeId:x8} {e.Hash:x8} {Hex(e.Start)}{(e.End is float to ? " " + Hex(to) : "")} |", e.Parameters.Select(p => Plain(p.Value)));
        }
        Transitions();
        foreach (var p in f.Partials) L($"partial {p.Name} {f.Partials.ToList().FindIndex(x => x.Name == p.Name)} {p.ModelBone} {(p.Flag ? 1 : 0)}", p.Bones.Select(b => $"{b.Name} {b.Value} {(b.Flag ? 1 : 0)}"));
        foreach (var g in f.BoneGroups)
        {
            // every named bone alone, with a child and a grandchild, and then all of them in one row
            var names = g.Bones.Take(400).Select(b => b.Name).ToList(); int n = names.Count;
            L($"bones {g.Name}", g.GetWeights([.. names.Select(x => (x, -1)), .. Enumerable.Range(0, 2 * n).Select(i => ("", i)), .. names.Select((x, i) => (x, i == 0 ? -1 : 3 * n + i - 1))]).Select(Hex));
        }
        foreach (var t in f.Blackboard.Where(b => b.Type != ASType.Pointer).GroupBy(b => b.Type))
            foreach (var b in t) L($"board {(int)b.Type} {b.Name} {Plain(b.Default)} {t.ToList().FindIndex(x => x.Name == b.Name)}" + (b.FileInfo is var (x, y, z) ? $" {b.FileName} {x} {y} {z}" : ""));
        foreach (string t in f.Tags) L("tag " + t);
        foreach (var x in f.XLinkActions) L($"xlink {x.Property} {x.Description} {x.Value}");
        foreach (var (name, value) in f.MaterialBlends) L($"blend {name} {Hex(value)}");
        if (f.Expressions is { } ex)
        {
            static string Code(IEnumerable<MSysROMSharp.AI.AIInstruction> l) => string.Concat(l.Select(i => $"{i.OpCode:x2}{i.Type:x2}{i.DestinationPlace:x2}{i.SourcePlace:x2}{(byte)i.Destination:x2}{i.Destination >> 8:x2}{(byte)i.Source:x2}{i.Source >> 8:x2}"));
            foreach (var e in ex.All) L($"expression {Code(e.Setup)} | {Code(e.Main)} | {e.Storage32} {e.Storage64}");
        }
        return sb.ToString();

        void Node(ASNode n)
        {
            L($"node {n.Index} type {(int)n.Type} {Id(n.Guid)} {f.FindNode(n.Guid)!.Index} {n.XLinkProperty} {n.Controllers.Start.Value} {n.Controllers.End.Value - n.Controllers.Start.Value}", n.Tags);
            var body = ASFile.Bodies[n.Type];
            for (int i = 0; i < body.Parameters.Length; i++)
            {
                var v = n.Parameters[i].Value;
                L($" {body.Parameters[i].Offset:x} " + (v.Type == ASType.Pointer ? string.Join(',', (IEnumerable<string>)v.Value) : Said(v, n)));
            }
            foreach (var c in n.Children) L($" child {c.Node}", new[] { c.Value is { } v ? Said(v) : null, c.Max is { } m ? Said(m) : null, c.Tags is { } t ? string.Join(',', t) : null }.Where(x => x != null)!);
            if (n.Children.Count > 0)
            {
                IEnumerable<object>? values = n.Type switch
                {
                    ASNodeType.BoolSelector => [false, true],
                    ASNodeType.FloatSelector or ASNodeType.IntSelector or ASNodeType.StringSelector => n.Children.SelectMany(c => new[] { c.Value, c.Max }).Where(v => v?.Source == ASValueSource.Value).Select(v => v!.Value.Value),
                    ASNodeType.PreviousTagSelector => n.Children.SkipLast(1).SelectMany(c => c.Tags!).Select(t => (object)new[] { t }).Append(Array.Empty<string>()),
                    _ => null,
                };
                if (values != null) L(" selects", values.Select(v => $"{n.SelectChild(v, Now)}"));
            }
            foreach (var l in n.StateLinks)
                L($" link {l.Target} {l.Check} {(l.StaysOnNode ? 1 : 0)} {(l.IsMet(false, Now) ? 1 : 0)} {(l.IsMet(true, Now) ? 1 : 0)}", l.Conditions.Select(c => $"({c.Left.Type switch { ASType.Float => 'F', ASType.Int => 'I', ASType.Bool => 'B', _ => 'S' }} {(int)c.Compare} {Said(c.Left)} {Said(c.Right)})"));
            if (n.StateLinks.Count > 0 || !n.HasNoStateLinks)
                foreach (bool asked in new[] { false, true })
                {
                    if (asked && n.StateLinks.Any(l => l.Check == 2)) continue;
                    var next = n.NextState(asked, true, Now); L(" next " + (next == null ? "-" : next.StaysOnNode && next.Check != 1 ? "stay" : $"{next.Target}"));
                }
            else L(" closed");
            if (n.Events.Count > 0) L(" events", n.Events.Select(e => $"{e}"));
            int First(ASNodeType t) => n.Frames.Where(i => f.Nodes[i].Type == t).DefaultIfEmpty(-1).First();
            if (n.Frames.Count > 0) L($" frames {First(ASNodeType.FrameController)} {First(ASNodeType.InitialFrame)}");
            foreach (var s in n.Syncs) L($" sync {s.Type} {Id(s.Guid)}");
            if (n.Syncs.Count == 0) return;
            if (n.Syncs.FirstOrDefault(s => s.Type == 0) is { } morph) { float t = (float)Now(morph.Frames!.Value); L($" morph {Hex(t < 0 ? 9 : t)} {morph.Interpolation}"); }
            if (n.Syncs.FirstOrDefault(s => s.Type == 1) is { } step) L($" step {Said(step.Frames!.Value)} {Said(step.Ratio!.Value)}");
            L($" missing {(n.Syncs.Any(s => s.Type == 3) ? 1 : 0)}");
        }

        // between any two commands that a transition names, and one that none does
        void Transitions()
        {
            var pairs = new HashSet<(int Slot, string From, string To)>();
            foreach (var g in f.Transitions)
            {
                if (g.Slots == 0) continue;
                static string Any(string s) => s.Length > 0 ? s : "?";
                foreach (var t in g.Transitions)
                    foreach (string from in new[] { Any(t.From), "?" })
                        foreach (string to in new[] { Any(t.To), "?" }.Concat(t.Except?.Take(1).Select(Any) ?? [])) pairs.Add((BitOperations.TrailingZeroCount(g.Slots), from, to));
            }
            foreach (var (slot, from, to) in pairs.OrderBy(p => p.Slot).ThenBy(p => p.From, StringComparer.Ordinal).ThenBy(p => p.To, StringComparer.Ordinal))
                L($"from {slot} {from} to {to}", f.GetTransitions(from, to, slot).Select(t =>
                {
                    if (t.BuiltIn is { } known) return $"data {(int)known}" + (known is ASCommandData.FadeInFrameAtCommandSet or ASCommandData.InterpolationTypeAtCommandSet or ASCommandData.SlotSyncTarget ? " " + Said(t.Value) : "");
                    var (asked, value) = Get(t.Value); return $"{asked}{t.Parameter}={Plain(value)}";
                }));
        }
    }
}
