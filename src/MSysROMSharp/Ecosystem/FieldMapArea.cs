using System.Numerics;
using MSysROMSharp.IO;

namespace MSysROMSharp.Ecosystem;

/// <summary>The maps of areas, in the order of the exe's table (0x71043eef98).</summary>
public enum FieldMapAreaLayer { Sky, Ground, Cave, MinusField }

/// <summary>
/// "Ecosystem/FieldMapArea/Ground.beco": the area that every place of a map is in, which tells what grows and lives there and what the weather is.
/// The areas are the entries of "Ecosystem/NAME.ecocat.byml" (game::ecosystem::EcosystemResource::initialize 0x7100d6b42c).
/// </summary>
public sealed class FieldMapAreaFile
{
    public const ushort NoArea = 0xffff;
    private const float MaxX = 4999.0f;
    private readonly FileData _data;
    private readonly long _runs;

    public FieldMapAreaFile(ReadOnlyMemory<byte> data)
    {
        _data = new(data, "map area file"); if (_data.U32(0) != 0x00112233) throw _data.Broken("the first number is wrong");
        RowCount = _data.I32(4); Divisor = _data.I32(8); _runs = 0x10 + 4L * RowCount; if (RowCount < 0 || Divisor == 0) throw _data.Broken("it has no rows"); _data.Span(0, _runs);
    }
    /// <summary>8000: one row per metre, from Z = -4000 on.</summary>
    public int RowCount { get; }
    /// <summary>How many metres a row stands for (1).</summary>
    public int Divisor { get; }

    /// <summary>The areas of a row from west (X = -5000) to east, with their lengths in metres.</summary>
    public IReadOnlyList<(ushort Area, short Length)> GetRow(int row)
    {
        var l = new List<(ushort, short)>(); long at = Row(row), end = row + 1 < RowCount ? Row(row + 1) : _data.Length; for (; at < end; at += 4) l.Add((_data.U16(at), _data.I16(at + 2))); return l;
    }
    private long Row(int row) => (uint)row < (uint)RowCount ? _runs + 2L * _data.I32(0x10 + 4L * row) : throw new ArgumentOutOfRangeException(nameof(row));

    /// <summary>The area of a place in the world, <see cref="NoArea"/> if there is none (game::wm::WorldMgrMainField::getBecoMapAreaDataByFieldMapArea 0x710287dcc4).</summary>
    public ushort Find(float x, float z)
    {
        x = x < -5000 ? 0 : (x > MaxX ? MaxX : x) + 5000; z = z < -4000 ? 0 : (z > 4000 ? 4000 : z) + 4000;
        int row = Math.Max(Math.Min(Round(z) / Divisor, RowCount - 2), 0), column = Round(x); if (Divisor == 10) column /= 10;
        long at = Row(row), end = row + 1 < RowCount ? Row(row + 1) : _data.Length;
        for (int sum = 0; at < end; at += 4) { sum += _data.I16(at + 2); if (column < sum) return _data.U16(at); }
        return NoArea;
        static int Round(float v) => (int)(v + (v < 0 ? -0.5f : 0.5f));
    }
    public static string GetPath(FieldMapAreaLayer layer) => $"Ecosystem/FieldMapArea/{((uint)layer > 3 ? FieldMapAreaLayer.Sky : layer)}.beco";
}

