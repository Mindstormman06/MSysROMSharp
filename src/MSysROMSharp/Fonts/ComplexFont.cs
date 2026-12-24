using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Fonts;

/// <summary>What a <see cref="ComplexFont"/> is made of.</summary>
public enum ComplexFontKind
{
    /// <summary>A font out of pictures, <see cref="ComplexFont.PictureFontName"/>. The game has none.</summary>
    Pictures = 0,
    /// <summary>Scalable fonts, <see cref="ComplexFont.Fonts"/>.</summary>
    Scalable = 1,
    /// <summary>Two others. The game reads it, but makes no font of it. It has none.</summary>
    Pair = 2,
}

/// <summary>Characters from one to another.</summary>
/// <param name="First">The first one.</param>
/// <param name="Last">The last one; it is part of them.</param>
/// <param name="IsExcluded">The font is not to be used for them.</param>
public readonly record struct FontRange(uint First, uint Last, bool IsExcluded);

/// <summary>
/// One of the font files that a <see cref="ComplexFont"/> takes its characters from (nn::font::ResScalableFontDescription), and how. All lengths go by a character of the
/// size of the font (nn::font::TextureCache: Initialize 0x71011c7414, UpdateTextureCache 0x710119adcc, CalculateCharWidth 0x7100038a0c).
/// </summary>
public sealed class ScalableFontPart
{
    /// <summary>The name of the file. See <see cref="FontArchive.LoadFontFile"/>.</summary>
    public required string Name { get; init; }
    /// <summary>How much bolder the characters get.</summary>
    public required float BoldWeight { get; init; }
    /// <summary>Which font of the file, if it has more than one.</summary>
    public required int FaceIndex { get; init; }
    /// <summary>Not 0: the characters also get an outline of this width.</summary>
    public required int OutlineWidth { get; init; }
    /// <summary>How much wider the characters get.</summary>
    public required float WidthScale { get; init; }
    /// <summary>How much higher they get.</summary>
    public required float HeightScale { get; init; }
    /// <summary>How much further down they stand.</summary>
    public required int BaselineOffset { get; init; }
    /// <summary>How much further apart they stand.</summary>
    public required int Spacing { get; init; }
    /// <summary>Not 0: the height of the font above the line, in units of the font file and in place of what that says.</summary>
    public required int Ascent { get; init; }
    /// <summary>Not 0: the same for below the line.</summary>
    public required int Descent { get; init; }
    /// <summary>Given on when the table of spaces between letters is read (InitializeOtfKerningTable).</summary>
    public required bool KerningFlag { get; init; }
    /// <summary>A character takes up only as much as it is wide, without the space around it. There are no special spaces between letters then.</summary>
    public required bool IgnoresBearing { get; init; }
    /// <summary>All characters take up <see cref="FixedWidth"/>. There are no special spaces between letters then.</summary>
    public required bool IsFixedWidth { get; init; }
    public required int FixedWidth { get; init; }
    /// <summary>The height of a line does not go by this font.</summary>
    public required bool IgnoredForLineHeight { get; init; }
    /// <summary>The characters that it is for. None: all.</summary>
    public required IReadOnlyList<FontRange> Ranges { get; init; }
    /// <summary>How many ranges the file states. The game knows no more than 16; a negative number makes it leave out the font.</summary>
    public required int RangeCount { get; init; }

    /// <summary>
    /// The font is to be used for a character, if it has it (nn::font::TextureCache::GetInnerFontFace 0x7100038550). The game takes the first font of a
    /// <see cref="ComplexFont"/> for which this is so and that has the character.
    /// </summary>
    public bool IsFor(uint character)
    {
        if (RangeCount <= 0) return RangeCount == 0;
        foreach (var r in Ranges) if (character >= r.First && character <= r.Last) return !r.IsExcluded;
        return false;
    }
}

/// <summary>A font that is put together from others: "fcpx/….bfcpx" ("FCPX", nn::font::ResComplexFont). The game doesn't refuse one with other first letters.</summary>
public sealed class ComplexFont
{
    private readonly ReadOnlyMemory<byte> _d;

