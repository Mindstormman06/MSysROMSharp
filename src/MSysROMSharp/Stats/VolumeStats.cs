using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using MSysROMSharp.Actor;

namespace MSysROMSharp.Stats;

public readonly record struct Int3(int X, int Y, int Z);

/// <summary>Units that are exchanged when something in the story has happened (game::vstats::PartialUnit, VolumeStats/WorldParam/MainField.game__vstats__WorldParam.bgyml).</summary>
/// <param name="GameData">The entry of the save data, whose file name is that of the folder, too.</param>
/// <param name="IsDefaultOnly">There are no units for it.</param>
/// <param name="AreaMin">The first units it is for.</param>
/// <param name="AreaMax">The last units it is for.</param>
public sealed record VolumeStatsPartial(string GameData, bool IsDefaultOnly, Int3 AreaMin, Int3 AreaMax);

/// <summary>How a scene is divided into units and areas (game::vstats::WorldBase).</summary>
public sealed class VolumeStatsWorld
{
    /// <summary>The folder; null for the surface (game::vstats::MainFieldWorld).</summary>
    public string? Name { get; }
    /// <summary>In meters, or voxels.</summary>
    public Int3 UnitSize { get; }
    public Int3 Origin { get; }
    /// <summary>How many units there are.</summary>
    public Int3 Count { get; }
    /// <summary>How far areas begin before their place. They are 256 a side, so that they overlap.</summary>
    public Int3 Margin { get; }
    /// <summary>From one area to the next.</summary>
    public int AreaSize { get; }

    /// <summary>The surface: these numbers are in the exe.</summary>
    public static readonly VolumeStatsWorld MainField = new(null, new(500, 8000, 500), new(-5000, -4000, -4000), new(20, 1, 16), new(3, 3, 3), 250);

    private VolumeStatsWorld(string? name, Int3 unit, Int3 origin, Int3 count, Int3 margin, int area) => (Name, UnitSize, Origin, Count, Margin, AreaSize) = (name, unit, origin, count, margin, area);

    /// <summary>game::vstats::SingleSceneWorld::initializeFromResContext (0x7101b2d0ac).</summary>
    public VolumeStatsWorld(string name, ReadOnlyMemory<byte> context)
    {
        if (context.Length < 0x48) throw new ResourceLoadException($"Volume stats of '{name}': the context is cut off");
        var i = MemoryMarshal.Cast<byte, int>(context.Span[..0x48]); Int3 At(ReadOnlySpan<int> i, int k) => new(i[k], i[k + 1], i[k + 2]);
        Name = name; UnitSize = At(i, 2); Origin = At(i, 6); Count = At(i, 10); Margin = At(i, 14); AreaSize = i[17];
    }

    /// <summary>The folder for a scene, from the path of its parameters; null if it can't have one.</summary>
    public static string? GetName(string gameBancParam) => gameBancParam.StartsWith("Banc/GameBancParam/", StringComparison.Ordinal) ? RuntimePath.Cut(gameBancParam[19..], 127) : null;
    public static string GetContextPath(string name) => $"VolumeStats/{name}/context.vsts";
    public bool IsInGrid(int x, int y, int z) => x >= 0 && x < Count.X && y >= 0 && y < Count.Y && z >= 0 && z < Count.Z;

