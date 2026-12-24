using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;
using MSysROMSharp.Links;

/// <summary>Compares the links of effects and sounds with what the exe makes of them (tools/LinkFiles/linkexe.py).</summary>
static class LinkCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    /// <summary>Of one that is no number (NaN) only that, not which one.</summary>
    static string Number(float f) => float.IsNaN(f) ? "nan" : Bits(f).ToString("x8");
    static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);

    /// <summary>--links romfs [a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("LinkReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0; var seen = new ConcurrentDictionary<ulong, byte>(); var kinds = new ConcurrentDictionary<string, int>();
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        void Check(string kind, string name, Func<string> text)
        {
            if (only != null) { if (name == only) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine($"{name}\n{text()}"); } return; }
            ulong key = Key(name); if (!seen.TryAdd(key, 0)) return; kinds.AddOrUpdate(kind, 1, (_, n) => n + 1);
            try { if (!reference.TryGetValue(key, out ulong want)) Say($"{name} is not in the reference"); else if (Key(text()) != want) Say($"{name} differs"); }
            catch (Exception e) { Say($"{name} {e}"); }
        }
        var tables = sys.LinkProperties; foreach (var t in tables.Tables) Check("tables", "table " + t.Path, () => string.Join('\n', t.Properties.Select(Text))); foreach (var l in tables.Lists) Check("lists", "list " + l.Path, () => string.Join('\n', l.Properties.Select(Text)));
        foreach (var file in new[] { sys.LoadEffectLinks(), sys.LoadSoundLinks() })
        {
            string k = file.Kind == LinkKind.Effect ? "E" : "S"; Check("files", "file " + k, () => string.Join('\n', Lines(file)));
            Check("searches", "finds " + k, () => string.Join('\n', Finds(file)));
            Parallel.ForEach(file.Users.Distinct().Index(), Threads, u => Check(k == "E" ? "users of effects" : "users of sounds", $"{k} {u.Item.NameHash:x8}", () => string.Join('\n', new User(tables, file, u.Item.NameHash).Lines())));
        }
        if (only != null) return 0; if (seen.Count != reference.Count) Say($"{reference.Count - seen.Count} of the reference were not found");
        Console.WriteLine($"{seen.Count - bad}/{reference.Count} as in the exe: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}"); return bad == 0 ? 0 : 1;
    }

    /// <summary>--link-cases romfs: made-up and broken files (tools/LinkFiles/linkcases.py). [the name of a case] prints its text, the part of the exe first.</summary>
    public static int Cases(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 && args[2] != "" ? args[2] : null; using var z = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 ? args[3] : Here("LinkCases-1.2.1.bin.gz")), CompressionMode.Decompress));
        byte[] Part() => z.ReadBytes(z.ReadInt32()); string Word() => Encoding.UTF8.GetString(Part()); int count = z.ReadInt32(), bad = 0, strict = 0, lenient = 0; var tables = sys.LinkProperties; var kinds = new ConcurrentDictionary<string, int>();
        var cases = Enumerable.Range(0, count).Select(_ => (Name: Word(), Hashes: System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Part()).ToArray(), File: Part(), Parts: Enumerable.Range(0, z.ReadInt32()).Select(_ => Word()).ToArray())).ToList();
        Parallel.ForEach(cases.Where(c => only == null || c.Name == only), Threads, c =>
        {
            string why = ""; string Try(Func<string> f) { try { return f(); } catch (ResourceLoadException e) { why = e.Message; return "refused"; } catch (Exception e) { return e.ToString(); } }
            LinkFile? file = null; string opened = Try(() => { file = new LinkFile(c.File, c.Name[0] == 'E' ? LinkKind.Effect : LinkKind.Sound, tables.Global); return "ok"; }); bool broken = c.Name.Contains("broken"); string kind = broken ? "broken" : "made up";
            // a file is read as a whole here: what is wrong with one of its users is wrong with the file
            string[] here = opened != "ok" ? [opened] : [Try(() => string.Join('\n', Lines(file!))), Try(() => string.Join('\n', Finds(file!))), .. c.Hashes.Select(h => Try(() => string.Join('\n', new User(tables, file!, h).Lines(3))))];
            if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(string.Join("\n----\n", c.Parts) + "\n==== here\n" + string.Join("\n----\n", here) + "\n" + why); return; }
            bool refused = c.Parts.Any(p => p is "refused" or "nothing"); kinds.AddOrUpdate(kind + (refused ? " refused" : ""), 1, (_, n) => n + 1);
            if (opened == "refused" ? refused : here.SequenceEqual(c.Parts) || c.Parts is ["refused"] && here.Contains("refused")) return;
            if ((broken || why == "a name of a value is not in the table") && here.Contains("refused") && here.Zip(c.Parts).All(p => p.First == p.Second || p.First == "refused")) { Interlocked.Increment(ref strict); return; }
            if (broken && here.Zip(c.Parts).All(p => p.First == p.Second || p.Second == "refused")) { Interlocked.Increment(ref lenient); return; }
            if (Interlocked.Increment(ref bad) > 12) return; int i = 0; while (i < here.Length && i < c.Parts.Length && here[i] == c.Parts[i]) i++; string[] a = i < c.Parts.Length ? c.Parts[i].Split('\n') : [], b = i < here.Length ? here[i].Split('\n') : []; int k = 0; while (k < a.Length && k < b.Length && a[k] == b[k]) k++;
            string Cut(string[] l) => k >= l.Length ? "nothing" : l[k].Length > 500 ? l[k][..500] : l[k]; Console.WriteLine($"{c.Name} differs in part {i} of {c.Parts.Length}, line {k} {why}\n  the exe: {Cut(a)}\n  here:    {Cut(b)}");
        });
        if (only == null) Console.WriteLine($"{count - bad - strict - lenient}/{count} as in the exe{(strict > 0 ? $", {strict} are refused here, while the exe goes on with what it finds in the wrong place" : "")}{(lenient > 0 ? $", {lenient} only stop the exe" : "")}: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}"); return bad == 0 ? 0 : 1;
    }

    static IEnumerable<string> Finds(LinkFile file) => file.Hashes.SelectMany(h => new[] { h - 1, h, h + 1 }).Append(0u).Append(uint.MaxValue).Distinct().Order().Select(h => $"{h:x8} {file.FindUser(h)?.FileOffset ?? 0:x}");

    static string Text(LinkProperty? p) => p == null ? "-" : $"{p.Name} {(int)p.Type}" + p.Type switch
    {
        LinkPropertyType.Enum => $" {p.Entries.Count}{string.Concat(p.Entries.Select(e => $" {e.Name}={e.Value}"))}", LinkPropertyType.F32 => $" {Bits(p.FloatMin):x8} {Bits(p.FloatMax):x8}", _ => $" {p.IntMin:x8} {p.IntMax:x8}",
    };
    static string Text(LinkParamDefinition d) => $"{d.Name} {(int)d.Type} " + (d.Type == LinkParamType.String ? d.StringDefault : d.Type == LinkParamType.Float ? Bits(d.FloatDefault).ToString("x8") : d.IntDefault.ToString("x8"));
    static string Text(LinkCondition? c) => c == null ? "-" : (int)c.ContainerType switch
    {
        0 => $"0 {(int)c.PropertyType} {(int)c.CompareType} {(c.IsSolved ? 1 : 0)} {(c.IsGlobal ? 1 : 0)} {c.GlobalValue} {c.Value:x8}{(c.PropertyType == LinkPropertyType.Enum ? " " + c.ValueName : "")}", 1 or 2 => $"{(int)c.ContainerType} {Bits(c.Weight):x8}",
        3 => $"3 {Bits(c.Min):x8} {Bits(c.Max):x8} {(int)c.MinCurve} {(int)c.MaxCurve}", _ => $"4 {(c.ContinuesOnFade ? 1 : 0)}",
    };

    static IEnumerable<string> Lines(LinkFile f)
    {
        var t = f.Parameters; yield return $"{f.DataSize} {f.Version}"; yield return $"own {t.FirstCustomUser} {t.FirstCustomAsset}";
        foreach (var (n, l) in new[] { ("user", t.User), ("asset", t.Asset), ("trigger", t.Trigger) }) foreach (var d in l) yield return $"{n} {Text(d)}";
        if (f.GlobalProperties is { } g) for (int i = 0; i < g.Properties.Count; i++) yield return "global " + Text(g.Global(i));
        foreach (string s in f.LocalPropertyNames) yield return "local " + s; foreach (string s in f.LocalEnumNames) yield return "value " + s; foreach (var (o, c) in f.AllConditions) yield return $"{o:x} {Text(c)}";
    }

    /// <summary>The same numbers here and in linkexe.py.</summary>
    sealed class Chance(uint seed)
    {
        uint _x = seed | 1;
        public uint Next() { _x ^= _x << 13; _x ^= _x >> 17; return _x ^= _x << 5; }
        public uint Value(LinkProperty? p, List<uint> pool)
        {
            uint r = Next(); if (p == null) return 0; if (p.Type == 0 && p.Entries.Count > 0 && (r & 3) != 0) return (uint)p.Entries[(int)((r >> 8) % p.Entries.Count)].Value; if (p.Type == LinkPropertyType.BoolReference) return r >> 8 & 1;
            if ((r & 4) != 0 && pool.Count > 0) return pool[(int)((r >> 8) % pool.Count)] + ((r >> 4 & 3) == 0 ? 1u : 0);
            return p.Type is LinkPropertyType.F32 or LinkPropertyType.F32Reference ? Bits((r >> 8) % 4000 / 16f - 50) : (r >> 8) % 200 - 20;
        }
    }

    sealed class User
    {
        readonly LinkFile _f; readonly LinkUser _u; readonly LinkResource _r; readonly uint _hash; readonly List<LinkProperty> _d = []; readonly List<string> _slots = []; readonly List<LinkEntry> _marked = [];
        public User(LinkPropertyTables tables, LinkFile f, uint hash)
        {
            _f = f; _hash = hash; int number = Array.IndexOf([.. f.Hashes], hash); number = Math.Max(number, 0); _u = f.FindUser(hash) ?? f.Empty; var all = tables.Tables.OrderBy(t => t.Path, StringComparer.Ordinal).SelectMany(t => t.Properties).OfType<LinkProperty>().ToArray(); var have = new HashSet<string>();
            List<LinkProperty> Named(string n) => [.. all.Where(p => p.Name == n)];
            void Add(string n, bool make)
            {
                if (have.Contains(n)) return; var l = Named(n); if (l.Count > 0) { have.Add(n); _d.Add(l[number % l.Count]); }
                else if (make && number % 7 != 3) { have.Add(n); _d.Add(new(n, (LinkPropertyType)(3 + Crc32.Compute(n) % 3))); }
            }
            Add(all[number % all.Length].Name, false); foreach (string n in _u.PropertyNames.Reverse()) Add(n, true);
            foreach (var e in _u.Entries) if (!e.IsContainer && Mark(e.AssetName) is { } m) { _marked.Add(e); Add(m, false); }
            if (_u.PropertyNames.Count > 0 && number % 3 == 0 && Named(_u.PropertyNames[0]) is { Count: > 1 } two) _d.Add(two[(number + 1) % two.Count]);
            foreach (string s in _u.ActionSlots.Select(s => s.Name).Concat(_u.Entries.Where(e => e.Container is { IsByAction: true, Type: LinkContainerType.Switch }).Select(e => e.Container!.PropertyName))) if (!_slots.Contains(s)) _slots.Add(s);
            if (_slots.Count > 0 && hash % 4 == 0) _slots.RemoveAt(_slots.Count - 1); _r = new LinkResource(f, _u, _d);
        }
        static string? Mark(string n) => n.IndexOf('[') is var i and >= 0 && n.IndexOf(']', i) is var k and >= 0 ? n[(i + 1)..k] : null;

        string Raw(LinkValue v, LinkParamType type) => type == LinkParamType.String ? _f.Text(v) : type != LinkParamType.Float || v.Kind == LinkValueKind.Direct ? _f.Direct(v).ToString("x8") : v.Raw.ToString("x8");
        string Overwrite(LinkParams? p) => p == null ? "-" : $"{p.Mask:x}{string.Concat(Enumerable.Range(0, p.Definitions.Count).Where(i => p[i] != null).Select(i => $" {i}={Raw(p[i]!.Value, p.Definitions[i].Type)}"))}";
        static string Value(LinkParams p, int i)
        {
            var type = p.Definitions[i].Type; if (type == LinkParamType.String) return p.GetString(i); if (type == LinkParamType.Bool) return p.GetBool(i) ? "00000001" : "00000000"; if (type != LinkParamType.Float) return p.GetInt(i).ToString("x8"); if (p.GetConstantFloat(i) is { } f) return Bits(f).ToString("x8");
            if (p.GetCurve(i) is { } c) return $"curve({c.Type} {(c.IsGlobal ? 1 : 0)} {c.PropertyName} {c.UsedFlag} {c.PropertyIndex}{string.Concat(c.Points.Select(q => $" {Bits(q.X):x8} {Bits(q.Y):x8}"))})"; if (p.GetRandom(i) is not { } r) return $"kind{(int)p[i]!.Value.Kind}"; return $"random{(int)p[i]!.Value.Kind}({Bits(r.Min):x8} {Bits(r.Max):x8})";
        }

        public List<string> Lines(int rounds = 6)
        {
            var o = new List<string> { "properties " + string.Join(' ', _u.PropertyNames), "defined " + string.Join(' ', _d.Select(d => $"{d.Name}:{(int)d.Type}")), "slots " + string.Join(' ', _slots), "places " + string.Join(' ', _f.LocalPropertyNames.Select((_, i) => _r.LocalPropertyIndex(i))) };
            o.Add($"counts {_u.GlobalPropertyCount} {_u.Entries.Count} {_u.AssetCount} {_u.RandomNoRepeatCount}"); o.Add("sorted " + string.Join(' ', _u.SortedEntries)); o.Add("user " + string.Join(' ', _f.Parameters.User.Select((d, i) => d.Type == LinkParamType.ArrangeGroups ? _u.GetParam(i).Raw.ToString("x8") : Raw(_u.GetParam(i), d.Type))));
            if (_f.Kind == LinkKind.Sound)
            {
                string Or0(string s) => s.Length == 0 ? "0" : s; o.Add($"sound {Or0(_u.GetString(0))}|{Or0(_u.GetString(1))}|{_u.GetInt(2)} {_u.GetInt(3)} {Bits(_u.GetFloat(4)):x8} {_u.GetInt(7) & 1} {Bits(_u.GetFloat(5)):x8}"); foreach (var g in _u.ArrangeGroups) o.Add($"group {g.Name} {g.Limit} {g.Method} {g.Flag}");
            }
            int shown = 0;
            foreach (var e in _u.Entries)
            {
                o.Add($"entry {e.Index} {e.Name} {e.AssetIndex} {e.Flags:x} {e.RepeatCount} {e.ParentIndex} {e.Guid:x8} {e.NameHash:x8} {_r.SolvedValue(e.Index)} {Text(e.Condition)}");
                if (e.Params is { } p) o.Add($"asset {p.Mask:x}{string.Concat(p.Definitions.Select((_, i) => i).Where(i => p[i] != null || e.Index < 2).Select(i => $" {i}={Value(p, i)}"))} called {e.AssetName}");
                else if (e.Container is not { } c) o.Add("nothing");
                else
                {
                    string l = $"box {(int)c.Type} {c.PropertyFlag} {(c.IsEndless ? 1 : 0)} {c.First} {c.Last}"; if (c.ChoosesByProperty) l += $" {c.PropertyName} {c.WatchPropertyId} {c.PropertyIndex} {(c.IsGlobal ? 1 : 0)} {(c.IsByAction ? 1 : 0)}";
                    else if (c.Grid is { } g)
                    {
                        var v = _r.SolvedValues(g); int n1 = g.Values(0).Length, n2 = g.Values(1).Length;
                        l += $" {g.PropertyNames[0]} {g.PropertyNames[1]} {g.PropertyIndices[0]} {g.PropertyIndices[1]} {(g.IsGlobal(0) ? 1 : 0) + (g.IsGlobal(1) ? 2 : 0)} {n1} {n2}|{string.Join(' ', g.Values(0).Select((w, i) => g.IsGlobal(0) ? (int)w : v[i]).Concat(g.Values(1).Select((w, i) => g.IsGlobal(1) ? (int)w : v[n1 + i])))}|{string.Join(' ', from i in Enumerable.Range(0, n1) from k in Enumerable.Range(0, n2) select g.Entry(i, k))}";
                    }
                    o.Add(l);
                }
                shown++;
            }
            if (_u.FindEntry("nothing like it") != null) o.Add("found something"); o.Add("found " + string.Join(' ', _u.Entries.Take(60).Select(e => _u.FindEntry(e.Name)?.Index ?? -1)));
            int at = 0; foreach (var s in _u.ActionSlots) { o.Add($"slot {s.Name} {s.FirstAction} {s.FirstAction + s.Actions.Count - 1}"); at += s.Actions.Count; }
            foreach (var a in _u.Actions) o.Add($"action {a.Name} {(a.IsPrefix ? 1 : 0)} {a.FirstTrigger} {a.FirstTrigger + a.Triggers.Count - 1} {(a.Triggers.Any(t => t.GoesByFrame) ? 1 : 0)}");
            foreach (var t in _u.ActionTriggers) o.Add($"on {t.Guid:x8} {t.Target.Index} {(int)t.Flags:x} {t.OverwriteHash:x4} {t.StartFrame} {t.EndFrame} {t.PreviousAction ?? "-"} {Overwrite(t.Overwrite)}");
            foreach (var p in _u.Properties) o.Add($"property {p.Name} {(p.IsGlobal ? 1 : 0)} {p.FirstTrigger} {p.FirstTrigger + p.Triggers.Count - 1}");
            foreach (var t in _u.PropertyTriggers) o.Add($"when {t.Guid:x8} {t.Target.Index} {(int)t.Flags:x} {t.OverwriteHash:x4} {Overwrite(t.Overwrite)} {Text(t.Condition)}");
            foreach (var t in _u.AlwaysTriggers) o.Add($"always {t.Guid:x8} {t.Target.Index} {(int)t.Flags:x} {t.OverwriteHash:x4} {Overwrite(t.Overwrite)}");
            // what it does with some values
            var pool = new List<uint>(); var acts = new List<uint>(); var moving = new List<(LinkEntry Entry, int Param)>();
            void Words(LinkCondition? c) { if (c?.ContainerType == LinkContainerType.Switch) { pool.Add((uint)c.GlobalValue); pool.Add(c.Value); } else if (c?.ContainerType == LinkContainerType.Blend) { pool.Add(Bits(c.Min)); pool.Add(Bits(c.Max)); } }
            foreach (var e in _u.Entries) Words(e.Condition); foreach (var t in _u.PropertyTriggers) Words(t.Condition); foreach (var e in _u.Entries) if (e.Container is { IsByAction: true, Type: LinkContainerType.Switch } c) foreach (var k in c.Children) if (k.Condition is { } q) acts.Add((uint)q.GlobalValue);
            foreach (var e in _u.Entries) if (e.Params is { } p) for (int i = 0; i < p.Definitions.Count; i++) if (p.Definitions[i].Type == LinkParamType.Float && p[i] is { Kind: not LinkValueKind.Direct }) { moving.Add((e, i)); if (p.GetCurve(i) is { } c) pool.AddRange(c.Points.Select(x => Bits(x.X))); }
            var chance = new Chance(_hash); var globals = new uint[_f.GlobalProperties?.Properties.Count ?? 0]; var now = new LinkInstance(_r, globals); var system = new LinkSystem(0);
            for (int r = 0; r < rounds; r++)
            {
                system.SetState(_hash, (uint)r + 1, 0x9e3779b9, 0x12345678); for (int i = 0; i < globals.Length; i++) globals[i] = chance.Value(_f.GlobalProperties!.Global(i), pool); for (int i = 0; i < _d.Count; i++) now.Values[i] = chance.Value(_d[i], pool);
                foreach (string s in _slots) { uint c = chance.Next(); now.Actions[s] = (c & 3) == 0 ? null : acts.Count > 0 && (c & 4) != 0 ? acts[(int)((c >> 8) % acts.Count)] : c | 1; }
                foreach (var e in _u.Entries) if (e.Container != null) o.Add($"{r}.{e.Index} {string.Join(' ', now.Choose(e, system).Select(x => $"{x.Entry.Index}:{Bits(x.Share):x8}"))}");
                o.Add($"{r} triggers {string.Join(' ', _u.Properties.SelectMany(p => p.Triggers.Select((t, i) => (Number: p.FirstTrigger + i, On: now.IsTriggered(p, t)))).Where(t => t.On).Select(t => t.Number).Order())}");
                foreach (var (e, i) in moving) o.Add($"{r} {e.Index} {i} {Number(now.GetFloat(e.Params!, i, system))}");
                if (_f.Kind == LinkKind.Sound) foreach (var e in _marked) { int i = _d.FindIndex(d => d.Name == Mark(e.AssetName)); o.Add($"{r} sound {e.Index} {(i >= 0 && _d[i].Type == 0 && now.Values[i] >= _d[i].Entries.Count ? "!" : now.GetAssetName(e) is var n && (n.Length == 0 || n.StartsWith("@Blank")) ? "nothing" : n)}"); }
            }
            return o;
        }
    }
}
