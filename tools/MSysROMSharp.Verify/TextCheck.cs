using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Archive;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Fonts;
using MSysROMSharp.Hashing;
using MSysROMSharp.Messages;

/// <summary>Compares texts, their tags, fonts and languages with what the exe makes of them (tools/TextFiles/textexe.py).</summary>
static class TextCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Hex(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static string Hex(ReadOnlySpan<char> s) => Convert.ToHexStringLower(MemoryMarshal.AsBytes(s));

    /// <summary>--text romfs [a name, to print the text]</summary>
    public static int Run(string[] args)
    {
        string romfs = Path.GetFullPath(args[1]); var sys = ResourceSystem.OpenRomfs(romfs); string? only = args.Length > 2 ? args[2] : null; var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(Here("TextReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        int bad = 0, texts = 0; var seen = new ConcurrentDictionary<ulong, byte>(); var kinds = new ConcurrentDictionary<string, int>(); var tags = new ConcurrentDictionary<string, MessageTag>();
        void Say(string what) { if (Interlocked.Increment(ref bad) <= 20) Console.WriteLine(what); }
        void Check(string kind, string name, Func<string> text)
        {
            if (only != null) { if (name == only) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine($"{name}\n{text()}"); } return; }
            ulong key = Key(name); if (!seen.TryAdd(key, 0)) return; kinds.AddOrUpdate(kind, 1, (_, n) => n + 1);
            try { if (!reference.TryGetValue(key, out ulong want)) Say($"{name} is not in the reference"); else if (Key(text()) != want) Say($"{name} differs"); }
            catch (Exception e) { Say($"{name} {e}"); }
        }
        Parallel.ForEach(Enum.GetValues<RegionLanguage>().Where(l => sys.Exists(sys.LookupAddress($"Mals/{l}.Product.sarc"))), Threads, language =>
        {
            var all = sys.LoadMessages(language); var archive = all.Archives[0]; var files = archive.Archive.Entries.Where(e => archive.Sets[e.Index] != null).OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
            Parallel.ForEach(files, Threads, e =>
            {
                string path = e.Name![..^5]; var set = archive.Sets[e.Index]!; Interlocked.Add(ref texts, set.Count);
                foreach (var (label, _) in set.Labels) foreach (var x in set.Find(label).Elements) if (x.Tag is { } t) tags.TryAdd(TagHex(t), t);
                Check("files", $"{language} {e.Name}", () => string.Join('\n', set.Labels.Select(l => Text(all, path, l.Label))));
            });
            Check("lists of menu texts", $"layout {language}", () => string.Join('\n', files.Select(e =>
            {
                string full = e.Name!, name = full[(full.IndexOf('/') + 1)..^5]; return $"{name} {(all.FindLayoutSet(name) is { } s ? s.Id.ToString("x8") : "-")} {all.FindSet(full[..^5])!.Id:x8}";
            })));
        });
        foreach (var (name, t) in tags) Check("tags", "tag " + name, () => string.Join('\n', Text(t)));
        foreach (string f in new[] { "Font", "Font_CNzh", "Font_KRko", "Font_TWzh" }) { string path = $"Font/{f}.Nin_NX_NVN.bfarc"; Check("font archives", path, () => string.Join('\n', Text(new FontArchive(sys.OpenArchive(path)), true))); }
        foreach (var l in Enum.GetValues<RegionLanguage>()) if (!sys.Exists(l.GetFontPath())) Say($"{l} has no fonts");
        var mask = sys.RegionLanguages; Check("languages", "languages", () => string.Join('\n', from r in Enum.GetValues<SystemRegion>() from l in Enum.GetValues<SystemLanguage>() select $"{(int)r} {(int)l} {Text(mask)} {(int)mask.Choose(r, l)}"));
        foreach (var l in Enum.GetValues<SystemLanguage>()) Check("plural rules", $"plural {(int)l}", () => string.Join('\n', Enumerable.Range(-250, 1550).Append(int.MaxValue).Append(int.MinValue).Select(n => $"{n} {MessageGrammar.GetPluralForm(l, n)}")));
        for (int c = 0; c < 0x10000; c += 0x1000) Check("parts of the letters", $"patchim {c:x}", () => string.Concat(from r in new[] { false, true } from x in Enumerable.Range(c, 0x1000) select MessageGrammar.HasPatchim((char)x, r) ? '1' : '0'));
        if (only != null) return 0;
        if (seen.Count != reference.Count) Say($"{reference.Count - seen.Count} of the reference were not found");
        Console.WriteLine($"{seen.Count - bad}/{reference.Count} as in the exe: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}; {texts} texts");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>--text-cases [file]: files and tags that the game does not have (tools/TextFiles/textcases.py)</summary>
    public static int Cases(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("TextCases-1.2.1.bin.gz")), CompressionMode.Decompress); using var r = new BinaryReader(z);
        int count = r.ReadInt32(), bad = 0; byte[] Bytes() => r.ReadBytes(r.ReadInt32()); string Str() => Encoding.UTF8.GetString(Bytes()); var kinds = new ConcurrentDictionary<string, int>();
        IEnumerable<(string Name, string How, byte[] File, string Text)> All() { for (int i = 0; i < count; i++) yield return (Str(), Str(), Bytes(), Str()); }
        Parallel.ForEach(Partitioner.Create(All(), EnumerablePartitionerOptions.NoBuffering), Threads, c =>
        {
            string kind = c.Name.Split(' ')[0], why = ""; string Try(Func<string> f) { try { return f(); } catch (ResourceLoadException e) { why = e.Message; return "refused"; } catch (Exception e) { return e.ToString(); } }
            string text = Try(() => kind switch
            {
                "tag" => string.Join('\n', Text(new MessageText(new string(MemoryMarshal.Cast<byte, char>([.. c.File, .. new byte[16]]))).Elements.First().Tag!)),
                "mask" => new RegionLanguageMask(c.File) is var m ? string.Join('\n', c.How.Split(' ').Select(int.Parse).Chunk(2).Select(q => $"{Text(m)} {(int)m.Choose((SystemRegion)q[0], (SystemLanguage)q[1])}")) : "",
                "key" => FontArchive.Unscramble(c.File, uint.Parse(c.How)) is { } d ? $"{d.Length} {Convert.ToHexStringLower(SHA256.HashData(d.Span))}" : "nothing",
                "font" => string.Join('\n', Text(new FontArchive(new SarcArchive(c.File)), false)),
                "file" => new MessageLibrary() is var l && l.Load(new(c.File)) != null ? string.Join('\n', c.How.Split('\n').Select(h => Try(() => Text(l, "M/f", Convert.FromHexString(h))))) : "",
                "library" => Library(c.How.Split('\n'), c.File, Try),
                _ => "unknown",
            });
            kinds.AddOrUpdate(kind + (c.Text == "refused" ? " refused" : ""), 1, (_, n) => n + 1); if (text == c.Text) return;
            if (Interlocked.Increment(ref bad) <= 8) Show(c.Name, why, c.Text.Split('\n'), text.Split('\n'));
        });
        Console.WriteLine($"{count - bad}/{count} as in the exe: {string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}"))}"); return bad == 0 ? 0 : 1;
        static void Show(string name, string why, string[] exe, string[] here)
        {
            int i = 0; while (i < exe.Length && i < here.Length && exe[i] == here[i]) i++; string Cut(string[] l) => i >= l.Length ? "nothing" : l[i].Length > 700 ? l[i][..700] : l[i];
            Console.WriteLine($"{name} differs in line {i} of {exe.Length} and {here.Length} {why}\n  the exe: {Cut(exe)}\n  here:    {Cut(here)}");
        }
    }

    static string Library(string[] how, byte[] files, Func<Func<string>, string> attempt)
    {
        var all = new MessageLibrary(); var loaded = new List<MessageArchive>(); for (int at = 0; at < files.Length;) { int n = BitConverter.ToInt32(files, at); loaded.Add(all.Load(new(files.AsMemory(at + 4, n)))); at += 4 + n; }
        foreach (string s in how[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)) { all.Unload(loaded[int.Parse(s)]); loaded.RemoveAt(int.Parse(s)); }
        var o = new List<string>(); int menus = Array.IndexOf(how, "-"); string Name(string h) => Encoding.UTF8.GetString(Convert.FromHexString(h)); string Id(MessageSet? s) => s?.Id.ToString("x8") ?? "-";
        foreach (string h in how[1..menus]) { o.Add(attempt(() => { var r = all.Find(Name(h), "A", out var t); return $"{(int)r}|{t.SetId:x8}|{Hex(t.Characters)}"; })); o.Add(attempt(() => Id(all.FindSet(Name(h))))); }
        foreach (string h in how[(menus + 1)..]) o.Add(attempt(() => Id(all.FindLayoutSet(Name(h))))); return string.Join('\n', o);
    }

    static string Text(MessageLibrary all, string path, byte[] label) => Text(all.Find(path, label, out var t), t);

    static string Text(MessageLibrary all, string path, string label) => $"{label}|{Text(all.Find(path, label, out var t), t)}";

    static string Text(MessageResult r, MessageText t)
    {
        string w = t.FindWordAttributes() is { } a ? $"{a.Gender} {a.DefiniteArticle} {a.IndefiniteArticle} {a.Number}" : "-", plain = t.ToPlainText(); if (plain.IndexOf('\0') is var z and >= 0) plain = plain[..z];
        return $"{(int)r}|{t.Index}|{t.SetId:x8}|{Hex(t.Characters)}|{Hex(plain)}|{w}|{t.FindNounCase()?.ToString() ?? "-"}";
    }

    static string Text(RegionLanguageMask m) => $"[{string.Join(", ", m.Allowed.Select(l => (int)l))}] ['{m.Name}', '{m.Version}', '{m.Hash}']".Replace("\t", "\\t");

    static string TagHex(MessageTag t) => $"{(t.IsClosing ? "0f00" : "0e00")}{Le((ushort)t.Group)}{Le((ushort)t.Type)}{(t.IsClosing ? "" : Le((ushort)(t.Size - 8)) + Convert.ToHexStringLower(t.Data.Span))}";
    static string Le(ushort v) => $"{v & 0xff:x2}{v >> 8:x2}";

    static IEnumerable<string> Text(MessageTag t)
    {
        if (t.Group == MessageTagGroup.Pause) { yield return $"0e00010000000400{Le((ushort)t.PauseFrames)}{Le((ushort)(t.PauseFrames >> 16))}"; yield break; }
        if (t.IsClosing) { if (t.Group == MessageTagGroup.FillIn && t.Type == 23) { yield return "stays"; yield return "stays"; } yield break; }
        switch (t.Group)
        {
            case MessageTagGroup.Grammar:
                switch ((GrammarTagType)t.Type)
                {
                    case GrammarTagType.WordAttributes: var a = t.WordAttributes; yield return $"word {a.Gender} {a.DefiniteArticle} {a.IndefiniteArticle} {a.Number}"; break;
                    case GrammarTagType.Gender or GrammarTagType.Plural: for (int i = 0; i < 3; i++) yield return Hex(t.GetString(i)); break;
                    case GrammarTagType.Patchim or GrammarTagType.PatchimRo: yield return t.Type == 8 ? "1" : "0"; for (int i = 0; i < 2; i++) yield return Hex(t.GetString(i)); break;
                    case GrammarTagType.NounCase: yield return $"case {t.NounCase}"; break;
                    case GrammarTagType.Declension: for (int i = 0, at = 0; at < t.Data.Length; i++) { yield return Hex(t.GetString(i)); at += 2 + BitConverter.ToUInt16(t.Data.Span[at..]); } break;
                }
                break;
            case MessageTagGroup.Eui when t.Type == (int)EuiTagType.Picture: yield return $"{(int)t.GetPicture():x4}"; yield return $"{(int)t.GetPicture(true):x4}"; break;
            case MessageTagGroup.Emotion when t.Type == 0: var e = t.Emotion; if (e.Face >= 0) yield return $"face {e.Face} {(e.IsVariant ? 1 : 0)}"; if (e.Voice != null) yield return "voice " + e.Voice; break;
            case MessageTagGroup.Voice when t.Type == 0: yield return "voice " + t.Voice; break;
            case MessageTagGroup.FillIn:
                string Fixed(string kind, string name) => $"{kind} {Murmur3.Hash(name):x8}"; var type = (FillInTagType)t.Type;
                string? value = type switch
                {
                    FillInTagType.PlayerName => Fixed("String32", "PlayerName"), FillInTagType.HorseName => Fixed("IntOf", "OutsideOwnedHorseIndex"), FillInTagType.ItemWithEffect or FillInTagType.ItemEffect => Fixed("Enum", "UI_FoodEffectTypeForCookEffectTag"), FillInTagType.HorseInnPlayerName => Fixed("IntOf", "HorseInnMemberPoint"),
                    FillInTagType.AttachmentAdjective or FillInTagType.AttachedWeaponName => "String64 fe951c6f", FillInTagType.WeaponName or FillInTagType.WeaponEssence or FillInTagType.WeaponEssenceByType => "String64 8eb61ef8",
                    FillInTagType.DeliciousRock => Fixed("BoolExpOf", "Step_SageOfFire_VillagersSchedule"), FillInTagType.ZoraFencer => Fixed("BoolOf", "Message_HaveKnownZoraFencerName"), FillInTagType.PlainItemName => "String64 58e02405", _ => null,
                };
                if (value != null) { yield return value; break; }
                if (t.GameData is not { } g) break;
                bool number = type is FillInTagType.Number or >= FillInTagType.Number14 and <= FillInTagType.NumberDirect22 or FillInTagType.NumberPadded;
                value = $"{(number ? "Int" : type == FillInTagType.Decimal ? "Float" : type == FillInTagType.Condition ? "Bool" : "String")}{(g.Index >= 0 ? "Array" : "")}{(g.IsDirect ? "Direct" : "")} {g.Hash:x8} {(g.Index >= 0 ? g.Index : -1)}";
                if (type == FillInTagType.Condition && g.Hash == 0) { yield return "stays"; yield return "stays"; break; }
                if (g.Hash != 0 || value.StartsWith('S')) yield return value;
                if (number && g.Hash != 0 && type is not (FillInTagType.NumberTwoDigits or FillInTagType.NumberFourDigits or FillInTagType.NumberPadded) && (type != FillInTagType.NumberPlain || g.Option)) yield return "thousands";
                if (type == FillInTagType.Condition) { yield return g.Option ? "stays" : "dropped"; yield return value; yield return g.Option ? "dropped" : "stays"; }
                break;
        }
    }

    static IEnumerable<string> Text(FontArchive a, bool files)
    {
        var sizes = a.Archive.Entries.ToDictionary(e => e.Name ?? "", e => e.Size);
        foreach (var f in a.Fonts)
        {
            if (f.Kind != ComplexFontKind.Scalable) continue;
            yield return $"font {f.Name} {(int)f.Size} {f.LineSpacing} {(int)f.AlternateCharacter} {f.Fonts.Count}";
            foreach (var p in f.Fonts)
            {
                int system = ((List<string>)[.. FontArchive.SystemFonts]).IndexOf(p.Name), kind = system >= 0 ? (int)FontArchive.GetKind(p.Name, 0x100) : 0;
                if (system < 0 && a.Archive.TryGetFile("scft/" + p.Name, out var file)) kind = (int)FontArchive.GetKind(p.Name, BitConverter.ToUInt32(file.Span));
                else if (system < 0 && FontArchive.GetKind(p.Name, 0) >= FontFileKind.ScrambledTrueType) throw new ResourceLoadException("the exe looks into a font file that is not there");
                yield return $"{p.Name} {(system >= 0 ? 1000 + system : sizes.GetValueOrDefault("scft/" + p.Name))} {Hex(p.BoldWeight)} {Hex(p.WidthScale)} {Hex(p.HeightScale)} {kind} {p.FaceIndex} {p.OutlineWidth} {(p.KerningFlag ? 1 : 0)} {(p.IgnoresBearing ? 1 : 0)} " +
                    $"{(p.IsFixedWidth ? 1 : 0)} {(p.IgnoredForLineHeight ? 1 : 0)} {p.Spacing} {p.FixedWidth} {p.Ascent} {p.Descent} {p.BaselineOffset} {p.RangeCount}: {string.Join(',', p.Ranges.Select(r => $"{r.First | (r.IsExcluded ? 1u << 31 : 0):x}-{r.Last:x}"))}";
            }
        }
        foreach (string n in a.Names) yield return n;
        if (!files) yield break;
        foreach (var e in a.Archive.Entries) if (e.Name!.StartsWith("scft/")) yield return $"{e.Name} {(a.LoadFontFile(e.Name[5..]) is { } f ? $"{f.Data.Length} {Convert.ToHexStringLower(SHA256.HashData(f.Data.Span))}" : "nothing")}";
    }
}