    /// <summary>The file of a unit (vtable + 0x48; for the surface 0x71010a95c8).</summary>
    /// <param name="x">Which unit, counted in X.</param>
    /// <param name="z">Which unit, counted in Z.</param>
    /// <param name="partials">For the surface: the parts of the world that have changed, in the order of the parameters. The first that is for the unit counts.</param>
    /// <param name="partial">Which it is, or -1.</param>
    public string GetUnitPath(int x, int z, IReadOnlyList<VolumeStatsPartial?>? partials, out int partial)
    {
        partial = -1; if (Name != null) return $"VolumeStats/{Name}/X{x}_Z{z}.vsts";
        for (int i = 0; i < Math.Min(partials?.Count ?? 0, 32); i++)
        {
            if (partials![i] is not { IsDefaultOnly: false } p || x < p.AreaMin.X || x > p.AreaMax.X || z < p.AreaMin.Z || z > p.AreaMax.Z) continue;
            string folder = RuntimePath.BaseName(p.GameData); if (folder.Length == 0) continue;
            partial = i; return RuntimePath.Cut($"VolumeStats/MainField/{folder}/X{x}_Z{z}.vsts", 255);
        }
        return $"VolumeStats/MainField/X{x}_Z{z}.vsts";
    }
    public string GetUnitPath(int x, int z, IReadOnlyList<VolumeStatsPartial?>? partials = null) => GetUnitPath(x, z, partials, out _);

    /// <summary>The unit that a place is in (game::vstats::Context::query, 0x7101b2eb04).</summary>
    public (int X, int Z) GetUnitAt(Vector3 position) => (Part(VolumeStatsUnit.Floor(position.X) - Origin.X, UnitSize.X), Part(VolumeStatsUnit.Floor(position.Z) - Origin.Z, UnitSize.Z));
    private static int Part(int d, int size) => Div(d, size) + (d >> 31);
    /// <summary>As the console's processor does it: nothing divided by 0 is wrong.</summary>
    internal static int Div(int a, int b) => b == 0 ? 0 : b == -1 ? unchecked(-a) : a / b;
}

/// <summary>What is known of a cube of 4 by 4 by 4 voxels, each of them a meter a side. See <see cref="VolumeStatsResult"/>.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct VolumeStatsEntry(byte InteriorDistance, byte Value1, byte ForestDensity, byte Value3, byte ExteriorCaveDistance, byte Value5, byte Value6, byte Value7,
    byte Value8, byte Value9, byte Value10, byte Value11, ulong CaveHash)
{
    /// <summary>What the game has where there is none.</summary>
    public static readonly VolumeStatsEntry None = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0xff, 0, 0, 0);
}

/// <summary>What is at a place (game::vstats::Area::query, 0x7100a32ec4).</summary>
/// <param name="HasVoxel">Whether there is something at this very voxel.</param>
/// <param name="HasSurface">Whether there is something in its 2 by 2 by 2 voxels.</param>
/// <param name="HasEntry">Whether there is something in its 4 by 4 by 4 voxels.</param>
/// <param name="Info">With <see cref="HasVoxel"/>. Bit 7: inside of a cave; bit 6: indoors. The bits from 10 on belong to the next voxel.</param>
/// <param name="Surface">With <see cref="HasSurface"/>, for 2 by 2 by 2 voxels. The bits from 6 on belong to the next.</param>
/// <param name="Entry">
/// With <see cref="HasEntry"/>, for 4 by 4 by 4 voxels. InteriorDistance: how many meters it is to the way out, in a cave or indoors. ExteriorCaveDistance: how many to a cave.
/// ForestDensity: up to 255. CaveHash: the number of the cave's actor in its map, and of its file in CaveBounding/.
/// </param>
public readonly record struct VolumeStatsResult(bool HasVoxel, bool HasSurface, bool HasEntry, ushort Info, byte Surface, VolumeStatsEntry Entry)
{
    public bool IsInCave => HasVoxel && (Info & 0x80) != 0;
    public bool IsIndoors => HasVoxel && (Info & 0x40) != 0;
}

/// <summary>A cube of 256 voxels a side, as an octree of the voxels that are not empty.</summary>
public sealed class VolumeStatsArea
{
    private readonly ReadOnlyMemory<byte> _d;
    private readonly int[] _level = new int[8], _count = new int[8];
    /// <summary>The place of the first voxel.</summary>
    public Int3 Position { get; }
    /// <summary>Where the parts of it begin in the file, or -1: 10 bits for each voxel, 6 for each 2 by 2 by 2 of them, and entries of 20 bytes.</summary>
    public int VoxelInfoOffset { get; }
    public int SurfaceOffset { get; } = -1;
    public int EntryOffset { get; } = -1;
    private readonly int _voxelInfoSize, _surfaceSize, _entryCount;

