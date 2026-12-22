using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Param;

/// <summary>
/// General-format parameters against the TotK 1.2.1 exe.
/// <list type="bullet">
/// <item><c>--params &lt;romfs&gt; [reference.bin]</c> resolves every .bgyml of a romfs (loose and in packs) and compares what each
/// member reads as with what the exe's own getters return (tools/ParamSchema/ppref.py).</item>
/// <item><c>--params-text &lt;romfs&gt; &lt;resource path&gt;</c> prints one document in the text form that is compared.</item>
/// <item><c>--param-cases [cases.txt.gz]</c> replays the documents tools/ParamSchema/ppcases.py made up (every inheritance mode, "$type",
/// sub-paths, refused values, wrong node types).</item>
/// </list>
/// </summary>
static class ParamCheck
{
    private const string DefaultRomfs = @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
    private static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    // ---------------------------------------------------------------- the text form: every member, in the exe's order
    // "=" after a member's name if a file sets it, "~" if it is a default. In a list or map with defaults, "~" stands before
    // an entry the file lacks and "!" before one the game refuses.

    public static string Text(GeneralFormatDocument doc) { var sb = new StringBuilder(); Write(sb, doc.Root); return sb.ToString(); }

    /// <summary>MergedWithDefaults must say the same as the objects it is made from: both in the text form without "~" and "!".</summary>
    static bool TreeAgrees(GeneralFormatDocument doc)
    {
        StringBuilder a = new(), b = new();
        Write(a, doc.Root, signs: false);
        WriteTree(b, doc.MergedWithDefaults, doc.Type);
        return a.Equals(b);
    }

    static void WriteTree(StringBuilder sb, ByamlNode n, ParamType declared)
    {
        var type = n["$type"] is { } t ? ParamSchema.Default.Find((string)t.Value!)! : declared;
        if (n.AsDictionary.Count != type.Values.Count + type.Composites.Count + (type == declared ? 0 : 1)) sb.Append("wrong number of members");
        sb.Append(type.Name).Append('(');
        foreach (var m in type.Values) { sb.Append(m.Name).Append('='); Value(sb, n[m.Name]!, m.ValueType!); sb.Append(';'); }
        foreach (var m in type.Composites)
        {
            var c = n[m.Name]!;
            sb.Append(m.Name).Append('=');
            void Item(ByamlNode x) { if (m.ElementType != null) WriteTree(sb, x, m.ElementType); else Value(sb, x, m.ValueType!); }
            void Items(char open, IEnumerable<(string Name, ByamlNode Node)> items, char close)
            {
                sb.Append(open);
                bool first = true;
                foreach (var (k, x) in items) { if (!first) sb.Append(','); first = false; sb.Append(k); Item(x); }
                sb.Append(close);
            }
            switch (m.Kind)
            {
                case ParamMemberKind.Struct: Item(c); break;
                case ParamMemberKind.List or ParamMemberKind.ValueList: Items('[', c.AsArray.Select(x => ("", x)), ']'); break;
                case ParamMemberKind.Map or ParamMemberKind.ValueMap: Items('{', c.AsDictionary.OrderBy(e => MSysROMSharp.Hashing.Murmur64.Hash(e.Key)).Select(e => (e.Key + ":", e.Value)), '}'); break;
                default: Items('<', m.Keys!.Names.Select(k => ("", c[k]!)), '>'); break;
            }
            sb.Append(';');
        }
        sb.Append(')');
    }

    static void Write(StringBuilder sb, ParamComposite c, bool signs = true)
    {
        char Sign(bool set) => set || !signs ? '=' : '~';
        void Join<T>(char open, IEnumerable<T> items, Action<T> write, char close)
        {
            sb.Append(open);
            bool first = true;
            foreach (var x in items) { if (!first) sb.Append(','); first = false; write(x); }
            sb.Append(close);
        }
        switch (c)
        {
            case ParamStruct s:
                sb.Append(s.Type.Name).Append('(');
                foreach (var m in s.Type.Values)
                {
                    var v = s.GetValue(m.Name);
                    sb.Append(m.Name).Append(Sign(v != null));
                    Value(sb, v ?? m.Default!, m.ValueType!);
                    sb.Append(';');
                }
                for (int i = 0; i < s.Type.Composites.Count; i++)
                {
                    string name = s.Type.Composites[i].Name;
                    var x = s.GetComposite(name);
                    sb.Append(name).Append(Sign(x != null));
                    Write(sb, x ?? s.Composite(i), signs);
                    sb.Append(';');
                }
                sb.Append(')');
                break;
            case ParamList l: Join('[', l.Elements, e => Write(sb, e, signs), ']'); break;
            case ParamMap p: Join('{', p.All().Values, e => { sb.Append(e.Key).Append(':'); Write(sb, e.Value, signs); }, '}'); break;
            case ParamEnumMap p: Join('<', Enumerable.Range(0, p.Count), i => Write(sb, p.Get(i), signs), '>'); break;
            case ParamValueList l: Join('[', l.All(), v => Value(sb.Append(signs && v == null && l.IsFixed ? "~" : ""), v ?? l.Missing, l.ValueType), ']'); break;
            case ParamValueMap p: Join('{', p.All().Values, e => { sb.Append(e.Key).Append(':'); Value(sb, e.Value ?? p.ValueType.RefusedNode(), p.ValueType); }, '}'); break;
            case ParamValueEnumMap p: Join('<', Enumerable.Range(0, p.Count), i => Value(sb.Append(!signs || p.Get(i) != null ? "" : p.IsEntrySet(i) ? "!" : "~"), p.Get(i) ?? p.Default, p.ValueType), '>'); break;
        }
    }

