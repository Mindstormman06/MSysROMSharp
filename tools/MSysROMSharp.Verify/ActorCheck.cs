using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Actor;
using MSysROMSharp.Archive;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Param;

/// <summary>
/// Compares ActorLoader with the exe. The references are made by tools/ActorSchema (reference.py, cases.py), which run the
/// exe's own code; this makes the same text from an <see cref="Actor"/>.
/// </summary>
static class ActorCheck
{
    const string DefaultRomfs = @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
    static string Here(string name, [System.Runtime.CompilerServices.CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    /// <summary>The text form of actorexe.py.</summary>
    static string Text(Actor a)
    {
        var t = new StringBuilder("made");
        for (int i = 0; i < a.Slots.Count; i++) if (a.Slots[i] is { } c) t.Append($"\n{i}={c.Slot} {c.Name} {c.Reference}");
        t.Append("\norder ").AppendJoin(' ', a.InitializeOrder.Select(c => c.Slot));
        t.Append("\nsteps ").AppendJoin(' ', a.InitializeSteps.Select(s => $"{s.Component.Slot}.{(s.Step is { } n ? n : "post")}"));
        foreach (var b in a.BlackboardTables) t.Append("\ntable ").Append(b);
        // The blackboard component loads its own document by name and class, then the tables. The exe side does not run the
        // AI component's postInitialize, which is where that one loads its document.
        var asked = a.Components.Where(c => c.Type.Loading is not (ComponentLoading.None or ComponentLoading.PostInitialize)).Where(c => c.Type.Loading != ComponentLoading.RawFile || c.Type.BlackboardTableType != null)
                .Select(c => c.Reference == "SystemBlackboard" ? ".engine__component__BlackboardInfo.bgyml" : c.Type.Loading == ComponentLoading.RawFile ? RuntimePath.Format(c.Reference) : c.FilePath!)
            .Concat(a.Components.SelectMany(c => c.GameParameters).Select(p => p.FilePath)).Concat(a.Slots[0] is { Reference: not "SystemBlackboard" } b0 && b0.Document?.Type.Name != "engine__component__BlackboardInfo" ? [] : a.BlackboardTables);
        foreach (var p in asked.Select(p => GeneralFormatPath.ToResourcePath(p) ?? "").Where(p => p.Length > 0).Distinct().OrderBy(Encoding.UTF8.GetBytes, ByteOrder.Instance)) t.Append("\nload ").Append(p);
        foreach (var p in a.Components.Where(c => c.Type.Loading == ComponentLoading.RawFile).Select(c => c.FilePath!).Distinct().OrderBy(Encoding.UTF8.GetBytes, ByteOrder.Instance)) t.Append("\nraw ").Append(p);
        foreach (var p in a.Components.SelectMany(c => c.GameParameters)) t.Append($"\nparam {p.Hash:x8} {p.Document?.ResourcePath ?? "-"}");
        return t.ToString();
    }

    /// <summary>The components whose postInitialize files.py can run alone. For the others only the steps before it count.</summary>
    static readonly HashSet<int> PostOk = [6, 9, 18, 25, 38, 43, 45, 48, 57, 61, 77, 84, 95, 121, 122, 129, 137, 138, 148, 162, 165];
    /// <summary>The slots files.py writes.</summary>
    static readonly HashSet<int> FileSlots = [.. PostOk, 130, 160, .. ActorFileTable.Default.Slots.Append(8)];
    /// <summary>How the first step to refuse the component's files ends, or null.</summary>
    static string? Refused(ActorComponent c) => c._refusedAt.Where(s => s.Step != null || PostOk.Contains(c.Slot)).OrderBy(s => s.Step ?? int.MaxValue).Select(s => s.Crash ? "stopped" : "refused").FirstOrDefault();
    /// <summary>The text form of files.py: the files that component parameters name.</summary>
    static string Files(Actor a) => string.Join('\n', a.Components.Where(c => FileSlots.Contains(c.Slot)).SelectMany<ActorComponent, string>(c => Refused(c) is { } how ? [$"{c.Slot} {how}"] : c.Files.Where(f => f.Member != "Modules[]").Select(f =>
            (f.Kind == ActorFileKind.Document && GeneralFormatPath.GetTypeName(f.FilePath) == null ? null : f.FilePath) is { } p && (f.Kind != ActorFileKind.Other || c.Slot == 2 || !p.EndsWith(".baev") || f.FileExists)
                ? $"{c.Slot} {(f.Step is { } n ? n : "post")} {(f.Kind == ActorFileKind.AI ? "ai " + f.Reference : p)}" : "").Where(l => l.Length > 0).Distinct().OrderBy(Encoding.UTF8.GetBytes, ByteOrder.Instance)));

    /// <summary>--actor-files-text [romfs] name...</summary>
    public static int PrintFiles(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var loader = new ActorLoader(ResourceSystem.OpenRomfs(a[1]));
        foreach (var n in a[2..]) Console.Write($"== {n}\n{Files(loader.Load(n))}\n");
        return 0;
    }

    sealed class ByteOrder : IComparer<byte[]>
    {
        public static readonly ByteOrder Instance = new();
        public int Compare(byte[]? a, byte[]? b) => a.AsSpan().SequenceCompareTo(b);
    }

    static string[] Names(ResourceSystem sys) => sys.Device.Enumerate("Pack/Actor", "*.pack.zs").Select(f => f[(f.LastIndexOf('/') + 1)..^8]).Order(StringComparer.Ordinal).ToArray();

    /// <summary>--actor-cases [romfs] [cases]: made-up actors and paths (tools/ActorSchema/cases.py).</summary>
    public static int Cases(string[] a)
    {
        var sys = ResourceSystem.OpenRomfs(a.Length > 1 ? a[1] : DefaultRomfs);
        using var r = new StreamReader(new GZipStream(File.OpenRead(a.Length > 2 ? a[2] : Here("ActorCases-1.2.1.txt.gz")), CompressionMode.Decompress));
        var lines = r.ReadToEnd().Split('\n');
        var fails = new ConcurrentBag<string>(); int paths = 0, made = 0, refused = 0;
        using var loaders = new ThreadLocal<ActorLoader>(() => new ActorLoader(sys));
        Parallel.ForEach(lines, line =>
        {
            var j = System.Text.Json.JsonDocument.Parse(line).RootElement;
            if (j.TryGetProperty("path", out var path))
            {
                Interlocked.Increment(ref paths);
                string want = Encoding.UTF8.GetString(j.GetProperty("out").GetBytesFromBase64()), got = RuntimePath.Format(path.GetString()!, j.GetProperty("size").GetInt32() - 1);
                if (want != got) fails.Add($"path '{path}' {j.GetProperty("size")}: '{got}', the exe '{want}'");
                return;
            }
            if (j.TryGetProperty("gamedata", out var gamedata))
            {
                Interlocked.Increment(ref paths);
                string want = Encoding.UTF8.GetString(j.GetProperty("out").GetBytesFromBase64()), got = RuntimePath.Cut(RuntimePath.GameData(gamedata.GetString()!), 255);
                if (want != got) fails.Add($"game data '{gamedata}': '{got}', the exe '{want}'");
                return;
            }
            string name = j.GetProperty("name").GetString()!, text = j.GetProperty("text").GetString()!;
            try
            {
                var x = loaders.Value!.Load(name, LoadCases.Sarc(j.GetProperty("files").EnumerateObject().ToDictionary(f => f.Name, f => Convert.FromHexString(f.Value.GetString()!))));
                // The exe side answers for the components' own checks, so an actor it makes may still have refusals here, but none about slots.
                bool slots = x.Refusals.Any(s => s.Contains("both want slot"));
                if (text.StartsWith("made")) { Interlocked.Increment(ref made); if (slots || !Same(text, Text(x))) fails.Add($"{name}: {Difference(text, Text(x))}{(slots ? " refused here" : "")}"); }
                else if (text.StartsWith("refused")) { Interlocked.Increment(ref refused); if (x.Refusals.Count == 0) fails.Add($"{name}: refused by the exe only"); }
                else fails.Add($"{name}: {text.Split('\n')[0]}");
            }
            catch (Exception e) { fails.Add($"{name}: {e.GetType().Name} {e.Message}"); }
        });
        if (a.Length > 3) File.WriteAllLines(a[3], fails.Order());
        foreach (var f in fails.Order().Take(20)) Console.WriteLine("  FAIL " + f);
        Console.WriteLine($"== actor cases: {lines.Length - fails.Count}/{lines.Length} as in the exe ({paths} paths, {made} actors made, {refused} refused)");
        return fails.IsEmpty ? 0 : 1;
    }

    static bool Same(string want, string got) => want.Contains('\n') ? want == got : want == "made " + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(got)))[..16];