    internal VolumeStatsArea(ReadOnlyMemory<byte> data, ref int at, bool hasSurface, Int3 position)
    {
        _d = data; Position = position; int length = Int(at), p = at + 4; at = checked(p + length); if (length < 0) throw Broken();
        for (int k = 0; k < 8; k++) { _count[k] = Int(p); _level[k] = p + 4; p = End(p + 4, 4L * (uint)_count[k]); }
        _voxelInfoSize = Int(at); VoxelInfoOffset = at + 4; at = End(at + 4, (uint)_voxelInfoSize);
        if (!hasSurface) return;
        _surfaceSize = Int(at); SurfaceOffset = at + 4; at = End(at + 4, (uint)_surfaceSize);
        _entryCount = Int(at); EntryOffset = at + 4; at = End(at + 4, 20L * (uint)_entryCount);
    }

    private static ResourceLoadException Broken() => new("Broken volume stats: the file is cut off");
    private int Int(int at) => at >= 0 && at <= _d.Length - 4 ? BinaryPrimitives.ReadInt32LittleEndian(_d.Span[at..]) : throw Broken();
    private int End(int at, long size) => at + size <= _d.Length ? (int)(at + size) : throw Broken();

    /// <summary>
    /// The nodes of a level, from 0 (a single one, of 128 voxels a child) to 7 (whose children are voxels). The low 8 bits: which children there are, as bit x | y &lt;&lt; 1 | z &lt;&lt; 2. The rest:
    /// the first of them in the next level.
    /// </summary>
    public ReadOnlySpan<uint> GetNodes(int level) => MemoryMarshal.Cast<byte, uint>(_d.Span.Slice(_level[level], 4 * _count[level]));
    public int GetNodesOffset(int level) => _level[level];
    public ReadOnlySpan<byte> VoxelInfo => _d.Span.Slice(VoxelInfoOffset, _voxelInfoSize);
    public ReadOnlySpan<byte> Surfaces => SurfaceOffset < 0 ? default : _d.Span.Slice(SurfaceOffset, _surfaceSize);
    public ReadOnlySpan<VolumeStatsEntry> Entries => EntryOffset < 0 ? default : MemoryMarshal.Cast<byte, VolumeStatsEntry>(_d.Span.Slice(EntryOffset, 20 * _entryCount));

    /// <summary>What is at a voxel of the world.</summary>
    public VolumeStatsResult Query(int x, int y, int z)
    {
        x = unchecked(x - Position.X); y = unchecked(y - Position.Y); z = unchecked(z - Position.Z); if ((x | y | z) >>> 8 != 0) return default;
        uint i = 0; VolumeStatsEntry entry = default; byte surface = 0;
        for (int k = 0; k < 8; k++)
        {
            // an empty area has no nodes at all: the game then takes what follows for one, the 0 that says so of the next level
            uint node = (uint)Int((int)Math.Min(_level[k] + 4L * i, int.MaxValue)); int s = 7 - k, child = x >> s & 1 | (y >> s & 1) << 1 | (z >> s & 1) << 2;
            if ((node >> child & 1) == 0) return new(false, k == 7, k >= 6, 0, surface, entry);
            i = (node >> 8) + (uint)BitOperations.PopCount(node & (1u << child) - 1);
            if (k == 5) entry = EntryOffset < 0 ? VolumeStatsEntry.None : i < _entryCount ? Entries[(int)i] : throw new ResourceLoadException("Broken volume stats: an entry is not there");
            if (k == 6 && SurfaceOffset >= 0) surface = (byte)Bits(SurfaceOffset, i * 6, 2);
        }
        return new(true, true, true, (ushort)Bits(VoxelInfoOffset, i * 10, 3), surface, entry);
    }
    /// <summary>What is not of the value itself is not taken off.</summary>
    private uint Bits(int at, uint bit, int bytes)
    {
        long o = at + (long)(bit >> 3); if (o + bytes > _d.Length) throw Broken(); uint v = 0; for (int k = 0; k < bytes; k++) v |= (uint)_d.Span[(int)o + k] << 8 * k; return v >> (int)(bit & 7);
    }
}

