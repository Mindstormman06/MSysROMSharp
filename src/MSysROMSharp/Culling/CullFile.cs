using System.Numerics;
using MSysROMSharp.IO;

namespace MSysROMSharp.Culling;

/// <summary>What is known of something from a place.</summary>
/// <param name="Id">The instance hash of the actor, as in the map files.</param>
/// <param name="IsFull">The exe sets both flags of it, else only the second one.</param>
public readonly record struct VisibleActor(ulong Id, bool IsFull);

/// <summary>
/// ".bcul": what can be seen from where, worked out beforehand (game::cull::CullingModule::updateByPosition 0x7101089354). A file is for a square of 500 m with one or more
/// layers of 500 m on top of each other. Each layer is split in halves four times, so that the smallest cell is 31.25 m; a cell lists what isn't in the larger ones around it.
/// </summary>
public sealed class CullFile
{
    public const int LevelCount = 5;
    /// <summary>The game adds this one to every list of the Depths (CullUnit::setSpecialCullState 0x710108c104).</summary>
    public const ulong AlwaysInDepths = 0xd47eae4ebe538c1c;
    private readonly FileData _data;
    private readonly int _idCount;
    private readonly (long Keys, long Counts, long Firsts, long Fulls, int Count)[] _levels;
    private readonly (long At, int Count)[] _lists;

    /// <param name="data">The file.</param>
    /// <param name="layerCount">How many layers it has. The file doesn't tell: see <see cref="CullArea.LayerCount"/>.</param>
    public CullFile(ReadOnlyMemory<byte> data, int layerCount)
    {
        _data = new(data, "visibility file"); int version = _data.I32(0); IsEmpty = version == -1; LayerCount = IsEmpty ? 0 : layerCount; _levels = new (long, long, long, long, int)[LayerCount * LevelCount]; _lists = new (long, int)[LayerCount]; if (IsEmpty) return;
        _idCount = Math.Max(_data.I32(4), 0); long head = 8 + 8L * _data.I32(4), at = head + 0x10L * layerCount; _data.Span(0, at);
        for (int y = 0; y < layerCount; y++)
        {
            var part = _levels.AsSpan(y * LevelCount, LevelCount); for (int i = 0; i < LevelCount; i++) part[i].Count = _data.U16(head + 0x10L * y + 2 * i);
            foreach (ref var l in part) { l.Keys = at; at += 2 * l.Count; } foreach (ref var l in part) { l.Counts = at; at += 2 * l.Count; }
            foreach (ref var l in part) { l.Firsts = at; at += 4 * l.Count; } foreach (ref var l in part) { l.Fulls = at; at += 4 * l.Count; }
        }
        for (int y = 0; y < layerCount; y++) { int n = _data.I32(head + 0x10L * y + 0xc); _lists[y] = (at, n); at += 2L * n; }
        _data.Span(0, at);
    }
    /// <summary>The file only has the number -1: the game then takes it that nothing is known, so that everything is shown.</summary>
    public bool IsEmpty { get; }
    public int LayerCount { get; }
    /// <summary>Everything that the file knows. What is not in it is never seen from here.</summary>
    public IReadOnlyList<ulong> Ids => _ids ??= [.. Enumerable.Range(0, _idCount).Select(i => _data.U64(8 + 8L * i))];
    private ulong[]? _ids;

    /// <summary>The key of a cell in a level: 0 is a whole layer, 4 the smallest cells. The numbers are those of the smallest cells, 0 to 15.</summary>
    public static int GetKey(int level, int x, int y, int z) { int s = 4 - level; return ((y >> s << level | z >> s) << level) | x >> s; }

    /// <summary>What a cell lists itself. False if the file has nothing for it.</summary>
    public bool TryGetCell(int layer, int level, int key, out IReadOnlyList<VisibleActor> actors)
    {
        actors = []; ref var l = ref _levels[layer * LevelCount + level]; if (l.Count == 0) return false;
        int low = 0, high = l.Count - 1; while (low < high) { int m = (low + high) >> 1, k = _data.U16(l.Keys + 2 * m); if (k == key) { low = m; break; } if (k < key) low = m + 1; else high = m - 1; }
        if (low >= l.Count || _data.U16(l.Keys + 2 * low) != key) return false;
        int count = _data.U16(l.Counts + 2 * low); uint first = _data.U32(l.Firsts + 4 * low), full = _data.U32(l.Fulls + 4 * low); var a = new VisibleActor[count]; var list = _lists[layer];
        for (int i = 0; i < count; i++)
        {
            uint n = first + (uint)i; int id = _data.U16(list.At + 2L * (n < list.Count ? n : 0)); a[i] = new(_idCount == 0 ? 0 : Ids[id < _idCount ? id : 0], n < full);
        }
        actors = a; return true;
    }

    /// <summary>
    /// What can be seen from a cell, with the flags. The larger cells come first, and the search ends at the first level that has cells but not this one.
    /// </summary>
    /// <param name="area">The area of the file.</param>
    /// <param name="cell">The layer from the bottom, and 0 to 15 from west to east, from the bottom up and from north to south: <see cref="CullArea.GetCell"/>.</param>
    /// <param name="ignored">Actors to leave out: see <see cref="CullAreas.GetIgnored"/>.</param>
    /// <param name="limit">The game stops at 23000 for the first view, and at 15000 for the others.</param>
    public IReadOnlyDictionary<ulong, bool> Find(CullArea area, (int Layer, int X, int Y, int Z) cell, IReadOnlySet<ulong>? ignored = null, int limit = 23000)
    {
        var found = new Dictionary<ulong, bool>(); if (_idCount == 0) return found; var (layer, x, y, z) = cell;
        for (int level = 0; level < LevelCount; level++)
        {
            if (_levels[layer * LevelCount + level].Count == 0) continue; if (!TryGetCell(layer, level, GetKey(level, x, y, z), out var l)) break;
            foreach (var a in l) { if (found.Count >= limit) break; if (a.Id != 0 && ignored?.Contains(a.Id) != true) found.TryAdd(a.Id, a.IsFull); }
            if (area.Id is >= 0x140 and < 0x280) found.TryAdd(AlwaysInDepths, true);
        }
        return found;
    }
}