    /// <param name="name">The name that the game gives it: "Normal_00.fcpx".</param>
    /// <param name="data">The file.</param>
    public ComplexFont(string name, ReadOnlyMemory<byte> data)
    {
        Name = name; _d = data; Version = U32(8); long at = 0x14L + U32(0x14); Kind = (ComplexFontKind)U32(at); Fonts = [];
        if (Kind != ComplexFontKind.Scalable) return;
        // eui::ScalableFontMgr::setupTextureCacheArg (0x71011c5070)
        Size = BitConverter.UInt32BitsToSingle(U32(at + 4)); LineSpacing = (int)U32(at + 8); AlternateCharacter = (char)U16(at + 0x14) is var c and not '\0' ? c : '?';
        // files up to version 8.0.0 have less about each font (BuildTextureCacheArg 0x71000518b4 and 0x7100051bf8)
        bool old = Version <= 0x8000000; uint count = U32(at + (old ? 8 : 12)), list = U32(at + (old ? 12 : 16)); var fonts = new List<ScalableFontPart>();
        for (uint i = 0; i < count; i++) fonts.Add(old ? Old(at, at + list + 0x18L * i) : New(at, at + list + 0x28L * i));
        Fonts = fonts;
    }

    public string Name { get; }
    public uint Version { get; }
    public ComplexFontKind Kind { get; }
    /// <summary>The name of the picture font: "font/…" in the archive. Read only when it is asked for, as in eui::FontMgr::initialize (0x71011c5d28).</summary>
    public string PictureFontName => Kind == ComplexFontKind.Pictures && 0x14L + U32(0x14) is var at ? Text(at + U32(at + 4)) : "";
    /// <summary>How large the characters are, in pixels. The game takes the whole number.</summary>
    public float Size { get; }
    /// <summary>How much further apart the lines stand than the fonts are high.</summary>
    public int LineSpacing { get; }
    /// <summary>What stands for a character that none of the fonts has.</summary>
    public char AlternateCharacter { get; }
    /// <summary>The fonts, in the order in which the game looks for a character.</summary>
    public IReadOnlyList<ScalableFontPart> Fonts { get; }

    private ScalableFontPart New(long file, long p)
    {
        byte flags = Bytes(p + 0x11, 1)[0];
        return new()
        {
            Name = Text(file + U32(p + 0xc)), BoldWeight = F32(p), WidthScale = F32(p + 4), FaceIndex = (int)U32(p + 8), OutlineWidth = Bytes(p + 0x10, 1)[0], BaselineOffset = (short)U16(p + 0x12),
            HeightScale = Version > 0x9000000 ? F32(p + 0x14) : 1, Spacing = (short)U16(p + 0x18), FixedWidth = (short)U16(p + 0x1a), Ascent = (short)U16(p + 0x1c), Descent = (short)U16(p + 0x1e),
            KerningFlag = (flags & 1) != 0, IgnoresBearing = (flags & 2) != 0, IsFixedWidth = (flags & 4) != 0, IgnoredForLineHeight = (flags & 8) != 0, RangeCount = (int)U32(p + 0x20), Ranges = Ranges(file, p + 0x20),
        };
    }

    // what is not in the file is what nn::font::TextureCache::InitializeArg::SetDefault (0x71011c5590) puts there
    private ScalableFontPart Old(long file, long p) => new()
    {
        Name = Text(file + U32(p + 8)), BoldWeight = F32(p), WidthScale = 1, FaceIndex = (int)U32(p + 4), OutlineWidth = Bytes(p + 0xc, 1)[0], BaselineOffset = 0, HeightScale = 1, Spacing = 0, FixedWidth = 0,
        Ascent = 0, Descent = 0, KerningFlag = false, IgnoresBearing = false, IsFixedWidth = false, IgnoredForLineHeight = false, RangeCount = (int)U32(p + 0x10), Ranges = Ranges(file, p + 0x10),
    };

    private FontRange[] Ranges(long file, long p)
    {
        var all = new FontRange[Math.Clamp((int)U32(p), 0, 16)]; long at = file + U32(p + 4);
        for (int i = 0; i < all.Length; i++) { uint first = U32(at + 8 * i); all[i] = new(first & 0x7fffffff, U32(at + 8 * i + 4), first >> 31 != 0); }
        return all;
    }

    private ReadOnlySpan<byte> Bytes(long at, int size) => at + size <= _d.Length ? _d.Span.Slice((int)at, size) : throw new ResourceLoadException("a font description goes on past its end");
    private uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(at, 4));
    private ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(at, 2));
    private float F32(long at) => BitConverter.UInt32BitsToSingle(U32(at));
    private string Text(long at)
    {
        var s = Bytes(at, 0) is var _ && at <= _d.Length ? _d.Span[(int)at..] : default; int end = s.IndexOf((byte)0);
        return end >= 0 ? Encoding.UTF8.GetString(s[..end]) : throw new ResourceLoadException("a name of a font description has no end");
    }
}
