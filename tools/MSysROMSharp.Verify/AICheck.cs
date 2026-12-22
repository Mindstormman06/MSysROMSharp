using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp.AI;
using MSysROMSharp.FileSystem;

/// <summary>
/// Compares every AI file of the game with what the exe's own readers say about it (tools/AIFiles/aiexe.py): a hash of the text
/// form per file, found by a hash of the file.
/// </summary>
static class AICheck
{
    const int Record = 16;
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    public static int Run(string[] args)
    {
        var reference = new Dictionary<ulong, ulong>();
        var b = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("AIReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += Record) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var files = Files(args[1]).GroupBy(f => BitConverter.ToUInt64(SHA256.HashData(f.Data.Span))).ToDictionary(g => g.Key, g => g.First());
        int bad = 0;
        Parallel.ForEach(files, f =>
        {
            string? why = !reference.TryGetValue(f.Key, out ulong want) ? "is not in the reference" : BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(Text(new AIFile(f.Value.Data))))) != want ? "differs" : null;
            if (why != null && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{f.Value.Path} {why}");
        });
        int missing = reference.Keys.Count(k => !files.ContainsKey(k));
        Console.WriteLine($"{files.Count:N0} AI files, {files.Count - bad:N0} read as the exe reads them, {bad} not; {missing} of the reference not found");
        return bad + missing == 0 && files.Count > 0 ? 0 : 1;
    }

