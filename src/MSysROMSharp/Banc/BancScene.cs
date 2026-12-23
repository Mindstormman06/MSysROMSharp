using System.Numerics;
using MSysROMSharp.Actor;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;
using MSysROMSharp.Param;

namespace MSysROMSharp.Banc;

/// <summary>A map file of a scene, and the place the game loads it into.</summary>
/// <param name="Entity">The number of the BancEntity. The game keeps one for each file it may load, see <see cref="BancScene"/>.</param>
/// <param name="Path">As the game asks for it, "Work/Banc/Scene/….bcett.json".</param>
public sealed record BancSceneFile(int Entity, string Path)
{
    /// <summary>In the romfs. The game goes on without a file that is not there.</summary>
    public string ResourcePath => BancPath.ToResource(Path);
}

/// <summary>What the game marks a placemark with when it reads it (OutputPlacemark +0x59). Some it knows by name.</summary>
[Flags]
public enum BancPlacemarkFlags
{
    /// <summary>In the field below.</summary>
    Minus = 1,
    /// <summary>Loads with more priority than others: two of the sky islands.</summary>
    Urgent = 2,
    /// <summary>Takes up less than 40,000,000 m³, or is one of two that are named. Loads with less priority than others.</summary>
    Small = 4,
    /// <summary>In the folder of the castle.</summary>
    Castle = 8,
    /// <summary>One sky island and one cave (Pln_Fld_Zora_AncientFacility__01_01).</summary>
    Special10 = 0x10,
    /// <summary>One sky island.</summary>
    Special20 = 0x20,
    /// <summary>Six of the sky islands.</summary>
    Special40 = 0x40
}

/// <summary>A sky island, cave, chasm or large dungeon: a map of its own inside a field (game::banc::OutputPlacemark, 0x7100ed54bc).</summary>
public sealed class BancPlacemark
{
    internal BancPlacemark(ParamStruct p, int index, BancPlacemarkFlags flags)
    {
        Param = p; Index = index; Flags = flags; BaseName = p.Read("BaseName").Value as string ?? ""; Min = BancScene.Vector(p.Read("AabbMin")); Max = BancScene.Vector(p.Read("AabbMax")); Position = BancScene.Vector(p.Read("Position"));
        Radius = Convert.ToSingle(p.Read("Radius").Value); FlagHash = Convert.ToUInt32(p.Read("FlagHash").Value); Priority = (sbyte)Convert.ToInt32(p.Read("Priority").Value); FarActorPath = p.Read("MergedActorFar").Value as string ?? "";
        Vector3 min = Min, max = Max;
        for (int i = 0; i < 3; i++) { var d = (GameFloat)max[i] - min[i]; if (d > 0 && d < 100) { d = (100 - d) * 0.5f; min[i] -= d; max[i] += d; } }
        LoadMin = min; LoadMax = max;
    }

    internal ParamStruct Param { get; }
    /// <summary>The number among those of its kind.</summary>
    public int Index { get; }
    public string BaseName { get; }
    public BancPlacemarkFlags Flags { get; }
    public Vector3 Min { get; }
    public Vector3 Max { get; }
    /// <summary>The same box, but at least 100 m wide in each direction. The game goes by this one when it looks who is near.</summary>
    public Vector3 LoadMin { get; }
    public Vector3 LoadMax { get; }
    public Vector3 Position { get; }
    public float Radius { get; }
    /// <summary>The entry of the save data that is true while the player is there. Large dungeons load by it.</summary>
    public uint FlagHash { get; }
    public int Priority { get; }
    /// <summary>"MergedActorFar": what is drawn in its place from afar.</summary>
    public string FarActorPath { get; }

    public override string ToString() => BaseName;
}

