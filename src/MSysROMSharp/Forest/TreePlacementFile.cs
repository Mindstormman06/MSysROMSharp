using System.Numerics;
using MSysROMSharp.IO;

namespace MSysROMSharp.Forest;

/// <summary>A tree that stands somewhere.</summary>
/// <param name="Kind">Its place in <see cref="TreeInfoFile.Kinds"/>.</param>
/// <param name="Position">The place in the world.</param>
/// <param name="Rotation">Angles in radians.</param>
/// <param name="Scale">Its size.</param>
/// <param name="Slope">How it leans, from -0.5 to 0.5 (TreeBase::getVertexInfo 0x71007d188c).</param>
/// <param name="Hash">The hash of the actor that stands in its place from close up, as in the map files.</param>
/// <param name="Flag1">The exe sets flag 1 of the tree for it.</param>
/// <param name="IsActorOnly">It is not drawn as part of the forest.</param>
/// <param name="Flag2">The exe sets flag 2 of the tree for it.</param>
/// <param name="Shade">How light it is, as in the file.</param>
public readonly record struct PlacedTree(int Kind, Vector3 Position, Vector3 Rotation, float Scale, Vector2 Slope, ulong Hash, bool Flag1, bool IsActorOnly, bool Flag2, float Shade)
{
    /// <summary>How light the game makes it: 0 to 255. All trees of the plateau where the game starts are fully light.</summary>
    public byte Brightness
    {
        get
        {
            float v = Math.Clamp(Shade * 1.3f, 0, 1); var p = Position;
            if (p.X >= -200 && p.X <= 900 && p.Y >= -200 && p.Y <= 400 && p.Z > -2650 && p.Z < -1700) v = 1;
            return (byte)(int)(v * 255);
        }
    }
}

/// <summary>
/// "Forest/MainField/Default.blwp": where the trees are that are drawn as a forest. They are sorted by cells of 250 m, with four layers of height
/// (game::forest::Scene::initialize 0x71012795dc).
/// </summary>
public sealed class TreePlacementFile
{
    public const int LayerCount = 4, RowCount = 8, ColumnCount = 10, PartCount = 16;
    private static readonly float[] MainLayers = [0, 400, 800, 1200], MinusLayers = [-3000, -2000, -800, -400];
    private readonly int[] _firsts = new int[LayerCount * RowCount * ColumnCount * PartCount];
    private readonly int[] _counts;
    private readonly FileData _data;
    private readonly PlacedTree?[] _trees;

    public TreePlacementFile(ReadOnlyMemory<byte> data)
    {
        _data = ForestFile.Open(data); _counts = new int[_firsts.Length]; int sum = 0;
        for (int i = 0; i < _counts.Length; i++) { _counts[i] = _data.I32(0x504 + 4 * i); _firsts[i] = sum; sum = unchecked(sum + _counts[i]); }
        if (sum < 0) throw _data.Broken(); _data.Span(0x5504, 0x38L * sum); Count = sum; _trees = new PlacedTree?[Count];
    }
    /// <summary>What all cells have together. The number at the start of the file, as in the other forest files, is 0.</summary>
    public int Count { get; }
    public PlacedTree this[int index]
    {
        get
        {
            if (_trees[index] is { } t) return t; long at = 0x5504 + 0x38L * index; var d = _data;
            t = new((int)d.U32(at), d.Vec3(at + 4), d.Vec3(at + 0x10), d.F32(at + 0x1c), d.Vec2(at + 0x20), d.U64(at + 0x28), d.I16(at + 0x30) != 0, d.U8(at + 0x32) != 0, d.U8(at + 0x33) != 0, d.F32(at + 0x34)); _trees[index] = t; return t;
        }
    }

    /// <summary>
    /// The trees of a part of the world: the first one and how many. <paramref name="column"/> and <paramref name="row"/> count kilometres from the north west corner,
    /// <paramref name="part"/> is 1 for the east half of a quarter, 2 for the south half of it, 4 for an east quarter, 8 for a south one.
    /// </summary>
    public (int First, int Count) GetCell(int layer, int row, int column, int part)
    {
        if ((uint)layer >= LayerCount || (uint)row >= RowCount || (uint)column >= ColumnCount || (uint)part >= PartCount) throw new ArgumentOutOfRangeException(nameof(layer));
        int i = ((layer * RowCount + row) * ColumnCount + column) * PartCount + part; return (_firsts[i], _counts[i]);
    }

    /// <summary>From which height on each layer goes (cBaseHeights). A tree under the second height is in the first layer.</summary>
    public static IReadOnlyList<float> GetBaseHeights(ForestMap map) => map == ForestMap.MinusField ? MinusLayers : MainLayers;

    /// <summary>The cell that a place is in (0x71010d213c).</summary>
    public static (int Layer, int Row, int Column, int Part) GetCellAt(ForestMap map, Vector3 p)
    {
        var h = GetBaseHeights(map); int layer = p.Y < h[1] ? 0 : p.Y < h[2] ? 1 : p.Y < h[3] ? 2 : 3; float x = p.X / 1000, z = p.Z / 1000;
        int c = Under(x) + 5, r = Under(z) + 4; float px = p.X - Floor(x) * 1000f, pz = p.Z - Floor(z) * 1000f, qx = px >= 500 ? 500 : 0, qz = pz >= 500 ? 500 : 0;
        return (layer, Math.Clamp(r, 0, 7), Math.Clamp(c, 0, 9), (qx > 0 ? 4 : 0) | (qz > 0 ? 8 : 0) | (px - qx >= 250 ? 1 : 0) | (pz - qz >= 250 ? 2 : 0));
        static int Floor(float v) => (int)v - (v < 0 && v != (int)v ? 1 : 0);
        static int Under(float v) => (int)v - (v <= 0 && v != (int)v ? 1 : 0);
    }
}
