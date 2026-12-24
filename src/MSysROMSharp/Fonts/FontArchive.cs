using System.Buffers.Binary;
using System.Text;
using MSysROMSharp.Archive;

namespace MSysROMSharp.Fonts;

/// <summary>What a font file holds (nn::ui2d::ComplexFontHelper::BuildTextureCacheArg 0x7100051bf8).</summary>
public enum FontFileKind
{
    TrueType = 0,
    OpenType = 1,
    /// <summary>".bfttf": scrambled.</summary>
    ScrambledTrueType = 2,
    /// <summary>".bfotf": scrambled.</summary>
    ScrambledOpenType = 3,
}

/// <summary>A font file. If it was scrambled, <see cref="Data"/> is what came out: a .ttf or .otf that other programs read too.</summary>
public sealed record FontFile(string Name, FontFileKind Kind, ReadOnlyMemory<byte> Data);

/// <summary>
/// "Font/Font.Nin_NX_NVN.bfarc" or the one of a language: an archive with font files in "scft/" and fonts made of them in "fcpx/"
/// (eui::ScalableFontMgr::setupTextureCacheArg 0x71011c5070, eui::FontMgr::initialize 0x71011c5d28).
/// </summary>
public sealed class FontArchive
{
    /// <summary>
    /// Fonts that are not in the archive but in the console, by their number there (eui::acquireFontForFcpx 0x71022b3e00, nn::pl::SharedFontType).
    /// </summary>
    public static readonly IReadOnlyList<string> SystemFonts = ["nintendo_udsg-r_std_003.bfttf", "nintendo_udsg-r_org_zh-cn_003.bfttf", "nintendo_udsg-r_ext_zh-cn_003.bfttf", "nintendo_udjxh-db_zh-tw_003.bfttf", "nintendo_udsg-r_ko_003.bfttf", "nintendo_ext_003.bfttf"];

    private readonly ComplexFont?[] _byName;

    public FontArchive(SarcArchive archive)
    {
        Archive = archive; var fonts = new List<ComplexFont>(); var names = new List<string>();
        // the game has room for 40
        foreach (var e in archive.Entries) if (archive.ListedName(e) is var l && l[..Math.Min(l.Length, 255)] is var n && n.StartsWith("fcpx/"u8) && fonts.Count < 40)
            {
                fonts.Add(new(GetName(Encoding.UTF8.GetString(n[5..])), archive.From(e)));
                // the list cuts the folder off last, which leaves less of a very short name (0x71011c4b00)
                string listed = GetName(Encoding.UTF8.GetString(n)); names.Add(listed.Length > 5 ? listed[5..] : "");
            }
        Fonts = fonts; names.Sort(StringComparer.Ordinal); Names = names; _byName = [.. names.Select(n => fonts.Find(f => f.Name == n && f.Kind is ComplexFontKind.Pictures or ComplexFontKind.Scalable))];
    }

    public SarcArchive Archive { get; }
    /// <summary>All fonts, in the order of the archive.</summary>
    public IReadOnlyList<ComplexFont> Fonts { get; }
    /// <summary>The names in their order, which gives the fonts the numbers that texts use.</summary>
    public IReadOnlyList<string> Names { get; }

    // ".bfcpx" becomes ".fcpx"
    private static string GetName(string file) => (file.Length > 5 ? file[..^5] : "") + "fcpx";

    /// <summary>The font of a tag in a text (eui::FontMgr::getFontByMessageIndex 0x710122bc7c). A number that is too large counts as 0. Null: the name of the font is not in the list.</summary>
    public ComplexFont? GetByMessageIndex(int index) => _byName[(uint)index < (uint)_byName.Length ? index : 0];

    /// <summary>A font by its name, "Normal_00.fcpx" (getFontByName 0x7100938bdc); null if there is none.</summary>
    public ComplexFont? Find(string name) => Fonts.FirstOrDefault(f => f.Name == name);

    /// <summary>
    /// The file that a <see cref="ScalableFontPart"/> names. Null: it is one of <see cref="SystemFonts"/>, is not in the archive, or can't be unscrambled.
    /// </summary>
    public FontFile? LoadFontFile(string name)
    {
        if (SystemFonts.Contains(name) || Archive.ConvertPathToEntryId("scft/" + name) is var id && (id < 0 || id >= Archive.Count)) return null;
        var e = Archive.Entries[id]; return ReadFontFile(name, Archive.From(e), (uint)e.Size);
    }

    /// <summary>The same with a file from elsewhere, for example one of the console.</summary>
    /// <param name="name">Its name, which says what is in it.</param>
    /// <param name="data">The file, or all from its start on.</param>
    /// <param name="size">The size of the file.</param>
    public static FontFile? ReadFontFile(string name, ReadOnlyMemory<byte> data, uint size)
    {
        var kind = GetKind(name, BinaryPrimitives.ReadUInt32LittleEndian(data.Span));
        if (kind < FontFileKind.ScrambledTrueType) return new(name, kind, data[..(int)Math.Min(size, data.Length)]);
        return Unscramble(data, size) is { } d ? new(name, kind, d) : null;
    }

    /// <summary>Goes by the end of the name. A ".bfttf" or ".bfotf" that starts like an ordinary font file is taken for one.</summary>
    public static FontFileKind GetKind(string name, uint start)
    {
        bool Ends(string end) => name.IndexOf(end, StringComparison.Ordinal) is var i and >= 0 && i == name.Length - end.Length;
        bool plain = start is 0x100 or 0x66637474 or 0x4f54544f;                  // 00 01 00 00, "ttcf", "OTTO"
        return Ends(".bfttf") ? plain ? FontFileKind.TrueType : FontFileKind.ScrambledTrueType : Ends(".bfotf") ? plain ? FontFileKind.OpenType : FontFileKind.ScrambledOpenType :
            Ends(".otf") ? FontFileKind.OpenType : FontFileKind.TrueType;
    }

    /// <summary>
    /// nn::fontll::ScalableFontEngineHelper::Decode, a part of the console's own library: every four bytes are combined with a key, of which there are two.
    /// Null if the file is none of these.
    /// </summary>
    public static ReadOnlyMemory<byte>? Unscramble(ReadOnlyMemory<byte> data, uint size)
    {
        if (size < 8) return null;
        const uint magic = 0x7f9a0218; uint first = BinaryPrimitives.ReadUInt32BigEndian(data.Span); if (first == magic) return data[8..(int)Math.Min(size, data.Length)];
        uint key = first == 0xd99b871a ? 0xa6018502 : 0x49621806; if ((key ^ first) != magic) return null;
        uint length = key ^ BinaryPrimitives.ReadUInt32BigEndian(data.Span[4..]); if (length > size) return null;
        if (8 + (length + 3L & ~3L) > data.Length) throw new ResourceLoadException("a font file goes on past its end");
        var o = new byte[length + 3 & ~3u]; var s = data.Span[8..];
        for (int i = 0; i < o.Length; i += 4) BinaryPrimitives.WriteUInt32BigEndian(o.AsSpan(i), key ^ BinaryPrimitives.ReadUInt32BigEndian(s[i..]));
        return o.AsMemory(0, (int)length);
    }
}
