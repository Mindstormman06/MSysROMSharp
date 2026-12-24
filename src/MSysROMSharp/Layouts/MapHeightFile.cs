using MSysROMSharp.IO;

namespace MSysROMSharp.Layouts;

/// <summary>The layer of the world that the map screen shows. In front of the name of the files: "S_", "G_", "U_".</summary>
public enum MapHeightLayer { Sky, Ground, Depths }

/// <summary>
/// "UI/Map/HeightMap/G_05-04.bhtmp": how high the ground is in a square kilometre, for the cursor of the map screen (the exe reads it in 0x7100ec24f4).
/// </summary>
public sealed class MapHeightFile
{
    private readonly FileData _data;
    public MapHeightFile(ReadOnlyMemory<byte> data)
    {
        _data = new(data, "map height file"); Width = _data.I32(0); Height = _data.I32(4); if (Width <= 0 || Height <= 0) throw _data.Broken("it has no cells"); if (Width > Height || (long)Width * Height > int.MaxValue) throw _data.Broken("the game would read outside of it"); _data.Span(0x10, 8L * Width * Height);
    }
    /// <summary>How many cells there are from west to east (100) in the kilometre.</summary>
    public int Width { get; }
    /// <summary>How many rows there are (100). The game doesn't use it: it takes the rows to be as long as the cells are wide.</summary>
    public int Height { get; }

    /// <summary>The height of a cell, and whether there is any ground (the file has a number over 0 then).</summary>
    public (float Height, bool HasGround) this[int index] { get { if ((uint)index >= (long)Width * Height) throw new ArgumentOutOfRangeException(nameof(index)); return (_data.F32(0x10 + 8L * index), _data.F32(0x14 + 8L * index) > 0); } }

    /// <summary>The cell of a place in the world. The files go from the north west corner on, the first one at (-6000, -5000).</summary>
    public int GetIndex(float x, float z)
    {
        float step = 1000 / (float)Width; return Cell(x + 12000, step) + Width * Cell(z + 10000, step);
        static int Cell(float v, float step) => (int)((int)MathF.Floor(v) % 1000 / step);
    }
    /// <summary>The height at a place in the part of the world that this file is of.</summary>
    public (float Height, bool HasGround) Find(float x, float z) => this[GetIndex(x, z)];

    /// <summary>The path of the file for a place in the world.</summary>
    public static string GetPath(MapHeightLayer layer, float x, float z)
    {
        char c = layer switch { MapHeightLayer.Ground => 'G', MapHeightLayer.Depths => 'U', _ => 'S' }; return $"UI/Map/HeightMap/{c}_{Up(x / 1000) + 5:00}-{Up(z / 1000) + 4:00}.bhtmp";
        static int Up(float v) => (int)v + (v > 0 && v != (int)v ? 1 : 0);
    }
}