    /// <summary>--ai-text file, or --ai-text romfs part-of-a-path</summary>
    public static int Print(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 2) { Console.Write("\n" + Text(new AIFile(File.ReadAllBytes(args[1])))); return 0; }
        var (path, data) = Files(args[1]).OrderBy(f => f.Path, StringComparer.Ordinal).First(f => f.Path.Contains(args[2]));
        Console.Write(path + "\n" + Text(new AIFile(data)));
        return 0;
    }

    static List<(string Path, ReadOnlyMemory<byte> Data)> Files(string romfs)
    {
        var sys = ResourceSystem.OpenRomfs(romfs);
        return Directory.EnumerateFiles(romfs, "*.pack.zs", SearchOption.AllDirectories).AsParallel().SelectMany(p =>
        {
            string path = Path.GetRelativePath(romfs, p).Replace('\\', '/');
            var pack = sys.OpenArchive(path[..^3]);
            return pack.Entries.Where(e => e.Name!.EndsWith(".ainb")).Select(e => (path + '/' + e.Name, pack.GetFile(e.Name!))).ToList();
        }).Concat(Directory.EnumerateFiles(romfs, "*.ainb*", SearchOption.AllDirectories).AsParallel().Select(p => { string path = Path.GetRelativePath(romfs, p).Replace('\\', '/'); return (path, sys.Load(path.EndsWith(".zs") ? path[..^3] : path).Data); })).ToList();
    }

    static string Hex(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static string Value(object? v) => v switch { bool b => b ? "1" : "0", float f => Hex(f), Vector3 u => $"{Hex(u.X)} {Hex(u.Y)} {Hex(u.Z)}", _ => $"{v}" };

    // the exe's numbers for the types in expressions, and where a node keeps its outputs (0x710075348c)
    static readonly int[] ExprType = [3, 2, 4, 5, 6];
    static int Offset(AINode n, AIType type, int index)
    {
        int C(AIType t) => n.Outputs.Count(o => o.Type == t);
        int four = C(AIType.Int) + C(AIType.Bool) + C(AIType.Float);
        return type switch
        {
            AIType.Int => 4 * index,
            AIType.Bool => 4 * (C(AIType.Int) + index),
            AIType.Float => 4 * (C(AIType.Int) + C(AIType.Bool) + index),
            AIType.String => 4 * four + 8 * index,
            AIType.Vector3 => 4 * four + 8 * C(AIType.String) + 12 * index,
            _ => 4 * four + 8 * C(AIType.String) + 12 * C(AIType.Vector3) + 8 * index,
        };
    }

    static string Text(AIFile f)
    {
        var sb = new StringBuilder();
        void L(string s) => sb.Append(s).Append('\n');
        string Place(AIConnection c, AIType t)
        {
            if (c.Flags.Source == AIValueSource.Expression) { int e = Array.IndexOf(ExprType, f.Expressions!.All[c.Flags.Index].InputType); if (e < 0) return $"node {c.Node}+0"; t = (AIType)e; }
            return $"node {c.Node}+{Offset(f.Nodes[c.Node], t, c.Output)}";
        }
        // the blackboard function that the exe asks: with a number for the properties and inputs of nodes, with a name for attachments and pointers
        string Board(AIType t, AIValueFlags v, bool byName, bool attachment) => byName
            ? $"board {(t == AIType.Pointer && !attachment ? 0xf8 : new[] { 0xd8, 0xe8, 0xe0, 0xd0, 0xf0, 0x148 }[(int)t]):x} {f.Blackboard.Where(b => b.Type == t).ElementAt(v.Index).Name}"
            : t == AIType.Float && v.VectorPart > 0 ? $"board 120 {v.Index}" + (v.VectorPart > 1 ? $" +{4 * v.VectorPart - 4}" : "")
            : $"board {new[] { 0x108, 0x118, 0x110, 0x100, 0x120, 0 }[(int)t]:x} {v.Index}";
        void Properties(IEnumerable<AIProperty> all, bool attachment)
        {
            foreach (var p in all)
            {
                var q = all.First(x => x.Type == p.Type && x.Name == p.Name);       // the exe takes the first of a name
                if (q.Type == AIType.Pointer) { L($"property 5 {q.Name}: {(q.Flags.Source == AIValueSource.Value ? "value" : $"board {q.Flags.Index}")} {q.Class}"); continue; }
                L($"property {(int)q.Type} {q.Name}: " + q.Flags.Source switch
                {
                    AIValueSource.Value => Value(q.Value),
                    AIValueSource.Expression => $"expression {q.Flags.Index} type {ExprType[(int)q.Type]}",
                    _ => Board(q.Type, q.Flags, attachment, true),
                });
            }
        }

        L($"{f.Version} {f.Name}");
        foreach (var c in f.Commands) L($"command {c.Name} {f.FindCommand(c.Name)!.Node}");
        uint random = 0;
        foreach (var n in f.Nodes)
        {
            L($"node {n.Index} type {(int)n.Type} flags {(int)n.Flags:x} {n.Name} {n.Hash:x8} {Convert.ToHexStringLower(n.Guid.ToByteArray())}{(n.IsUsed ? "" : " unused")}");
            Properties(n.Properties, false);
            foreach (var each in n.Inputs)
            {
                var i = n.Inputs.First(x => x.Type == each.Type && x.Name == each.Name); int t = (int)i.Type;
                if (i.IsMultiple) { L($"inputs {t} {i.Name}: " + string.Join(", ", i.Connections.Select(c => { var type = i.Type == AIType.Int ? i.Type : AIType.Bool; return (c.Flags.Source == AIValueSource.Expression ? $"expression {c.Flags.Index} type {ExprType[(int)type]} of " : "") + Place(c, type); }))); continue; }
                uint bits = i.Type is AIType.Bool or AIType.Pointer ? 0 : (i.Flags.Raw >> 24 & 1) | (i.Flags.Raw >> 22 & 2);
                string from = i.Connections.Count > 0 ? Place(i.Connections[0], i.Type) : i.Flags.Source == AIValueSource.Blackboard ? Board(i.Type, i.Flags, t == 5, false) : t == 5 ? "value" : Value(i.Default);
                if (i.Connections.Count == 0 && i.Flags.Source != AIValueSource.Blackboard) from += bits != 0 ? $" bits {bits}" : "";
                if (i.Flags.Source == AIValueSource.Expression) from = $"expression {i.Flags.Index} type {ExprType[t]} of " + (i.Connections.Count > 0 ? Place(i.Connections[0], i.Type) : Value(i.Default));
                L($"input {t} {i.Name}: {from}" + (t == 5 ? " " + i.Class : ""));
            }
            foreach (var each in n.Outputs)
            {
                var same = n.Outputs.Where(x => x.Type == each.Type).ToList(); int k = same.FindIndex(x => x.Name == each.Name); var o = same[k];
                L($"output {(int)o.Type} {o.Name}: node {n.Index}+{Offset(n, o.Type, k)}" + (o.Type == AIType.Pointer ? $" {(o.Flag ? 1 : 0)} {o.Class}" : ""));
            }
            for (int k = 0; k < n.Children.Count; k++)
            {
                L($"child {k} {n.Children[k].Node}");
                int named = n.Children.ToList().FindIndex(c => c.Name == n.Children[k].Name && c.Node >= 0);
                L($"child {n.Children[k].Name} {(named < 0 ? 0xff : named)}");
            }
            Selects(n);
            if (n.Transitions.Count > 0) L("to " + string.Join(", ", n.Transitions.Select((t, k) => (t, k)).Where(x => x.t.Type == 1).Select(x => $"{x.t.Node} {(x.t.Flag ? 1 : 0)} {x.k}")));
            foreach (var t in n.Transitions.Where(t => t.Name != null)) L($"to {t.Name} {n.Transitions.ToList().FindIndex(x => x.Name == t.Name)}");
            foreach (var a in n.Attachments) { L($"attachment {a.Name} {a.Hash:x8}"); Properties(a.Properties, true); }
            foreach (int q in n.Queries) L($"query {q}");
        }
        foreach (var b in f.Blackboard)
        {
            L($"board {(int)b.Type} {b.Name}{(b.IsShared ? " shared" : "")}"); L("text " + b.Description); L("file " + (b.FileName ?? "-"));
            if (b.Type != AIType.Pointer) L("default " + Value(f.Blackboard.First(x => x.Type == b.Type && x.Name == b.Name).Default));
        }
        if (f.Expressions is { } ex)
        {
            static string Code(IEnumerable<AIInstruction> l) => string.Concat(l.Select(i => $"{i.OpCode:x2}{i.Type:x2}{i.DestinationPlace:x2}{i.SourcePlace:x2}{(byte)i.Destination:x2}{i.Destination >> 8:x2}{(byte)i.Source:x2}{i.Source >> 8:x2}"));
            foreach (var e in ex.All) L($"expression {Code(e.Setup)} | {Code(e.Main)} | {e.Storage32} {e.Storage64}");
            foreach (string s in ex.Signatures) L("calls " + s);
        }
        var added = new List<string>();
        foreach (var m in f.Modules) if (m.Count != 1 || !added.Contains(m.Name)) for (int k = 0; k < m.Count; k++) { added.Add(m.Name); L($"module {m.Name} {m.Category}"); }
        return sb.ToString();

        // the choices of the selectors, for the same values as aiexe.py gives them
        void Selects(AINode n)
        {
            var links = n.Children; if (links.Count == 0) return;
            var but = links.Take(links.Count - 1).ToList();       // the last one is for everything else
            string Names(AIType t) => string.Concat((n.Type == AINodeType.RandomSelector ? links : but).SelectMany(l => new[] { l.Condition!.ValueBlackboard, l.Condition.MaxBlackboard }).Where(i => i != null).Select(i => " " + f.Blackboard.Where(b => b.Type == t).ElementAt(i!.Value).Name));
            void Choose(Func<AICondition, bool> fits, string names = "") { int k = but.FindIndex(l => fits(l.Condition!)); L($"selects {(k < 0 ? links.Count - 1 : k)}{names}"); }
            switch (n.Type)
            {
                case AINodeType.S32Selector:
                    const int notFound = 0x7ffffff0;
                    foreach (int v in links.Where(l => l.Condition!.ValueBlackboard == null).Select(l => (int)l.Condition!.Value!).Append(notFound).Append(notFound + 1))
                        Choose(c => (c.ValueBlackboard != null ? notFound : (int)c.Value!) == v, v == notFound + 1 ? Names(AIType.Int) : "");
                    break;
                case AINodeType.StringSelector:
                    foreach (string v in links.Where(l => l.Condition!.ValueBlackboard == null).Select(l => (string)l.Condition!.Value!)) Choose(c => (c.ValueBlackboard != null ? "" : (string)c.Value!) == v);
                    L($"selects {links.Count - 1}{Names(AIType.String)}");
                    break;
                case AINodeType.F32Selector:
                    foreach (float v in links.SelectMany(l => new[] { l.Condition!.Value, l.Condition.Max }).Where(v => v != null).Select(v => (float)v!).Append(0))
                        for (int judge = 0; judge < 4; judge++)
                            Choose(c => { float a = (float?)c.Value ?? 0, b = (float?)c.Max ?? 0; return (judge < 2 ? a <= v : a < v) && (judge % 2 == 0 ? v < b : v <= b); });
                    L($"selects {links.Count - 1}{Names(AIType.Float)}");
                    break;
                case AINodeType.RandomSelector:
                    for (int k = 0; k < 8; k++)
                    {
                        random += 0x9e3779b9;
                        float at = BitConverter.UInt32BitsToSingle(random >> 9 | 0x3f800000) - 1, sum = 0, from = 0;
                        var w = links.Select(l => (float?)l.Condition!.Value ?? 0).ToList(); foreach (float x in w) sum += x;
                        if (sum == 0) { w = w.Select(_ => 1f).ToList(); sum = w.Count; }
                        int chosen = links.Count - 1;
                        for (int j = 0; j < w.Count; j++) { float to = from + w[j] / sum; if (!(at < from) && !(to <= at)) { chosen = j; break; } from = to; }
                        L($"selects {chosen}{Names(AIType.Float)}");
                    }
                    break;
            }
        }
    }
}
