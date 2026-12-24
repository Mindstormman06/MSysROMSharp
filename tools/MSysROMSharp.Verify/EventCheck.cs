using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Events;
using MSysROMSharp.FileSystem;

/// <summary>Compares event flows, cut infos and the settings of all events with what the exe makes of them (tools/EventFiles/eventexe.py).</summary>
static class EventCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hex(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static string Hex<T>(ReadOnlySpan<T> d) where T : unmanaged => Convert.ToHexStringLower(MemoryMarshal.AsBytes(d));
    static string Hex(Vector3 v) => Hex<Vector3>([v]);

    /// <summary>--events romfs [a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        string romfs = Path.GetFullPath(args[1]); var sys = ResourceSystem.OpenRomfs(romfs); string? only = args.Length > 2 ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("EventReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, steps = 0; var seen = new ConcurrentDictionary<ulong, byte>(); var kinds = new ConcurrentDictionary<string, int>();
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        void Check(string kind, string name, Func<string> text)
        {
            if (only != null) { if (name == only) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine($"{name}\n{text()}"); } return; }
            ulong key = Key(name); if (!seen.TryAdd(key, 0)) return; kinds.AddOrUpdate(kind, 1, (_, n) => n + 1);
            try { if (!reference.TryGetValue(key, out ulong want)) Say($"{name} is not in the reference"); else if (Key(text()) != want) Say($"{name} differs"); }
            catch (Exception e) { Say($"{name} {e}"); }
        }
        string[] In(string folder) => [.. Directory.GetFiles(Path.Combine(romfs, folder)).Select(p => Path.GetRelativePath(romfs, p).Replace('\\', '/')).Order()];
        var jobs = new List<Action>(); var flows = new ConcurrentDictionary<string, Lazy<EventFlowFile>>(); EventFlowFile Load(string path) => flows.GetOrAdd(path, p => new(() => sys.LoadEventFlow(p))).Value;
        foreach (var file in In("Event/EventFlow").Where(p => p.EndsWith(".bfevfl.zs")))
            jobs.Add(() =>
            {
                string path = file[..^3], name = path[16..^7]; var f = Load(path); Check("flow files", path, () => Text(f));
                if (f.Flowchart is { } c) Check("files with every entry point", "alone " + name, () => string.Join('\n', Enumerable.Range(0, c.EntryPointNames.Count).Select(i => c.EntryPointNames[i]).Select(e => $"start {e}\n{Text(new FlowchartSet([c]), c.Name, e, 60, null, ref steps)}")));
            });
        foreach (var file in In("Event/CutInfo")) jobs.Add(() => { var c = sys.LoadCutInfo(file[..^3]); Check("cut infos", file[..^3], () => c.Cuts.Count == 0 ? "nothing" : Text(c, c.Cuts.Select(x => x.Frame))); });
        foreach (var e in sys.Events.Events)
            jobs.Add(() =>
            {
                Check("settings", "setting " + e.Name, () => Text(sys, e)); if (e.FileType != EventFileType.Flowchart || e.FlowchartName.Length == 0 || e.AnalyzedRow == null) return;
                var paths = e.FlowchartNames.Select(sys.Events.GetFilePath).ToArray();
                Check("events", $"event {e.FlowchartName}:{e.EntryPointName} {string.Join(' ', paths.Select(p => p[16..^7]))}", () => Text(sys.LoadEventFlowcharts(e), e.FlowchartName, e.EntryPointName, 400, null, ref steps));
            });
        Parallel.ForEach(Partitioner.Create(jobs, true), Threads, j => j()); if (only != null) return 0;
        if (seen.Count != reference.Count) Say($"{reference.Count - seen.Count} of the reference were not found");
        Console.WriteLine($"{seen.Count - bad}/{reference.Count} as in the exe: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}; {steps} steps of events");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>--event-cases [file]: files and values that the game does not have (tools/EventFiles/eventcases.py)</summary>
    public static int Cases(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("EventCases-1.2.1.bin.gz")), CompressionMode.Decompress); using var r = new BinaryReader(z);
        int count = r.ReadInt32(), bad = 0, steps = 0; byte[] Bytes() => r.ReadBytes(r.ReadInt32()); string Str() => Encoding.UTF8.GetString(Bytes()); var kinds = new ConcurrentDictionary<string, int>();
        IEnumerable<(string Name, string How, byte[] File, string Text)> All() { for (int i = 0; i < count; i++) yield return (Str(), Str(), Bytes(), Str()); }
        Parallel.ForEach(Partitioner.Create(All(), EnumerablePartitionerOptions.NoBuffering), Threads, c =>
        {
            string text, why = "", kind = c.Name.Split(' ')[0]; float F(string s) => BitConverter.UInt32BitsToSingle(Convert.ToUInt32(s, 16));
            try
            {
                text = kind switch
                {
                    "file" or "line" => Text(new EventFlowFile(c.File), false),
                    "event" => Event(c.How.Split('\n'), c.File, ref steps),
                    "cut" => new CutInfoFile(c.File) is var f ? Text(f, c.How.Split(' ').Select(F), new()) : "",
                    "time" => new EventFlowFile(c.File).Timeline is { } l ? "at " + string.Join(' ', c.How.Split(' ').Select(t => l.GetCutIndex(F(t)))) : "",
                    _ => "unknown"
                };
            }
            catch (ResourceLoadException e) { text = "refused"; why = e.Message; }
            catch (Exception e) { text = e.ToString(); }
            kinds.AddOrUpdate(kind + c.Text switch { "refused" => " refused", "outside" => " by chance", _ => " read" }, 1, (_, n) => n + 1);
            if (text == (c.Text == "outside" ? "refused" : c.Text) || Interlocked.Increment(ref bad) > 8) return;
            var (x, y) = (text.Split('\n'), c.Text.Split('\n')); int at = 0; while (at < Math.Min(x.Length, y.Length) - 1 && x[at] == y[at]) at++;
            lock (kinds) Console.WriteLine($"{c.Name} {why}\n  here {string.Join("\n       ", x[at..].Take(3))}\n  exe  {string.Join("\n       ", y[at..].Take(2))}");
        });
        Console.WriteLine($"{count - bad}/{count} made-up cases as in the exe: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}; {steps} steps of events"); return bad == 0 ? 0 : 1;
    }

    static string Event(string[] how, byte[] files, ref int steps)
    {
        var flows = new List<Flowchart>(); for (int at = 0; at < files.Length;) { int n = BitConverter.ToInt32(files, at); flows.Add(new EventFlowFile(files.AsMemory(at + 4, n)).Flowchart!); at += 4 + n; }
        var given = how[2] == "0" ? null : how[3..].Select(l => l.Split('\t')).Select(g => KeyValuePair.Create(g[0], (object)(g[1] switch
        {
            "0" => int.Parse(g[2]), "1" => g[2] == "1", "2" => BitConverter.UInt32BitsToSingle(uint.Parse(g[2])), "3" => g[2], "4" => g[2].ToCharArray(), _ => MemoryMarshal.Cast<byte, float>(Convert.FromHexString(g[2])).ToArray()
        }))).ToArray();
        return Text(new FlowchartSet(flows), how[0], how[1], 60, given, ref steps);
    }

    static string Text(ResourceSystem sys, EventSetting e)
    {
        string Files(IEnumerable<string> names) => string.Join(',', names.Select(sys.Events.GetFilePath));
        string flows; try { flows = Files(e.FlowchartNames); } catch (ResourceLoadException) { flows = "stops"; }
        return $"{(int)e.FileType}|{e.FlowchartName}|{e.EntryPointName}|{e.TimelineName}|{e.MovieTimelineName}|{e.MovieName}|{flows}|{Files(e.TimelineNames)}|{e.CutInfoPath}";
    }

    // ---- the lines of eventexe.py
    static string Text(EventParameters? p) => p == null ? "-" : string.Join(';', Enumerable.Range(0, p.Count).Select(i => $"{p.Names[i]}:{(int)p.GetType(i)}:" + p[i] switch
    {
        string s => s, int n => n.ToString(), bool b => b ? "1" : "0", float f => Hex(f), float[] v => Hex<float>(v), EventActorName a => $"{a.Name}/{a.InstanceName}", _ => "?"
    }).Prepend(p.Count.ToString()));

    static string Text(EventArguments a)
    {
        var all = a.Read(out bool? wait); return string.Join(';', all.Select(x => $"{x.Name}:{(int)x.Type}:" + x.Value switch
        {
            string s => s, int n => n.ToString(), bool b => b ? "1" : "0", float f => Hex(f), Vector3 v => Hex(v), _ => "?"
        }).Prepend(wait switch { null => "-", true => "1", _ => "0" }));
    }

    static string Text(EventVariables? v) => v == null ? "-" : string.Join(';', Enumerable.Range(0, v.Count).Select(i => $"{v.Names[i]}:{(int)v.GetType(i)}:" + v[i] switch
    {
        int n => n.ToString(), bool b => b ? "1" : "0", float f => Hex(f), int[] a => Hex<int>(a), float[] a => Hex<float>(a), _ => "?"
    }));

    static string Text(EventActor a) => $"actor {a.Name}|{a.InstanceName}|{a.ArgumentName}|{string.Join(',', a.Actions)}|{string.Join(',', a.Queries)}|{a.EntryPoint} {a.TrackCount} {Text(a.Parameters)}";

    static string Text(EventFlowFile f, bool run = true)
    {
        var o = new List<string> { $"file {f.FlowchartCount} {f.TimelineCount}" };
        if (f.Flowchart is { } c)
        {
            o.Add($"flowchart {c.Name} {c.Actors.Count} {c.ActionCount} {c.QueryCount} {c.Events.Count} {c.EntryPoints.Count}"); o.AddRange(c.Actors.Select(Text));
            for (int i = 0; i < c.Events.Count; i++)
            {
                var e = c.Events[i]; string s = $"event {i} {e.Name} {(int)e.Type} {Text(e.Parameters)}"; if (e.Type is FlowEventType.Action or FlowEventType.Switch) s += " " + Text(new EventArguments(e.Parameters));
                if (e.Type == FlowEventType.SubFlow) s += $" {e.SubFlowchart} {e.SubEntryPoint}";
                s += " >" + e.Type switch { FlowEventType.Action => $"{e.Actor}.{e.ActionOrQuery}>{e.Next}", FlowEventType.Switch => $"{e.Actor}.{e.ActionOrQuery}", FlowEventType.Fork => $"{string.Join(',', e.Branches)}+{e.Next}", FlowEventType.Join or FlowEventType.SubFlow => $"{e.Next}", _ => "?" };
                if (e.Type == FlowEventType.Switch) s += " " + string.Join(',', e.Cases.Select(x => $"{x.Value}:{x.Next}")); o.Add(s);
            }
            for (int i = 0; i < c.EntryPoints.Count; i++) { var e = c.EntryPoints[i]; o.Add($"entry {c.EntryPointNames[i]} {e.Event} {string.Join(',', e.SubFlowEvents)} {Text(e.Variables)}"); }
        }
        if (f.Timeline is { } t)
        {
            o.Add($"timeline {t.Name} {Hex(t.Duration)} {t.Actors.Count} {t.ActionCount} {t.Clips.Count} {t.Oneshots.Count} {t.SubTimelines.Count} {t.Cuts.Count}"); o.AddRange(t.Actors.Select(Text));
            o.AddRange(t.Clips.Select(c => $"clip {Hex(c.Start)} {Hex(c.Duration)} {c.Actor} {c.Action} {c.Track} {Text(c.Parameters)} {Text(new EventArguments(c.Parameters))}"));
            o.AddRange(t.Oneshots.Select(c => $"oneshot {Hex(c.Time)} {c.Actor} {c.Action} {Text(c.Parameters)} {Text(new EventArguments(c.Parameters))}"));
            o.AddRange(t.Triggers.Select(x => !run ? $"trigger {x.Clip} {(int)x.Type}" : t.Clips[x.Clip] is var c ? $"{x.Clip}.{(int)x.Type} {c.Actor}.{t.Actors[c.Actor].Actions[c.Action]}" : ""));
            o.AddRange(t.SubTimelines.Select(s => "sub " + s)); o.AddRange(t.Cuts.Select(c => $"cut {Hex(c.Start)} {c.Name} {Text(c.Parameters)}")); o.Add(Text(t.Parameters));
            o.Add("at " + string.Join(' ', new[] { 0f, -5, 1e6f }.Concat(t.Cuts.Take(40).SelectMany(c => new[] { c.Start, (float)(c.Start + .5) })).Select(t.GetCutIndex)));
        }
        return string.Join('\n', o);
    }

    /// <param name="before">What there is of earlier cuts, or null to look at each on its own.</param>
    static string Text(CutInfoFile f, IEnumerable<float> times, CutInfoPositions? before = null) => string.Join('\n', times.Select(t =>
    {
        var last = before ?? new(); return $"{Hex(t)}: " + string.Join(' ', f.GetCuts(t).SelectMany(c => c.Actors.Select((a, i) => (a, i))).Where(x => (x.a.Name, x.a.InstanceName) != ("A", "A"))
            .Select(x => (x.a, P: last.Take(x.i, x.a))).Select(x => $"{x.a.Name}/{x.a.InstanceName} {x.P.Length / 12} {Hex(x.P.Span)}"));
    }));

    /// <summary>What an event needs, then every event of a flowchart that can come up, one by one, with those that led there.</summary>
    static string Text(FlowchartSet set, string name, string entry, int most, IReadOnlyList<KeyValuePair<string, object>>? given, ref int steps)
    {
        var r = set.Build(name, entry, out var bindings); var o = new List<string> { $"result {(int)r.Type} {r.Flowchart}|{r.EntryPoint}" }; if (r.Type != FlowchartBuildResultType.Success) return $"result {(int)r.Type} {r.Flowchart}|{r.EntryPoint}";
        foreach (var f in bindings)
        {
            o.Add($"flow {f.Flowchart.Name} {(f.IsUsed ? 1 : 0)}");
            for (int i = 0; i < f.Actors.Count; i++) if (f.Actors[i] is var a && (a.IsUsed || a.Actions.Count + a.Queries.Count > 0)) o.Add($"actor {i} {(a.IsUsed ? 1 : 0)}|{string.Join(',', a.Actions)}|{string.Join(',', a.Queries)}");
        }
        var first = set.Find(name)!; var at = first.FindEntryPoint(entry)!; if (at.Event == FlowEvent.None) { o.Add("nothing"); return string.Join('\n', o); }
        int left = most; int Number(Flowchart f) { for (int i = 0; ; i++) if (ReferenceEquals(set.Flowcharts[i], f)) return i; } Frame(new EventStep(first, at.Event, null, at.Variables, given), 0); Interlocked.Add(ref steps, most - left); return string.Join('\n', o);

        void Frame(EventStep start, int depth)
        {
            var queue = new Queue<EventStep>([start]); var done = new HashSet<int>(); var calls = new List<EventStep>();
            while (queue.Count > 0 && left > 0)
            {
                var s = queue.Dequeue(); if (!done.Add(s.Event)) continue; left--; var e = s.Flowchart.GetEvent(s.Event); string line = $"{Number(s.Flowchart)} {s.Event} {(int)e.Type}";
                void Go(int to) { if (to != FlowEvent.None) queue.Enqueue(new(s.Flowchart, to, s.Caller, s.Variables, s.Given)); }
                switch (e.Type)
                {
                    case FlowEventType.Action or FlowEventType.Switch:
                        (Flowchart, int)? who; try { who = EventArguments.FindActor(s); } catch (ResourceLoadException) when (e.Actor >= s.Flowchart.Actors.Count) { line += " outside"; break; }
                        string what = who == null ? "" : s.Flowchart.GetAsked(e); if (who is var (w, k) && bindings[Number(w)].Actors[k] is var b && !(e.Type == FlowEventType.Action ? b.Actions : b.Queries).Contains(what)) { line += " stops"; break; }
                        line += who is var (f, a) ? $" {Number(f)}:{a}.{what}" : " nobody"; line += $" {Text(new EventArguments(s))} >";
                        int[] next = e.Type == FlowEventType.Action ? [e.Next] : who == null ? [] : [.. e.Cases.DistinctBy(c => c.Value).Select(c => c.Next)]; line += string.Join(',', next); foreach (int n in next) Go(n); break;
                    case FlowEventType.Fork:
                        line += $" >{string.Join(',', e.Branches)}+{e.Next}"; var fork = new EventStep(s.Flowchart, e.Next, s.Caller, s.Variables, s.Given); foreach (int n in e.Branches) queue.Enqueue(new(s.Flowchart, n, fork, s.Variables)); Go(e.Next); break;
                    case FlowEventType.Join: line += $" >{e.Next}"; Go(e.Next); break;
                    case FlowEventType.SubFlow:
                        if (s.Enter(set, out bool exists) is { } c) { line += $" {(c.Caller == s ? "call" : "tail")} {Number(c.Flowchart)} {c.Event}"; calls.Add(c); } else line += exists ? " empty" : " stuck";
                        if (!exists) break; line += $" >{e.Next}"; Go(e.Next); break;
                    default: line += " lost"; break;
                }
                o.Add(line);
            }
            foreach (var c in calls) if (depth < 10 && left > 0) { o.Add($"into {(c.Variables != null ? 1 : 0)}"); Frame(c, depth + 1); }
        }
    }
}