    static string Difference(string want, string got)
    {
        if (!want.Contains('\n')) return "other text (cases.py with \"text\" writes the exe's)";
        string[] w = want.Split('\n'), g = got.Split('\n');
        if (Environment.GetEnvironmentVariable("ACTOR_DIFF") != null) return "only exe: " + string.Join(" | ", w.Except(g)) + "   only here: " + string.Join(" | ", g.Except(w)) + $"   lines {w.Length}/{g.Length}";
        for (int i = 0; i < Math.Max(w.Length, g.Length); i++)
            if (w.ElementAtOrDefault(i) != g.ElementAtOrDefault(i)) return $"line {i}: '{g.ElementAtOrDefault(i)}', the exe '{w.ElementAtOrDefault(i)}'";
        return "same text";
    }

    /// <summary>--actor-text [romfs] name...</summary>
    public static int Print(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var loader = new ActorLoader(ResourceSystem.OpenRomfs(a[1]));
        foreach (var n in a[2..]) { var x = loader.Load(n); Console.WriteLine(Text(x)); foreach (var r in x.Refusals) Console.WriteLine("refusal " + r); }
        return 0;
    }

    /// <summary>--actor-file-cases [cases]: made-up parameters of one component (tools/ActorSchema/files.py --cases).</summary>
    public static int FileCases(string[] a)
    {
        var sys = new ResourceSystem(new ArchiveDevice(LoadCases.Sarc(new Dictionary<string, byte[]>()), "none"));       // nothing but the files of the case
        using var r = new StreamReader(new GZipStream(File.OpenRead(a.Length > 1 ? a[1] : Here("ActorFileCases-1.2.1.txt.gz")), CompressionMode.Decompress));
        var lines = r.ReadToEnd().Split('\n');
        var fails = new ConcurrentBag<string>(); int refused = 0;
        using var loaders = new ThreadLocal<ActorLoader>(() => new ActorLoader(sys));
        Parallel.For(0, lines.Length, i =>
        {
            var j = System.Text.Json.JsonDocument.Parse(lines[i]).RootElement;
            string want = j.GetProperty("text").GetString()!, slot = j.GetProperty("slot").ToString();
            if (want.EndsWith("refused")) Interlocked.Increment(ref refused);
            try
            {
                var x = loaders.Value!.Load("Case", LoadCases.Sarc(j.GetProperty("files").EnumerateObject().ToDictionary(f => f.Name,
                    f => f.Name.EndsWith(".ainb") ? new byte[0x100] /* an AI file with nothing in it */ : Convert.FromHexString(f.Value.GetString()!))));
                string got = string.Join('\n', Files(x).Split('\n').Where(l => l.StartsWith(slot + " ")));
                if (want != got) fails.Add($"{slot} case {i}: {Difference(want + "\n", got + "\n")}{string.Concat(x.Refusals.Select(s => $"\n       {s}"))}");
            }
            catch (Exception e) { fails.Add($"{slot} case {i}: {e.GetType().Name} {e.Message}"); }
        });
        foreach (var f in fails.Order().Take(a.Length > 2 ? int.Parse(a[2]) : 20)) Console.WriteLine("  FAIL " + f);
        Console.WriteLine($"== actor file cases: {lines.Length - fails.Count}/{lines.Length} as in the exe ({refused} refused)");
        return fails.IsEmpty ? 0 : 1;
    }

