using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Layouts;
using MSysROMSharp.Messages;

/// <summary>Compares the menus with what the exe makes of them (tools/LayoutFiles/layoutexe.py).</summary>
static class LayoutCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    /// <summary>--layouts romfs [a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("LayoutReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, animations = 0; var jobs = new List<(string Name, LayoutArchive Archive, string Layout, RegionLanguage Language, string[] Animations)>();
        foreach (string file in Directory.GetFiles(Path.Combine(args[1], "UI/LayoutArchive"), "*.blarc*").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(file).Split('.')[0]; var archive = sys.LoadLayoutArchive(name); var layouts = archive.LayoutNames.Order(StringComparer.Ordinal).ToArray();
            var of = archive.AnimationNames.OrderBy(n => n + ".bflan", StringComparer.Ordinal).ToLookup(n => layouts.Where(l => n.StartsWith(l + "_", StringComparison.Ordinal)).MaxBy(l => l.Length)!);
            foreach (string l in layouts) foreach (var g in Enum.GetValues<RegionLanguage>()) jobs.Add(($"{name}/{l} {g}", archive, l, g, g == RegionLanguage.USen ? [.. of[l].Select(n => n[(l.Length + 1)..])] : []));
        }
        Parallel.ForEach(jobs.Where(j => only == null || j.Name == only), Threads, j =>
        {
            try
            {
                string text = string.Join('\n', Lines(j.Archive, j.Layout, j.Language, j.Animations)); if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine($"{j.Name}\n{text}"); return; }
                Interlocked.Add(ref animations, j.Animations.Length); if (!reference.TryGetValue(Key(j.Name), out ulong want)) Say($"{j.Name} is not in the reference"); else if (Key(text) != want) Say($"{j.Name} differs");
            }
            catch (Exception e) { Say($"{j.Name} {e}"); }
        });
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        if (only != null) return 0; if (jobs.Count != reference.Count) Say($"the reference has {reference.Count}");
        Console.WriteLine($"{jobs.Count - bad}/{jobs.Count} as in the exe: {jobs.Count / 16} layouts in 16 languages, and {animations} animations at 3 frames each"); return bad == 0 ? 0 : 1;
    }

    /// <summary>--layout-cases romfs: made-up and broken files (tools/LayoutFiles/layoutcases.py). [the name of a case] prints its text, that of the exe first.</summary>
    public static int Cases(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); string? only = args.Length > 2 && args[2] != "" ? args[2] : null; using var z = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 ? args[3] : Here("LayoutCases-1.2.1.bin.gz")), CompressionMode.Decompress));
        byte[] Part() => z.ReadBytes(z.ReadInt32()); string Word() => Encoding.UTF8.GetString(Part()); int count = z.ReadInt32(), bad = 0, strict = 0, lenient = 0; var kinds = new ConcurrentDictionary<string, int>();
        var cases = Enumerable.Range(0, count).Select(_ => (Name: Word(), Archive: Word(), Layout: Word(), Language: Enum.Parse<RegionLanguage>(Word()), Animations: Word().Split('\n', StringSplitOptions.RemoveEmptyEntries), Files: Enumerable.Range(0, z.ReadInt32()).ToDictionary(_ => Word(), _ => Part()), Want: Word())).ToList();
        var archives = cases.Select(c => c.Archive).Distinct().ToDictionary(n => n, sys.LoadLayoutArchive);
        Parallel.ForEach(cases.Where(c => only == null || c.Name == only), Threads, c =>
        {
            string why = "", here; try { var a = archives[c.Archive]; here = string.Join('\n', Lines(new LayoutArchive(a.Archive) { Changed = c.Files, Textures = a.Textures }, c.Layout, c.Language, c.Animations)); } catch (ResourceLoadException e) { why = e.Message; here = "refused"; } catch (Exception e) { here = e.ToString(); }
            if (only != null) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(c.Want + "\n==== here\n" + here + "\n" + why); return; }
            bool broken = c.Name.StartsWith("broken"); kinds.AddOrUpdate((broken ? "broken" : "made up") + (c.Want == "refused" ? " refused" : ""), 1, (_, n) => n + 1); if (here == c.Want) return;
            if (broken && here == "refused") { Interlocked.Increment(ref strict); if (args.Length > 4) Console.WriteLine($"{c.Name} strict: {why}"); return; } if (broken && c.Want == "refused") { Interlocked.Increment(ref lenient); return; }
            if (Interlocked.Increment(ref bad) > 12) return; string[] a1 = c.Want.Split('\n'), b1 = here.Split('\n'); int k = 0; while (k < a1.Length && k < b1.Length && a1[k] == b1[k]) k++;
            string Cut(string[] l) => k >= l.Length ? "nothing" : l[k].Length > 700 ? l[k][..700] : l[k]; Console.WriteLine($"{c.Name} ({c.Layout}) differs in line {k} {why}\n  the exe: {Cut(a1)}\n  here:    {Cut(b1)}");
        });
        if (only == null) Console.WriteLine($"{count - bad - strict - lenient}/{count} as in the exe{(strict > 0 ? $", {strict} are refused here, while the exe goes on with what it finds in the wrong place" : "")}{(lenient > 0 ? $", {lenient} only stop the exe" : "")}: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}"); return bad == 0 ? 0 : 1;
    }

    /// <summary>The menu and what its animations do to it, as layoutexe.py writes them.</summary>
    static List<string> Lines(LayoutArchive archive, string name, RegionLanguage language, string[] animations)
    {
        // the random numbers of the game (sead::Random) from a start that is always the same
        uint x = 1, y = 2, z = 3, w = 4; uint Random() { uint t = x ^ x << 11; x = y; y = z; z = w; return w = w ^ w >> 19 ^ t ^ t >> 8; }
        var layout = new LayoutBuilder(language, archive) { Random = Random }.Build(name); var o = Lines(layout); o.AddRange(layout.Controls.Select(Text));
        foreach (string n in animations)
        {
            var before = Lines(layout); if (layout.CreateAnimator(n) is not { } a) { o.Add($"animation {n}: none"); continue; } int size = a.File.FrameCount; o.Add($"animation {n} size {size} ends {(a.File.Loops ? 1 : 0)} values {a.BindingCount}");
            foreach (float f in new[] { 0f, (float)(size * 0.37), size }) { a.Animate(f); var now = Lines(layout); o.Add("at " + Hex(f)); for (int i = 0; i < now.Count; i++) if (now[i] != before[i]) o.Add($"{i}: {now[i]}"); before = now; }
        }
        return o;
    }
    static string Hex(params ReadOnlySpan<float> f) => Convert.ToHexStringLower(MemoryMarshal.AsBytes(f));
    /// <summary>Of one that is no number (NaN) only that, not which one.</summary>
    static string Numbers(params float[] f) => string.Concat(f.Select(x => float.IsNaN(x) ? "0000c07f" : Hex(x)));
    static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexStringLower(b);
    static string Hex(LayoutVector2 v) => Hex(v.X, v.Y);
    static string Hex(LayoutColor c) => $"{c.R:x2}{c.G:x2}{c.B:x2}{c.A:x2}";
    static string Hex(IEnumerable<LayoutColor> c) => string.Concat(c.Select(Hex));
    static List<string> Lines(Layout l) { var o = new List<string> { "layout " + About(l) }; Tree(l.Root, 0, o); return o; }
    static string About(Layout l)
    {
        int state = (l.LoopsAtRandomFrame ? 2 : 0) | (l.ResetsAnimationAtOpen ? 8 : 0) | (l.StopsAtRandomFrame ? 0x20 : 0) | (l.OpensWithScreen ? 0x40 : 0); string Of(LayoutAnimator? a, string name) => a == null ? "" : $" {name}@{Hex(a.Frame)}/{(a.IsEnabled ? 1 : 0):x2}/{a.BindingCount}";
        return $"{l.Name} size {Hex(l.Size)} state {state:x2} animators{Of(l.In, "In")}{Of(l.Out, "Out")}{Of(l.Loop, "Loop")}{Of(l.Wait, "Wait")} groups{(l.Groups == null ? " none" : string.Concat(l.Groups.Select(g => $" {g.Name}({string.Join(' ', g.Panes.Select(p => p.Name))})")))}";
    }
    static string Text(LayoutControl c) => $"control {c.Name} in {c.Layout.Name} \"{c.Kind}\" panes({string.Join(' ', c.Panes.Select(p => p.Pane))} = {string.Join(' ', c.Panes.Select(p => p.Name))}) animations({string.Join(' ', c.Animations.Select(p => p.Animation))} = {string.Join(' ', c.Animations.Select(p => p.Name))})";
    static string Data(LayoutPane p)
    {
        int bits = p.SystemData.Aggregate(0, (b, s) => b | 1 << ((int)s.Kind & 31)) & 0x3f; if (p.ExtraData == null && p.SystemData.Count == 0) return $"bits {bits:x} none"; var o = new StringBuilder($"bits {bits:x}");
        void Add(IEnumerable<LayoutSystemData> data) { foreach (var s in data) if ((int)s.Kind < 0x10) o.Append($" system{(int)s.Kind}={(s.RawData.Length > 0 ? Hex(s.RawData[4..]) : "")}"); }
        bool first = p.ExtraData is [{ Kind: LayoutExtraKind.System }, ..]; Add(p.SystemData);
        foreach (var e in (p.ExtraData ?? []).Skip(first ? 1 : 0)) if (e.Kind == LayoutExtraKind.System) Add(e.SystemData); else o.Append($" {e.Name ?? "-"}:{(int)e.Kind}={Hex(e.Data)}");
        return o.ToString();
    }
    static void Tree(LayoutPane p, int depth, List<string> o)
    {
        string kind = p.Kind switch { LayoutPaneKind.Null => "pane", LayoutPaneKind.DynamicCapturePicture => "dynamicpicture", _ => p.Kind.ToString().ToLowerInvariant() };
        o.Add($"{depth} {kind} {p.Name} \"{p.UserData}\" {p.Flags:x2} {p.BasePosition:x2} {p.PartsFlags & 0xbf:x2} {p.Alpha:x2} {Numbers(p.Translate.X, p.Translate.Y, p.Translate.Z, p.Rotate.X, p.Rotate.Y, p.Rotate.Z)} {Numbers(p.Scale.X, p.Scale.Y, p.Size.X, p.Size.Y)} {Data(p)}");
        switch (p)
        {
            case LayoutPicture q: o.Add($"  {Hex(q.CornerColors)} {Text(q.TextureCoordinates)} {Text(q.Material)}"); break;
            case LayoutWindow w:
                var i = w.ContentInflation; var s = w.FrameSize; o.Add($"  {Hex(MemoryMarshal.AsBytes([(ushort)i.Left, (ushort)i.Right, (ushort)i.Top, (ushort)i.Bottom, s.Left, s.Right, s.Top, s.Bottom]))} {Hex(w.CornerColors)} {(int)w.WindowKind:x2}{w.Frames.Count:x2}{w.WindowFlags:x2} {Text(w.TextureCoordinates)}");
                o.Add("  " + Text(w.ContentMaterial)); foreach (var f in w.Frames) o.Add($"  frame {f.Flip} {Text(f.Material)}"); break;
            case LayoutAlignPane a: o.Add($"  {(int)a.Alignment:x2}{1:x2}{a.AlignFlags:x2} {Hex(a.Margin)}"); break;
            case LayoutTextPane t:
                var size = t.IsFontSizeRelative ? new LayoutVector2((GameFloat)t.FontSize.X * 10, (GameFloat)t.FontSize.Y * 20) : t.FontSize; string line = $"  {Hex([t.TopColor, t.BottomColor])} font {t.FontName} {Hex(size)}{Hex(t.LineSpace, t.CharacterSpace)} {t.TextFlags:x4} {t.TextPosition:x2} {Hex(t.Italic)} ";
                line += $"{Hex(t.ShadowOffset)}{Hex(t.ShadowScale)}{Hex([t.ShadowTopColor, t.ShadowBottomColor])}{Hex(t.ShadowItalic)} {t.Text.Length} {(t.Text.Length > 0 ? Hex(MemoryMarshal.AsBytes(t.Text.AsSpan())) : "-")}";
                if (t.LineOffsets != null) line += $" lines {Hex([.. t.LineOffsets])} {Hex([.. t.LineWidths!])}";
                if (t.LetterMoves is { } m) { line += $" letters {Hex(m.Offset, m.Width)} {m.LoopKind:x2}{m.VerticalOrigin:x2}{m.Curves.Count:x2}00{Hex(m.Origin)}{m.FixedSpace:x2}000000"; foreach (var c in m.Curves) line += $" {c.Target} {c.Target} {c.Keys.Count} {string.Concat(c.Keys.Select(k => Hex(k.Frame, k.Value, k.Slope)))}"; }
                o.Add(line); o.Add($"  id {t.TextId ?? "-"} label {t.MessageLabel ?? "-"}"); o.Add("  " + Text(t.Material)); break;
            case LayoutPartsPane { Inner: { } inner }: o.Add("  layout " + About(inner)); break;
        }
        foreach (var c in p.Children) Tree(c, depth + 1, o);
    }
    static string Text(IReadOnlyList<LayoutVector2[]> c) => c.Count == 0 ? "-" : string.Concat(c.SelectMany(s => s).Select(Hex));
    static string Text(LayoutMaterial m)
    {
        var b = m.BlackColor; var w = m.WhiteColor; var o = new StringBuilder($"{m.Name} {(m.HasFloatColors ? 0x38 : 0) | (m.IsThresholdInterpolated ? 4 : 0) | (m.IsTextureOnly ? 2 : 0):x2} {(m.HasFloatColors ? Hex(b.X, b.Y, b.Z, b.W, w.X, w.Y, w.Z, w.W) : Hex(m.ColorBytes))} {m.Counts:x}");
        void Part(string label, string hex) { if (hex.Length > 0) o.Append($"|{label} {hex}"); }
        foreach (var t in m.Textures) o.Append($"|{t.Bits:x4} {t.Texture}{(t.IsMissing ? " missing" : "")}"); Part("srt", string.Concat(m.TextureTransforms.Select(t => Hex(t.Translate) + Hex(t.Rotate) + Hex(t.Scale))));
        int at = 16 * m.Textures.Count + 20 * m.TextureTransforms.Count + 16 * m.TextureCoordinates.Count + (m.AlphaCompare != null ? 8 : 0) + (m.Blend != null ? 4 : 0) + (m.AlphaBlend != null ? 4 : 0) + (m.Indirect != null ? 12 : 0) + 4 * ((int)(m.Flags >> 6) & 7), next = 0;
        foreach (var c in m.TextureCoordinates) o.Append($"|gen {Hex(c.RawData)} {(c.Projection != null ? at + 20 * next++ : -1)}");
        if (m.AlphaCompare is { } a) Part("alpha", Hex(a.RawData)); string Blend(LayoutBlend? x) => x is { } v ? Hex([v.Operation, v.SourceFactor, v.DestinationFactor, v.LogicOperation]) : ""; Part("blend", Blend(m.Blend) + Blend(m.AlphaBlend));
        Part("indirect", m.Indirect == null ? "" : Hex([.. m.Indirect])); Part("stage", string.Concat(m.CombinerStages.Select(s => Hex(BitConverter.GetBytes(s.Value))))); Part("proj", string.Concat(m.Projections.Select(p => Hex(p.Translate) + Hex(p.Scale) + Hex(BitConverter.GetBytes(p.Flags)))));
        Part("shadow", Hex(m.FontShadow)); Part("detail", Hex(m.DetailedCombiner)); Part("stages", Hex(m.DetailedCombinerStages)); Part("user", Hex(m.UserCombiner)); return o.ToString();
    }
}
