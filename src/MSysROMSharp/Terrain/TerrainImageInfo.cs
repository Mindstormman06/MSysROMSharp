using System.Numerics;
using MSysROMSharp.Textures;

namespace MSysROMSharp.Terrain;

/// <summary>What an image of the terrain is for. The names are those the scene files give; the number is the exe's own (tera::ImageInfo, first byte), its lower three bits put on top.</summary>
public enum TerrainImageType { Height = 0, Normal = 1, Material = 0x20, Grass = 0x40, Water = 0x41, Bake = 0x50, None = 0xe0 }

/// <summary>The class that takes the images of a kind out of their file (tera::TerrainTextureResource::create, 0x7100dcede0). Null in <see cref="TerrainImageInfo.Resource"/>: they are taken as they are.</summary>
public enum TerrainImageResource { Basis, HierarchicalHeightBounding, HeightMapResource, NormalMapResource, MaterialMapResource, WaterMapResource }

/// <summary>
/// A kind of image that a terrain scene has (tera::ImageInfo). The names of the switches are those of the XML form of a scene, which the exe can still read
/// (tera::Scene::loadImageInfoFromCache, 0x710243929c).
/// </summary>
public sealed class TerrainImageInfo
{
    public TerrainImageType Type { get; }
    /// <summary>Its place in the scene. Areas come with a mask of these.</summary>
    public int Index { get; }
    /// <summary>"height", "material"...</summary>
    public string Name { get; internal set; } = "";
    /// <summary>What the files are called at the end: "hght", "mate", "grass.extm"...</summary>
    public string Extension { get; internal set; } = "";
    /// <summary>The name for people, in Japanese.</summary>
    public string DisplayName { get; internal set; } = "";
    /// <summary>Texels along a side, without the margin.</summary>
    public int Width { get; internal set; }
    /// <summary>Texels around the image that belong to its neighbours.</summary>
    public int Margin { get; internal set; }
    /// <summary>Texels along a side, with the margin on both ends.</summary>
    public int FullWidth => Width + 2 * Margin;
    public int LevelCount { get; internal set; }
    /// <summary>The number of the format, that of agl::TextureFormat.</summary>
    public int FormatNumber { get; internal set; }
    /// <summary>The format. <see cref="TextureFormat.Invalid"/> for the two that only agl has: 27 and 28, A2_B10_G10_R10.</summary>
    public TextureFormat Format => (TextureFormat)Formats[FormatNumber];
    public TerrainImageResource? Resource { get; internal set; }
    /// <summary>What an area without such an image is filled with.</summary>
    public Vector4 ClearColor { get; internal set; }
    /// <summary>The kinds of image this one is made from.</summary>
    public IReadOnlyList<TerrainImageType> Dependencies { get; internal set; } = [];
    /// <summary>The places of those in the scene, -1 if it does not have them.</summary>
    public IReadOnlyList<int> DependencyIndices { get; internal set; } = [];

    /// <summary>def_filter_type: read without smoothing between texels.</summary>
    public bool IsNearest { get; internal set; }
    /// <summary>archive_level: images of areas that have the same ancestor this many levels up share a file. 0: every image has its own.</summary>
    public int ArchiveLevel { get; internal set; }
    /// <summary>deploy_file: there are files of it. If not, the game makes the images itself: normals come from the heights.</summary>
    public bool HasFiles { get; internal set; }
    /// <summary>compressed: the files are zstd.</summary>
    public bool IsCompressed { get; internal set; }
    /// <summary>rolled_out</summary>
    public bool IsRolledOut { get; internal set; }
    /// <summary>rearranged: the bytes in the files are in another order, and <see cref="Resource"/> puts them right.</summary>
    public bool IsRearranged { get; internal set; }
    /// <summary>size_preferential: the texels are in the order of the graphics chip, as small as it can have them (<see cref="BlockHeightLog2"/>). If not, row after row.</summary>
    public bool IsSizePreferential { get; internal set; }
    /// <summary>residential</summary>
    public bool IsResidential { get; internal set; }
    /// <summary>editable</summary>
    public bool IsEditable { get; internal set; }
    /// <summary>effect_vtxpos: it moves the ground's points.</summary>
    public bool AffectsVertexPositions { get; internal set; }
    /// <summary>attach_tmb</summary>
    public bool IsAttachedToTmb { get; internal set; }
    /// <summary>vs_refer: vertex shaders read it.</summary>
    public bool IsReadByVertexShader { get; internal set; }
    /// <summary>fs_refer: fragment shaders read it.</summary>
    public bool IsReadByFragmentShader { get; internal set; }

