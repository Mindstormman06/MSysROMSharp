using System.Numerics;

namespace MSysROMSharp.Terrain;

/// <summary>What the ground can be made of at a place; images of <see cref="TerrainImageType.Material"/> have the numbers of these. Names as in the XML form of a scene (0x710243a718).</summary>
/// <param name="Index">mat_index</param>
/// <param name="TextureIndex">tex_index: which image of the ground's texture arrays. The game sets it anew from the table that comes with those textures
/// (tera::Scene::updateMaterialInfo, 0x7100dcd11c).</param>
/// <param name="ScaleU">uv_scale</param>
/// <param name="ScaleV">uv_scale</param>
/// <param name="FabricationMicro">fabrication_micro</param>
/// <param name="FabricationTiling">fabrication_tilling</param>
/// <param name="HeightCorrection">height_correction</param>
/// <param name="Color">color</param>
public sealed record TerrainMaterial(int Index, int TextureIndex, float ScaleU, float ScaleV, float FabricationMicro, float FabricationTiling, float HeightCorrection, Vector3 Color);

/// <summary>An image that an area has.</summary>
public sealed class TerrainAreaImage
{
    /// <summary>Its kind. Null if the scene does not have the kind.</summary>
    public TerrainImageInfo? Info { get; internal init; }
    /// <summary>edited</summary>
    public bool IsEdited { get; internal init; }
    /// <summary>For heights and water, the lowest and highest in the image, as the game keeps them: in steps of 1/16384. 0 for others.</summary>
    public short RawMin { get; internal init; }
    public short RawMax { get; internal init; }
    public float Min => RawMin * 6.1035156e-05f;
    public float Max => RawMax * 6.1035156e-05f;
}

/// <summary>A square of the ground (tera::Area), one of a tree: every level has a fourth of the one before, with images of the same size, so four times as fine.</summary>
public sealed class TerrainArea
{
    /// <summary>The place in <see cref="TerrainScene.Areas"/>.</summary>
    public int Index { get; internal set; } = 0xffff;
    /// <summary>How many were made before it, while the file was read.</summary>
    public int Serial { get; internal set; } = 0x7fffffff;
    /// <summary>The name in the file, which is the one its images have in archives: "5000000000".</summary>
    public string Name { get; internal set; } = "";
    /// <summary>Levels below the root.</summary>
    public int Depth { get; internal set; }
    /// <summary>Which child of its parent it is, two bits for every level: 0 and 1 for x, 0 and 2 for z. The last two bits are its own.</summary>
    public uint Path { get; internal set; }
    /// <summary>visibility</summary>
    public bool IsVisible { get; internal set; } = true;
    /// <summary>The kinds of image it has, by <see cref="TerrainImageInfo.Index"/>.</summary>
    public uint ImageMask { get; internal set; }
    public IReadOnlyList<TerrainAreaImage> Images => ImageList;
    public TerrainArea? Parent { get; internal set; }
    /// <summary>Four: at lower x and z, higher x, higher z, and higher both. Null where there is none.</summary>
    public IReadOnlyList<TerrainArea?> Children => ChildList;
    /// <summary>Which child of its parent it is. 4 for the root.</summary>
    public int ChildIndex { get; internal set; } = 4;

    internal TerrainAreaImage[] ImageList = [];
    internal readonly TerrainArea?[] ChildList = new TerrainArea?[4];

    public bool Has(TerrainImageInfo info) => (ImageMask >> info.Index & 1) != 0;
    public override string ToString() => Name;
}