/// <summary>A column of the world ("VSTS", game::vstats::Unit::loadResource, 0x7100bdd0f8).</summary>
public sealed class VolumeStatsUnit
{
    /// <summary>How many areas a unit has at most.</summary>
    public const int MaxAreaCount = 128;
    public VolumeStatsWorld World { get; }
    public int X { get; }
    public int Z { get; }
    /// <summary>X first, then Z, then Y.</summary>
    public IReadOnlyList<VolumeStatsArea> Areas { get; }

    public VolumeStatsUnit(VolumeStatsWorld world, int x, int z, ReadOnlyMemory<byte> data)
    {
        World = world; X = x; Z = z; if (data.Length < 8) throw new ResourceLoadException("Broken volume stats: the file is cut off"); var d = data.Span;
        if (d[7] != 10) throw new ResourceLoadException($"Volume stats: version {d[7]} is not the game's (10)");
        int n = d[4] == 0 ? 128 : Math.Min((int)d[4], MaxAreaCount), at = 8; var areas = new VolumeStatsArea[n]; var (w, u, s) = (world, world.UnitSize, world.AreaSize); int nx = Div(u.X, s), nz = Div(u.Z, s), layer = nz * nx;
        for (int i = 0; i < n; i++)
        {
            int rest = i - Div(i, layer) * layer, row = Div(rest, nx);
            areas[i] = new(data, ref at, d[5] == 0, unchecked(new(w.Origin.X + u.X * x + s * (rest - row * nx) - w.Margin.X, w.Origin.Y + s * Div(i, nz * nx) - w.Margin.Y, w.Origin.Z + u.Z * z + s * row - w.Margin.Z)));
        }
        Areas = areas;
        static int Div(int a, int b) => VolumeStatsWorld.Div(a, b);
    }

    /// <summary>game::vstats::Unit::calcAreaIndex (0x71007a807c): the area that a voxel is in, without its margins; -1 outside.</summary>
    public int GetAreaIndex(int x, int y, int z) => GetAreaIndex(World, X, Z, x, y, z);
    /// <summary>The same for the unit <paramref name="unitX"/>, <paramref name="unitZ"/> of a world.</summary>
    public static int GetAreaIndex(VolumeStatsWorld w, int unitX, int unitZ, int x, int y, int z)
    {
        var (u, s) = (w.UnitSize, w.AreaSize); unchecked { x -= w.Origin.X + u.X * unitX; y -= w.Origin.Y; z -= w.Origin.Z + u.Z * unitZ; }
        if (x < 0 || x >= u.X || y < 0 || y >= u.Y || z < 0 || z >= u.Z) return -1;
        int nx = VolumeStatsWorld.Div(u.X, s), nz = VolumeStatsWorld.Div(u.Z, s); return unchecked(VolumeStatsWorld.Div(x, s) + nx * VolumeStatsWorld.Div(y, s) * nz + nx * VolumeStatsWorld.Div(z, s));
    }

    /// <summary>What is at a place of the world (game::vstats::Unit::query, 0x7100a32d1c). Nothing if it is not in this unit.</summary>
    public VolumeStatsResult Query(Vector3 position)
    {
        int x = Floor(position.X), y = Floor(position.Y), z = Floor(position.Z), i = GetAreaIndex(x, y, z);
        return World.IsInGrid(X, 0, Z) && i >= 0 && i < Areas.Count ? Areas[i].Query(x, y, z) : default;
    }

    internal static int Floor(GameFloat f) { int i = (int)(float)f; return f < 0 && f != (float)i ? i - 1 : i; }
}