    static void Value(StringBuilder sb, ByamlNode n, ParamValueType t)
    {
        static string F(ByamlNode? x) => BitConverter.SingleToUInt32Bits((float)x!.Value!).ToString("x8");
        string Vec(params string[] keys) => string.Join('/', keys.Select(k => n[k]!.Value is float ? F(n[k]) : n[k]!.Value!.ToString()));
        sb.Append(t.Kind switch
        {
            ParamValueKind.Bool => n.Value is true ? "1" : "0",
            ParamValueKind.F32 => F(n),
            ParamValueKind.String => $"\"{n.Value}\"",
            ParamValueKind.Enum => n.Value is int number ? number.ToString(CultureInfo.InvariantCulture) : t.Enum!.Values[t.Enum.Names.ToList().IndexOf((string)n.Value!)].ToString(CultureInfo.InvariantCulture),
            ParamValueKind.Vector2f => Vec("X", "Y"),
            ParamValueKind.Vector3f => Vec("X", "Y", "Z"),
            ParamValueKind.Vector2i => Vec("X", "Y"),
            ParamValueKind.Vector3i => Vec("X", "Y", "Z"),
            ParamValueKind.Color => Vec("R", "G", "B", "A"),
            ParamValueKind.Curve => Curve(n),
            _ => Convert.ToString(n.Value, CultureInfo.InvariantCulture),
        });
        static string Curve(ByamlNode n)
        {
            var type = n["Type"] is { Type: ByamlNodeType.String } a ? a : n["type"]!;
            var max = n["MaxX"] is { Type: ByamlNodeType.Float } m ? F(m) : "3f800000";
            return string.Join('/', (n["Data"] ?? n["data"])!.AsArray.Select(F).Prepend(max).Prepend((string)type.Value!));
        }
    }

    // ---------------------------------------------------------------- a whole romfs

    /// <summary>Every .bgyml by resource path. No path has two different contents in TotK.</summary>
    static SortedDictionary<string, ReadOnlyMemory<byte>> Collect(ResourceSystem sys)
    {
        var all = new ConcurrentDictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        Parallel.ForEach(sys.Device.Enumerate("Pack", "*.pack.zs", recursive: true), f =>
        {
            var s = new MSysROMSharp.Archive.SarcArchive(sys.Load(f[..^3]).Data);
            foreach (var e in s.Entries)
                if (e.Name != null && e.Name.EndsWith(".bgyml") && !all.ContainsKey(e.Name) && s.TryGetFile(e.Index, out var d)) all.TryAdd(e.Name, d.ToArray());
        });
        foreach (var f in sys.Device.Enumerate("", "*.bgyml", recursive: true))
            if (sys.Device.TryRead(f, out var d)) all.TryAdd(f, d);
        return new(all, StringComparer.Ordinal);
    }

    sealed class Loader(Func<string, ReadOnlyMemory<byte>?> read)
    {
        private readonly Dictionary<string, GeneralFormatDocument> _docs = new(StringComparer.Ordinal);
        public GeneralFormatDocument Load(string path)
        {
            if (_docs.TryGetValue(path, out var d)) return d;
            return _docs[path] = new GeneralFormatDocument(path, new ByamlDocument(read(path) ?? throw new ResourceNotFoundException(path, "the romfs")), p => read(p) == null ? null : Load(p));
        }
    }

    public static byte[] Key(string path) => SHA256.HashData(Encoding.UTF8.GetBytes(path))[..8];