    /// <summary>What an image's memory has to be aligned to.</summary>
    public int Alignment { get; private set; }
    /// <summary>Bytes of the texels, all levels.</summary>
    public int TexelsSize { get; private set; }
    /// <summary>Where the bounds are in an image's memory, if it has some.</summary>
    public int BoundsOffset { get; private set; }
    public int BoundsSize { get; private set; }
    /// <summary>Bytes of an image: the texels, then the bounds.</summary>
    public int DataSize => BoundsOffset + BoundsSize;
    /// <summary>If <see cref="IsSizePreferential"/>, how many groups of eight rows a memory block of the chip has, as a power of two.</summary>
    public int BlockHeightLog2 { get; private set; }

    internal TerrainImageInfo(TerrainImageType type, int index) => (Type, Index) = (type, index);

    internal bool HasBounds => Resource is TerrainImageResource.HierarchicalHeightBounding or TerrainImageResource.HeightMapResource or TerrainImageResource.WaterMapResource;

    /// <summary>tera::ImageInfo::setWidthMarginMip, 0x7100dcf1d4.</summary>
    internal void SetSize(int width, int margin, int levels)
    {
        (Width, Margin) = (width & 0xffff, margin & 0xff); if (levels == 1) { LevelCount = 1; return; }
        int full = FullWidth, most = full > 1 ? BitOperations.Log2((uint)full - 1) + 1 : full == 0 ? 1 : 0;
        LevelCount = (levels <= 0 ? most : Math.Min(levels, most)) & 15;
    }

    /// <summary>tera::ImageInfo::calculateOffsets, 0x7100fc16e4: the part about the memory that the file's image goes to. The other part is for the chip.</summary>
    internal void CalculateOffsets()
    {
        if (FormatNumber >= Formats.Length) throw new ResourceLoadException($"Terrain images '{Name}' have the unknown format {FormatNumber}");
        // the table at 0x71038436cc; for ASTC it says 8, though a block has 16 bytes
        int unit = FormatNumber is 27 or 28 ? 4 : FormatNumber is >= 61 and <= 88 ? 8 : TextureFormatInfo.Get(Format).BlockSize; int full = FullWidth;
        if (IsSizePreferential)
        {
            if (Format == TextureFormat.Invalid) throw new ResourceLoadException($"Terrain images '{Name}' can't be in the order of the graphics chip");
            var layout = TextureLayout.Smallest(TextureFormatInfo.Get(Format), full, full, Math.Clamp(LevelCount, 1, BitOperations.Log2((uint)full) + 1), out long size, out int log2);
            (Alignment, TexelsSize, BlockHeightLog2) = (0x1000, checked((int)size), log2);
        }
        else
        {
            ulong size = (ulong)full * (ulong)full * (ulong)unit; uint n = (uint)full;
            for (int i = 1; i < LevelCount && n >= 2; i++) { n >>= 1; size += (ulong)n * n * (ulong)unit; }
            (Alignment, TexelsSize, BlockHeightLog2) = (IsRolledOut ? 4 : 0x1000, unchecked((int)(uint)size), 0);
            if (TexelsSize < 0) throw new ResourceLoadException($"Terrain images '{Name}' are too large");
        }
        // 0x7102ad0e64
        BoundsOffset = TexelsSize + 3 & ~3; BoundsSize = 0; if (HasBounds) for (int w = Width; w >= 2; w >>= 1) BoundsSize += (w >> 1) * (w >> 1) * 4;
    }

    /// <summary>From agl's numbers to those of nn::gfx: 0x71008689c4.</summary>
    private static readonly ushort[] Formats =
    [
        0x0, 0x201, 0x203, 0x202, 0x204, 0xa01, 0xa03, 0xa02, 0xa04, 0xa05, 0x901, 0x903, 0x902, 0x904, 0x701, 0x601, 0x301, 0x501, 0x1403, 0x1404, 0x1405, 0x1201, 0x1203, 0x1202,
        0x1204, 0x1205, 0xf05, 0x0, 0x0, 0xb01, 0xb03, 0xb02, 0xb04, 0xb06, 0xe01, 0xe03, 0x1703, 0x1704, 0x1705, 0x1501, 0x1503, 0x1502, 0x1504, 0x1505, 0x1903, 0x1904, 0x1905, 0x1a01,
        0x1a06, 0x1b01, 0x1b06, 0x1c01, 0x1c06, 0x1d01, 0x1d02, 0x1e01, 0x1e02, 0x1f05, 0x1f0a, 0x2001, 0x2006, 0x2d01, 0x2d06, 0x2e01, 0x2e06, 0x2f01, 0x2f06, 0x3001, 0x3006, 0x3101,
        0x3106, 0x3201, 0x3206, 0x3301, 0x3306, 0x3401, 0x3406, 0x3501, 0x3506, 0x3601, 0x3606, 0x3701, 0x3706, 0x3801, 0x3806, 0x3901, 0x3906, 0x3a01, 0x3a06, 0xa07, 0x1407, 0x1307,
        0x1607,
    ];

    public override string ToString() => $"{Name}: {Format} {FullWidth}x{FullWidth}";
}
