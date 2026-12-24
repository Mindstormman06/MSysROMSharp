using System.Numerics;
using MSysROMSharp.Banc;
using MSysROMSharp.Byml;

namespace MSysROMSharp.Culling;

/// <summary>A box that a visibility file is for.</summary>
/// <param name="Id">Under 0x400: a square of the surface or, from 0x140 on, of the Depths. From 0x400 on: a cave. From 0x800 on: a special one.</param>
/// <param name="Path">The file. Not all of them exist: the game then takes it that nothing is known.</param>
/// <param name="Origin">The corner with the lowest numbers. It is 500 m long and wide.</param>
/// <param name="LayerCount">How many layers of 500 m there are.</param>
public sealed record CullArea(int Id, string Path, Vector3 Origin, int LayerCount)
{
    /// <summary>The cell for a place. Places outside are moved to the edge first.</summary>
    public (int Layer, int X, int Y, int Z) GetCell(Vector3 p)
    {
        float x = Limit(p.X, Origin.X, Origin.X + 500f), y = Limit(p.Y, Origin.Y, Origin.Y + (float)(LayerCount * 500)), z = Limit(p.Z, Origin.Z, Origin.Z + 500f);
        int at = Floor((y - Origin.Y) / 500f), layer = at < 0 ? 0 : Math.Min(at, LayerCount - 1);
        return (layer, Cell(x - Origin.X), Cell((y - Origin.Y) - (float)(layer * 500)), Cell(z - Origin.Z));
        static float Limit(float v, float low, float high) => low <= v ? (v <= high ? v : high) : low;
        static int Cell(float v) => (uint)Floor(v / 31.25f) > 14 ? 15 : Floor(v / 31.25f);
    }
    internal static int Floor(float v) => (int)v - (v < 0 && v != (int)v ? 1 : 0);
}

/// <summary>A cave with a visibility file of its own.</summary>
/// <param name="Area">Its box.</param>
/// <param name="IsEnabled">The game passes over the others.</param>
/// <param name="InstanceIds">The actors of the map that are this cave: the game takes this area while the player is in one of them.</param>
public sealed record CaveCullArea(CullArea Area, bool IsEnabled, IReadOnlyList<ulong> InstanceIds);

/// <summary>A place with a visibility file of its own.</summary>
/// <param name="Area">Its box.</param>
/// <param name="Center">The middle of the place where it counts.</param>
/// <param name="Size">How large that place is.</param>
/// <param name="Type">Which state of the world it is for: the game only takes those of the types that are switched on.</param>
public sealed record SpecialCullArea(CullArea Area, int Type, Vector3 Center, Vector3 Size);

/// <summary>
/// Which visibility file is for which place (game::cull::ModuleParam, "System/GameCull/CullModuleParam/Default.game__cull__ModuleParam.bgyml").
/// </summary>
public sealed class CullAreas
{
    private static readonly ulong[] Extra = [0x34d6d2a7c314c9a2, 0x70df635739434358, 0x4a1007bf18573643, 0x167d60be23c83fee, 0x57a934f84e651465, 0xad779c980a25a69a, 0x1b992b257e838f22, 0xcc6d126ad0b8b96a, 0xb253dec465264b6c, 0xce21d216718a4680, 0x22255870fc6656de];
    public const string ParameterPath = "System/GameCull/CullModuleParam/Default.game__cull__ModuleParam.bgyml";
    private readonly Dictionary<string, ulong[]> _ignored = [];

    /// <param name="param">The parameters with the built-in defaults.</param>
    public CullAreas(ByamlNode param)
    {
        Caves = [.. List(param["CustomCullInfos"]).Select((n, i) => new CaveCullArea(new(0x400 + i, Path(n), Vector(n["AreaOffset"]), Int(n["YDivNum"])), n["Enable"]?.Value is true, Ids(n["InstanceID"])))];
        Specials = [.. List(param["SpecialCullInfos"]).Select((n, i) => { var corner = Vector(n["LeftUpPosition"]); return new SpecialCullArea(new(0x800 + i, Path(n), new(corner.X, 0, corner.Y), 6), Int(n["ResourceTypeIndex"]), Vector(n["CenterPosition"]), Vector(n["Scale"])); })];
        if (param["IgnoreIDInfoDict"] is { IsDictionary: true } d) foreach (var (k, v) in d.AsDictionary) _ignored[k] = Ids(v["IgnoreIDInfoList"]);
        static string Path(ByamlNode n) => $"Cull/{n["ResourceName"]?.Value}.bcul";
    }
    private static List<ByamlNode> List(ByamlNode? n) => n is { IsArray: true } ? n.AsArray : [];
    private static ulong[] Ids(ByamlNode? n) => [.. List(n).Select(x => x.Value is IConvertible c ? unchecked((ulong)(c is ulong u ? u : (ulong)c.ToInt64(null))) : 0)];
    private static int Int(ByamlNode? n) => n?.Value is IConvertible c ? c.ToInt32(null) : 0;
    private static Vector3 Vector(ByamlNode? n) => new(Float(n?["X"]), Float(n?["Y"]), Float(n?["Z"]));
    private static float Float(ByamlNode? n) => n?.Value is IConvertible c ? c.ToSingle(null) : 0;