    /// <summary>--actor-files [romfs] [reference]: the files that component parameters name, for every actor of the romfs.</summary>
    public static int RunFiles(string[] a)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var sys = ResourceSystem.OpenRomfs(a.Length > 1 ? a[1] : DefaultRomfs);
        var reference = File.ReadAllBytes(a.Length > 2 ? a[2] : Here("ActorFilesReference-1.2.1.bin"));
        var names = Names(sys);
        if (!SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', names))).AsSpan().SequenceEqual(reference.AsSpan(0, 32)))
        {
            Console.WriteLine("== actor files: the reference was made from a romfs with other files");
            return 1;
        }
        var fails = new ConcurrentBag<string>(); var missing = new ConcurrentDictionary<string, string>(); int ok = 0, files = 0, sequences = 0, events = 0; var models = new ConcurrentDictionary<string, byte>();
        using var loaders = new ThreadLocal<ActorLoader>(() => new ActorLoader(sys));
        Parallel.For(0, names.Length, i =>
        {
            try
            {
                var x = loaders.Value!.Load(names[i]);
                Interlocked.Add(ref files, x.Components.Sum(c => c.Files.Count));
                // these are read only when asked for: every one has to open
                Interlocked.Add(ref sequences, x.Components.Count(c => c.AS != null));
                Interlocked.Add(ref events, x.Components.Sum(c => c.Files.Count(f => f.AnimationEvents != null)));
                foreach (var c in x.Components) foreach (var f in c.Files)
                    if (f.FileExists && f.FilePath.EndsWith(".bfres") && models.TryAdd(f.FilePath, 0))
                    {
                        // ModelComponent wants the model that the file is named after
                        var m = f.Model!; string name = f.FilePath[(f.FilePath[..^6].LastIndexOf('.') + 1)..^6];
                        if (c.Slot == 2 && name != "anim" && m.FindModel(name) == null) fails.Add($"{names[i]}: {f.FilePath} has no model {name}");
                    }
                foreach (var c in x.Components) foreach (var f in c.Files) if (!f.FileExists) missing.TryAdd(f.FilePath, names[i]);
                if (SHA256.HashData(Encoding.UTF8.GetBytes(Files(x))).AsSpan(0, 8).SequenceEqual(reference.AsSpan(32 + 8 * i, 8))) Interlocked.Increment(ref ok);
                else fails.Add(names[i]);
            }
            catch (Exception e) { fails.Add($"{names[i]}: {e.GetType().Name} {e.Message}"); }
        });
        foreach (var f in fails.Order().Take(20)) Console.WriteLine("  FAIL " + f);
        foreach (var g in missing.GroupBy(f => f.Key[..(f.Key.IndexOf('/') + 1)] + "*" + f.Key[f.Key.LastIndexOf('.')..]).OrderBy(g => g.Key)) Console.WriteLine($"  not there: {g.Count()} {g.Key}, e.g. {g.Min(f => f.Key)}");
        Console.WriteLine($"== actor files: {ok}/{names.Length} actors as in the exe, {files} files, {sequences} animation sequences and {events} animation event files opened, {models.Count} different model files opened ({sw.Elapsed.TotalSeconds:F1}s)");
        return fails.IsEmpty ? 0 : 1;
    }