    public static int Run(string[] a)
    {
        string romfs = a.Length > 1 ? a[1] : DefaultRomfs;
        string refPath = a.Length > 2 ? a[2] : Here("ParamReference-1.2.1.bin");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var sys = ResourceSystem.OpenRomfs(romfs);
        var files = Collect(sys);
        var names = files.Keys.ToArray();
        Console.WriteLine($"== parameters: {names.Length} documents ({sw.Elapsed.TotalSeconds:F1}s)");
        var reference = File.Exists(refPath) ? File.ReadAllBytes(refPath) : null;
        if (reference != null && !SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', names))).AsSpan().SequenceEqual(reference.AsSpan(0, 32)))
        {
            Console.WriteLine("  the reference was made from a romfs with other files");
            return 1;
        }
        var fails = new ConcurrentBag<string>();
        var warnings = new ConcurrentBag<string>();
        int ok = 0, withParent = 0, refused = 0;
        const int Chunk = 1000;
        Parallel.For(0, (names.Length + Chunk - 1) / Chunk, k =>
        {
            var loader = new Loader(p => files.TryGetValue(p, out var d) ? (ReadOnlyMemory<byte>?)d : null);
            for (int i = k * Chunk; i < Math.Min(names.Length, (k + 1) * Chunk); i++)
            {
                try
                {
                    var doc = loader.Load(names[i]);
                    string text = Text(doc);
                    if (doc.ParentDocument != null || doc.NestedParents.Count > 0) Interlocked.Increment(ref withParent);
                    if (text.Contains('!')) Interlocked.Increment(ref refused);
                    foreach (var w in doc.Warnings) warnings.Add($"{names[i]}: {w}");
                    if (doc.Merged.AsDictionary.ContainsKey(GeneralFormatDocument.ParentKey)) fails.Add($"{names[i]}: a $parent key is left in Merged");
                    else if (!TreeAgrees(doc)) fails.Add($"{names[i]}: MergedWithDefaults differs from what it is made from");
                    else if (reference == null || SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 8).SequenceEqual(reference.AsSpan(32 + 8 * i, 8))) Interlocked.Increment(ref ok);
                    else fails.Add($"{names[i]}: differs from the exe");
                }
                catch (Exception e) { fails.Add($"{names[i]}: {e.GetType().Name}: {e.Message}"); }
            }
        });
        foreach (var x in fails.Order(StringComparer.Ordinal).Take(40)) Console.WriteLine("  FAIL " + x);
        foreach (var x in warnings.Order(StringComparer.Ordinal).Take(a.Contains("--warnings") ? int.MaxValue : 5)) Console.WriteLine("  ignored by the game: " + x);
        Console.WriteLine($"  {ok} {(reference == null ? "resolved (no reference file)" : "read the same as in the exe")}, {withParent} of them with parents; {warnings.Count} things in the files the game ignores; {sw.Elapsed.TotalSeconds:F1}s");
        if (!fails.IsEmpty) Console.WriteLine($"  {fails.Count} FAILED");
        return fails.IsEmpty ? 0 : 1;
    }

    public static int Cases(string[] a)
    {
        using var r = new StreamReader(new System.IO.Compression.GZipStream(File.OpenRead(a.Length > 1 ? a[1] : Here("ParamCases-1.2.1.txt.gz")), System.IO.Compression.CompressionMode.Decompress));
        var docs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Loader? loader = null;
        int cases = 0, ok = 0, bad = 0, warnings = 0;
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0) { cases++; docs.Clear(); loader = null; continue; }
            var f = line.Split(' ', 3);
            if (f[0] == "D") { docs[f[1]] = Convert.FromBase64String(f[2]); continue; }
            loader ??= new Loader(p => docs.TryGetValue(p, out var d) ? (ReadOnlyMemory<byte>?)d : null);
            string text;
            try
            {
                var doc = loader.Load(f[1]);
                text = Text(doc);
                _ = doc.Merged;
                if (!TreeAgrees(doc)) text = "MergedWithDefaults differs from what it is made from";
                warnings += doc.Warnings.Count;
            }
            catch (Exception e) { text = e.ToString().ReplaceLineEndings(" "); }
            if (text == f[2]) { ok++; continue; }
            if (bad++ >= 12) continue;
            int i = 0;
            while (i < text.Length && i < f[2].Length && text[i] == f[2][i]) i++;
            string At(string s) => s[Math.Max(0, i - 150)..Math.Min(s.Length, i + 150)];
            Console.WriteLine($"  FAIL case {cases} {f[1]}, character {i}\n    exe     {At(f[2])}\n    library {At(text)}");
        }
        Console.WriteLine($"== made-up parameter documents: {cases} cases, {ok} documents read as in the exe, {bad} differ; {warnings} things ignored");
        return bad == 0 ? 0 : 1;
    }

    public static int Print(string[] a)
    {
        var files = Collect(ResourceSystem.OpenRomfs(a[1]));
        foreach (var n in a[2..]) Console.WriteLine(Text(new Loader(p => files.TryGetValue(p, out var d) ? (ReadOnlyMemory<byte>?)d : null).Load(n)));
        return 0;
    }
}