/// <summary>A net of heights over the whole of the surface, in metres (whole numbers).</summary>
/// <param name="Kind">0 for the first one, 1 for the others. The game doesn't look at it.</param>
/// <param name="Width">How many cells there are from west (X = -5000) to east.</param>
/// <param name="Depth">How many there are from north (Z = -4000) to south.</param>
/// <param name="CellSize">How many metres long a cell is.</param>
/// <param name="Heights">The same as in the file: rows of 16 bit numbers.</param>
public sealed record AreaHeightGrid(byte Kind, int Width, int Depth, float CellSize, ReadOnlyMemory<byte> Heights)
{
    public ushort this[int x, int z] => (uint)x < (uint)Width && (uint)z < (uint)Depth ? Raw(x + z * Width) : throw new ArgumentOutOfRangeException(nameof(x));
    private ushort Raw(int index) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Heights.Span[(2 * index)..]);

    /// <summary>
    /// The height at a place, smooth over the edges between the cells (part of game::wm::WorldMgrMainField::calcSkyRate 0x710079b3c8).
    /// A cell only leans towards a neighbour that is lower, or for the ground (<paramref name="higher"/>) one that is higher.
    /// </summary>
    public float Sample(float x, float z, bool higher)
    {
        float cx = (x + 5000) / CellSize, cz = (z + 4000) / CellSize, fx = cx - (int)cx, fz = cz - (int)cz; int ix = Floor(cx), iz = Floor(cz), nx = ix + (fx >= 0.5f ? 1 : -1), nz = iz + (fz >= 0.5f ? 1 : -1);
        float tx = Way(fx), tz = Way(fz); ix = Math.Clamp(ix, 0, Width - 1); nx = Math.Clamp(nx, 0, Width - 1); iz = Math.Clamp(iz, 0, Depth - 1); nz = Math.Clamp(nz, 0, Depth - 1);
        return Lean(Lean(this[ix, iz], this[nx, iz], tx), Lean(this[ix, nz], this[nx, nz], tx), tz);
        static float Way(float f) => f >= 0.5f ? f + -0.5f + f + -0.5f : 1f - (f + f);
        float Lean(float a, float b, float t) => (higher ? a <= b : b <= a) ? a + t * (b - a) : a;
        static int Floor(float v) => (int)v - (v < 0 && v != (int)v ? 1 : 0);
    }
}

/// <summary>"WorldMgr/AreaHeight/MainField.beco" (in the boot pack): from which height on one is up in the sky (FUN_7100d692a4).</summary>
public sealed class AreaHeightFile
{
    public const string Path = "WorldMgr/AreaHeight/MainField.beco";
    public AreaHeightFile(ReadOnlyMemory<byte> data)
    {
        var d = _data = new FileData(data, "area height file"); Version = d.U32(0); int count = (int)Math.Min(d.U32(4), 3); var l = new AreaHeightGrid[count]; long at = 8;
        for (int i = 0; i < count; i++) { if (i == 1) _second = at + 4; int w = d.U8(at + 2), h = d.U8(at + 3); l[i] = new(d.U8(at), w, h, i == 2 ? 100 : 500, d.Slice(at + 4, 2L * w * h)); at += 4 + 2 * w * h; }
        Grids = l;
    }
    private readonly FileData _data;
    private readonly long _second;
    public uint Version { get; }
    /// <summary>
    /// The game uses three: cells of 500 m with the height where the sky starts, cells of 500 m of another height (9999: none), and cells of 100 m with the height that the ground reaches.
    /// </summary>
    public IReadOnlyList<AreaHeightGrid> Grids { get; }

    /// <summary>How far a place is up in the sky: 0 on the ground, 1 from the edge of the sky on (game::wm::WorldMgrMainField::calcSkyRate 0x710079b3c8).</summary>
    /// <param name="position">The place in the world.</param>
    /// <param name="margin">SkyMargin of the game::wm::WorldParam. The game takes 150 without one.</param>
    public float GetSkyRate(Vector3 position, float margin = 150)
    {
        float sky = Grids.Count > 0 ? Grids[0].Sample(position.X, position.Z, false) : 1000, ground = Grids.Count > 2 ? Grids[2].Sample(position.X, position.Z, true) : 1000;
        if (sky <= margin + ground) sky = margin + ground;
        return Math.Clamp(1f - (sky - position.Y) / margin, 0, 1);
    }
    /// <summary>The height in the second net (FUN_710287dbf8). 9999 if there is none. At the east and south edge the game goes one cell too far, and so gets what comes next in the file; so does this.</summary>
    public float GetSecondHeight(float x, float z)
    {
        if (Grids.Count < 2) return 9999; var g = Grids[1]; int ix = Math.Clamp((int)MathF.Floor((x + 5000) / 500), 0, g.Width), iz = Math.Clamp((int)MathF.Floor((z + 4000) / 500), 0, g.Depth), i = ix + iz * g.Width;
        return _data.U16(_second + 2L * i);
    }
}