    /// <summary>By their number, 0x400 less than the <see cref="CullArea.Id"/>.</summary>
    public IReadOnlyList<CaveCullArea> Caves { get; }
    public IReadOnlyList<SpecialCullArea> Specials { get; }

    /// <summary>The square of the surface (Y from 0 on) or of the Depths that a place is in.</summary>
    /// <param name="p">The place in the world.</param>
    /// <param name="isDepths">Null: goes by the height, as in the game most of the time.</param>
    public static CullArea GetSquare(Vector3 p, bool? isDepths = null)
    {
        uint c = (uint)(CullArea.Floor(p.X / 1000f) + 5), r = (uint)(CullArea.Floor(p.Z / 1000f) + 4); if (c > 8) c = 9; if (r > 6) r = 7;
        float x = c * 1000f + -5000f, z = r * 1000f + -4000f; bool east = CullArea.Floor((p.X - x) / 500f) != 0, south = CullArea.Floor((p.Z - z) / 500f) != 0, below = isDepths ?? !(p.Y >= 0);
        int id = (east ? 1 : 0) | (south ? 2 : 0) | (int)(c + r * 10) * 4 + (below ? 0x140 : 0); return new(id, GetPath(id), new(x + (east ? 500 : 0), below ? -2000 : 0, z + (south ? 500 : 0)), below ? 4 : 6);
    }
    /// <summary>The path for a number under 0x400, "Cull/MainField/A-1_X0Z0.bcul" (game::cull::CullingModule::getResourceName 0x710108c188).</summary>
    public static string GetPath(int id) { int n = id % 0x140, square = n >> 2; return $"Cull/{(id < 0x140 ? "MainField" : "MinusField")}/{(char)('A' + square % 10)}-{square / 10 + 1}_X{n & 1}Z{n >> 1 & 1}.bcul"; }

    /// <summary>
    /// The area for a place: a special one, else the cave that the player is in, else the square.
    /// </summary>
    /// <param name="p">The place in the world.</param>
    /// <param name="caveId">The instance hash of the cave that the player is in.</param>
    /// <param name="specialTypes">A bit for each <see cref="SpecialCullArea.Type"/> that is switched on.</param>
    /// <param name="isDepths">Null: goes by the height.</param>
    public CullArea Find(Vector3 p, ulong? caveId = null, uint specialTypes = 0, bool? isDepths = null)
    {
        foreach (var s in Specials) if ((specialTypes >> (s.Type & 0x1f) & 1) != 0 && IsWithin(s, p)) return s.Area;
        if (caveId is { } id) foreach (var c in Caves) if (c.IsEnabled && c.InstanceIds.Contains(id)) return c.Area;
        return GetSquare(p, isDepths);
    }
    private static bool IsWithin(SpecialCullArea s, Vector3 p) => In(p.X, s.Center.X, s.Size.X) && In(p.Y, s.Center.Y, s.Size.Y) && In(p.Z, s.Center.Z, s.Size.Z) && IsWithinTower(p);
    // isWithinSpecialCullArea 0x710108c54c: all of them also have to be in this one box, 800 m long and turned by 45 degrees
    private static readonly Matrix34 Tower = Matrix34.FromRotateTranslate(new(0, BitConverter.Int32BitsToSingle(0x3f490fdb), 0), new(BitConverter.Int32BitsToSingle(unchecked((int)0xc58d68cd)), 250, 3570));
    private static bool IsWithinTower(Vector3 p)
    {
        GameFloat x = p.X - Tower[3], y = p.Y - Tower[7], z = p.Z - Tower[11];
        for (int i = 0; i < 3; i++) { GameFloat a = Tower[i] * 800f, b = Tower[4 + i] * 800f, c = Tower[8 + i] * 800f, size = a * a + b * b + c * c, d = x * a + y * b + z * c; if (!(MathF.Abs(d) <= size * 0.5f)) return false; }
        return true;
    }
    private static bool In(float v, float c, float size) => c - size * 0.5f <= v && v <= c + size * 0.5f;

    /// <summary>What can be seen from a place, with its flags (<see cref="CullFile.Find"/>), without what the game leaves out.</summary>
    /// <param name="area">The area, from <see cref="Find"/>.</param>
    /// <param name="file">Its file.</param>
    /// <param name="p">The place in the world.</param>
    public IReadOnlyDictionary<ulong, bool> GetVisible(CullArea area, CullFile file, Vector3 p) { var cell = area.GetCell(p); return file.Find(area, cell, GetIgnored(area, cell)); }

    /// <summary>What the game leaves out of the lists of an area. It has a few more for two cells built in.</summary>
    /// <param name="area">The area.</param>
    /// <param name="cell">The cell: <see cref="CullArea.GetCell"/>.</param>
    public IReadOnlySet<ulong> GetIgnored(CullArea area, (int Layer, int X, int Y, int Z) cell)
    {
        var l = new HashSet<ulong>(_ignored.GetValueOrDefault(area.Id.ToString(), [])); int key = CullFile.GetKey(4, cell.X, cell.Y, cell.Z) | 0x10;
        if (cell.Layer == 0 && (area.Id == 0x4a && key == 0x9ff || area.Id == 0x4b && key == 0x9f0)) l.UnionWith(Extra); return l;
    }
}