/// <summary>
/// The 2 by 2 cells around a position whose "_Dynamic" files are loaded. Give the last one to <see cref="BancScene.Around"/> to stay with
/// its cells as long as the game does.
/// </summary>
/// <remarks>HalfX, HalfZ: the position in half cells (BancLoadMgr +0xed18).</remarks>
public readonly record struct BancCellWindow(int HalfX, int HalfZ, int MinX, int MinZ, int MaxX, int MaxZ)
{
    public bool Contains(int x, int z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
}

/// <summary>
/// Which map files make up a scene, by its GameBancParam. As in game::scene::component::BancLoadMgr: setup (0x7100ed3214),
/// initializeOutputPlacemarks (0x7100ed39c0), loadBanc (0x7100b12aa0), loadDynamicBancEntitiesByPos (0x7100b1cf84).
/// A scene has either one map (<see cref="MainPath"/>), or a field of cells with sky islands, caves, chasms and dungeons, and maybe a second
/// field below. This says what is in which file. When to load it is up to who runs the scene.
/// </summary>
public sealed class BancScene
{
    private const int MaxPlacemarks = 0x13c;
    private static readonly ParamType List = ParamSchema.Default.Find("game__banc__OutputPlacemarkParamList")!, SmallDungeon = ParamSchema.Default.Find("game__scene__SmallDungeonParam")!;
    private readonly IReadOnlyDictionary<string, string> _main, _minus;
    private readonly List<BancPlacemark> _skies = new(), _caves = new(), _deepHoles = new(), _dungeons = new();

    /// <summary>The GameBancParam. The rest of it is for others than the maps.</summary>
    public GeneralFormatDocument Param { get; }
    public GeneralFormatDocument? SmallDungeonParam { get; }
    /// <summary>The map of a scene without cells, "Work/Banc/Scene/….bcett.json". Empty if there are cells.</summary>
    public string MainPath { get; }
    public bool UsesStatic { get; }
    public bool UsesDynamic { get; }
    public int WorldMinX { get; }
    public int WorldMinZ { get; }
    /// <summary>The size of a cell.</summary>
    public int UnitX { get; }
    public int UnitZ { get; }
    public int Columns { get; }
    public int Rows { get; }
    /// <summary>There is a field below, which counts for positions under <see cref="MinusLoadHeight"/>.</summary>
    public bool HasMinusField { get; }
    public float MinusLoadHeight { get; }

    /// <summary>Sky islands and the castle.</summary>
    public IReadOnlyList<BancPlacemark> Skies => _skies;
    public IReadOnlyList<BancPlacemark> Caves => _caves;
    public IReadOnlyList<BancPlacemark> DeepHoles => _deepHoles;
    /// <summary>First those of the main field, then those of the field below.</summary>
    public IReadOnlyList<BancPlacemark> LargeDungeons => _dungeons;

    /// <param name="param">A GameBancParam.</param>
    /// <param name="load">Loads a parameter document by its path, or gives null.</param>
    public BancScene(GeneralFormatDocument param, Func<string, GeneralFormatDocument?> load)
    {
        Param = param; var p = param.Root; if (!p.IsValue("BancUseStatic")) throw new InvalidDataException($"{param.ResourcePath} is not a GameBancParam");
        _main = Paths("Banc"); _minus = Paths("MinusBanc"); HasMinusField = _minus.Count > 0; MainPath = RuntimePath.Cut(_main.GetValueOrDefault("Main", ""), 255);
        UsesStatic = p.Read("BancUseStatic").Value is true; UsesDynamic = p.Read("BancUseDynamic").Value is true; MinusLoadHeight = Convert.ToSingle(p.Read("MinusBancLoadHeight").Value);
        int[] min = Whole("WorldAabbMin"), max = Whole("WorldAabbMax"), unit = Whole("BancUnitSize");
        WorldMinX = min[0]; WorldMinZ = min[2]; (UnitX, UnitZ) = unit[0] == 0 && unit[1] == 0 ? (max[0] - min[0], max[2] - min[2]) : (unit[0], unit[1]);
        Columns = UnitX == 0 ? 0 : (max[0] - min[0]) / UnitX; Rows = UnitZ == 0 ? 0 : (max[2] - min[2]) / UnitZ;
        if (p.Read("SmallDungeonParamRef").Value is string { Length: > 0 } small && load(small) is { } d && d.Type.IsDerivedFrom(SmallDungeon)) SmallDungeonParam = d;
        ReadPlacemarks(load);

        Dictionary<string, string> Paths(string name) => (p.GetComposite(name) as ParamValueMap)?.All().Values.ToDictionary(e => e.Key, e => e.Value?.Value as string ?? "", StringComparer.Ordinal) ?? new();
        int[] Whole(string name) { var n = p.Read(name); return [Convert.ToInt32(n["X"]?.Value), Convert.ToInt32(n["Y"]?.Value), Convert.ToInt32(n["Z"]?.Value)]; }
    }

    internal static Vector3 Vector(ByamlNode n) => new(Convert.ToSingle(n["X"]?.Value), Convert.ToSingle(n["Y"]?.Value), Convert.ToSingle(n["Z"]?.Value));

    private void ReadPlacemarks(Func<string, GeneralFormatDocument?> load)
    {
        List<(ParamStruct P, int Type)> main = Read("MainFieldList"), minus = Read("MinusFieldList"); minus.RemoveAll(e => e.Type != 3);
        if (main.Count(e => e.Type is >= 0 and <= 4) + minus.Count >= MaxPlacemarks) return;      // the game has room for one less
        foreach (var (p, type) in main)
        {
            string name = p.Read("BaseName").Value as string ?? ""; uint h = Murmur3.Hash(name); BancPlacemarkFlags f = 0;
            switch (type)
            {
                case 0: Add(_caves, name == "Pln_Fld_Zora_AncientFacility__01_01" ? BancPlacemarkFlags.Special10 : 0); break;
                case 1 or 4:
                    Vector3 a = Vector(p.Read("AabbMin")), b = Vector(p.Read("AabbMax"));
                    if (h is 0x7d76f9e4 or 0x3f95b073) f |= BancPlacemarkFlags.Urgent;
                    if (type != 4 && (h is 0x26082ff9 or 0x5b251d98 || (b.Z - a.Z) * (b.Y - a.Y) * (b.X - a.X) < 40000000f)) f |= BancPlacemarkFlags.Small;
                    if (type == 4) f |= BancPlacemarkFlags.Castle;
                    if (h == 0x7d76f9e4) f |= BancPlacemarkFlags.Special10;
                    if (h == 0x736d6750) f |= BancPlacemarkFlags.Special20;
                    if (h is 0x7d76f9e4 or 0x8290535d or 0xa70ed949 or 0x3f95b073 or 0x3abc95b1 or 0xeb153066) f |= BancPlacemarkFlags.Special40;
                    Add(_skies, f); break;
                case 2: Add(_deepHoles, 0); break;
                case 3: Add(_dungeons, 0); break;
            }
            void Add(List<BancPlacemark> to, BancPlacemarkFlags flags) => to.Add(new(p, to.Count, flags));
        }
        foreach (var (p, _) in minus) _dungeons.Add(new(p, _dungeons.Count, BancPlacemarkFlags.Minus));

        List<(ParamStruct, int)> Read(string name)
        {
            var all = new List<(ParamStruct, int)>();
            foreach (var path in (Param.Root.GetComposite(name) as ParamValueList)?.All() ?? [])
                if (path?.Value is string s && load(s) is { } d && d.Type.IsDerivedFrom(List)) foreach (var e in (d.Root.GetComposite("List") as ParamList)?.Elements ?? []) all.Add((e, e.EnumValue("Type")));
            return all;
        }
    }

    // ---------------------------------------------------------------- files

    private int Cells => Columns * Rows;
    private int AfterCells => 2 + (_deepHoles.Count + Cells * 2) * 2;                       // where the entities of the sky start
    private int AfterCaves => AfterCells + (_skies.Count + _caves.Count) * 2;

    /// <summary>
    /// The files the game loads at the start (loadBanc), in its order: "_Static" for the whole scene. For a field of cells: all its cells, the
    /// view of the distance, for the main field all sky islands and caves, and all chasms, these with their "_Dynamic" file.
    /// </summary>
    /// <param name="minus">The field below, not the main one. The game loads the one the player is in, see <see cref="IsInMinusField"/>.</param>
    /// <param name="chasms">False for when the player goes from one field to the other. The chasms belong to both, and are there already.</param>
    public IEnumerable<BancSceneFile> StartFiles(bool minus = false, bool chasms = true)
    {
        if (!UsesStatic) yield break;
        if (MainPath.Length > 0) { yield return new(1, BancPath.Static(MainPath)); yield break; }
        for (int x = 0; x < Columns; x++) for (int z = 0; z < Rows; z++) if (StaticFile(x, z, minus) is { } f) yield return f;
        if ((minus ? _minus : _main).TryGetValue("_DistanceView", out var view)) yield return new((minus ? 1 : 0) + _deepHoles.Count * 2, BancPath.Static(view));
        if (!minus) foreach (var p in _skies.Concat(_caves)) yield return StaticFile(p);
        if (chasms) foreach (var p in _deepHoles) { yield return StaticFile(p); yield return DynamicFile(p); }
    }

    /// <summary>For a scene without cells: the "_Dynamic" file, or the map as it is if the scene has neither kind. Null if there is nothing (more) to load.</summary>
    public BancSceneFile? MainDynamicFile => MainPath.Length == 0 ? null : UsesDynamic ? new(2, BancPath.Dynamic(MainPath)) : UsesStatic ? null : new(1, MainPath);

    /// <summary>The name of a cell, "A-1" to "J-8" in the main field.</summary>
    public static string CellName(int x, int z) => $"{(char)(byte)('A' + x)}-{(char)(byte)('1' + z)}";

    /// <summary>Null if there is no such cell.</summary>
    public BancSceneFile? StaticFile(int x, int z, bool minus = false) => Cell(x, z, minus) is { } p ? new(CellEntity(x, z, minus), BancPath.Static(p)) : null;
    /// <summary>Null if there is no such cell. The game loads those that are <see cref="Around"/> the player, if the scene <see cref="UsesDynamic"/>.</summary>
    public BancSceneFile? DynamicFile(int x, int z, bool minus = false) => Cell(x, z, minus) is { } p ? new(CellEntity(x, z, minus) + Cells, BancPath.Dynamic(p)) : null;

    private string? Cell(int x, int z, bool minus) => x < 0 || z < 0 || x >= Columns || z >= Rows ? null : (minus ? _minus : _main).GetValueOrDefault(CellName(x, z));
    private int CellEntity(int x, int z, bool minus) => 2 + _deepHoles.Count * 2 + Columns * z + x + (minus ? Cells * 2 : 0);

    /// <summary>The "_Static" file of one of the placemarks of this scene. Those of large dungeons load only with the dungeon.</summary>
    public BancSceneFile StaticFile(BancPlacemark p) => File(p, false);
    /// <summary>The "_Dynamic" file. The game loads it when the player is near, that of a chasm at the start.</summary>
    public BancSceneFile DynamicFile(BancPlacemark p) => File(p, true);

    private BancSceneFile File(BancPlacemark p, bool dynamic)
    {
        var (list, folder, first) = Is(_skies) ? (_skies, p.Flags.HasFlag(BancPlacemarkFlags.Castle) ? "MainField/Castle" : "MainField/Sky", AfterCells) : Is(_caves) ? (_caves, "MainField/Cave", AfterCells + _skies.Count * 2)
            : Is(_deepHoles) ? (_deepHoles, "MainField/DeepHole", 0) : Is(_dungeons) ? (_dungeons, p.Flags.HasFlag(BancPlacemarkFlags.Minus) ? "MinusField/LargeDungeon" : "MainField/LargeDungeon", AfterCaves)
            : throw new ArgumentException($"{p} is not in this scene");
        // of large dungeons only one is there at a time, with room for 5 files of each kind
        int entity = list == _dungeons ? first + (dynamic ? 5 : 0) : first + p.Index + (dynamic ? list.Count : 0);
        return new(entity, RuntimePath.Cut($"Work/Banc/Scene/{folder}/{p.BaseName}{(dynamic ? "_Dynamic" : "_Static")}.bcett.json", 255));
        bool Is(List<BancPlacemark> l) => p.Index < l.Count && l[p.Index] == p;
    }

    /// <summary>The cells whose "_Dynamic" files belong to a position. <paramref name="last"/>: what this gave before; the default at the start.</summary>
    public BancCellWindow Around(Vector3 position, BancCellWindow last = default)
    {
        int hx = Half(position.X, WorldMinX, UnitX, Columns, last.HalfX), hz = Half(position.Z, WorldMinZ, UnitZ, Rows, last.HalfZ);
        var (x0, x1) = Range(hx, Columns); var (z0, z1) = Range(hz, Rows);
        return new(hx, hz, x0, z0, x1, z1);

        static int Half(GameFloat at, int min, int unit, int count, int last)
        {
            GameFloat d = at - min, h = (d + d) / unit, quarter = unit * 0.25f;
            // it has to be a bit outside of the last half cell
            if (!(Math.Abs((float)(quarter + ((float)(last * unit) * 0.5f + min) - at)) > quarter * 1.1f)) return last;
            int i = (int)h; if (h < 0 && h != i) i--;
            return Math.Max(0, Math.Min(i, count * 2 - 1));
        }
        static (int, int) Range(int half, int count) => half == 0 ? (0, 1) : half == count * 2 - 1 ? (count - 2, count - 1) : (half & 1) == 0 ? ((half >> 1) - 1, half >> 1) : (half >> 1, (half >> 1) + 1);
    }

    /// <summary>If a position belongs to the field below (loadByTraversePos, 0x710128dc1c).</summary>
    public bool IsInMinusField(Vector3 position) => HasMinusField && (GameFloat)position.Y < MinusLoadHeight;
}