    /// <summary>--actors [romfs] [reference]: every actor of the romfs.</summary>
    public static int Run(string[] a)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var sys = ResourceSystem.OpenRomfs(a.Length > 1 ? a[1] : DefaultRomfs);
        var reference = File.ReadAllBytes(a.Length > 2 ? a[2] : Here("ActorReference-1.2.1.bin"));
        var names = Names(sys);
        Console.WriteLine($"== actors: {names.Length} packs");
        if (!SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', names))).AsSpan().SequenceEqual(reference.AsSpan(0, 32)))
        {
            Console.WriteLine("  the reference was made from a romfs with other files");
            return 1;
        }
        var fails = new ConcurrentBag<string>(); var refused = new ConcurrentBag<string>(); var missing = new ConcurrentDictionary<string, string>(); int ok = 0, components = 0, noDocument = 0;
        using var loaders = new ThreadLocal<ActorLoader>(() => new ActorLoader(sys));
        Parallel.For(0, names.Length, i =>
        {
            try
            {
                var x = loaders.Value!.Load(names[i]);
                Interlocked.Add(ref components, x.Components.Count);
                foreach (var r in x.Refusals) refused.Add($"{names[i]}: {r}");
                foreach (var c in x.Components) if (c.FilePath != null && !c.FileExists) { Interlocked.Increment(ref noDocument); missing.TryAdd(c.FilePath, names[i]); if (c.Type.MissingDocument != DocumentRule.Accept) refused.Add($"{names[i]}: no file for {c}"); }
                if (SHA256.HashData(Encoding.UTF8.GetBytes(Text(x))).AsSpan(0, 8).SequenceEqual(reference.AsSpan(32 + 8 * i, 8))) Interlocked.Increment(ref ok);
                else fails.Add($"{names[i]}: differs from the exe");
            }
            catch (Exception e) { fails.Add($"{names[i]}: {e.GetType().Name} {e.Message}"); }
        });
        // A missing file that is in one of the shared packs may be one that the game has loaded already.
        foreach (var pack in sys.Device.Enumerate("Pack", "*.pack.zs"))
            foreach (var e in sys.OpenArchive(pack[..^3]).Entries)
                if (e.Name != null && missing.TryGetValue(e.Name, out var user)) Console.WriteLine($"  note: {e.Name}, missing for {user}, is in {pack}");
        Console.WriteLine($"  {missing.Count} different files missing");
        foreach (var f in fails.Order().Take(20)) Console.WriteLine("  FAIL " + f);
        foreach (var f in refused.Order().Take(20)) Console.WriteLine("  the game would not make " + f);
        Console.WriteLine($"  {ok}/{names.Length} as in the exe, {components} components, {noDocument} files missing that the game does without, {refused.Select(r => r.Split(':')[0]).Distinct().Count()} actors refused ({sw.Elapsed.TotalSeconds:F1}s)");
        return fails.IsEmpty ? 0 : 1;
    }
}
