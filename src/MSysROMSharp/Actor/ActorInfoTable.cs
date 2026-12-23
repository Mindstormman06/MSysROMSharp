using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.IO;

namespace MSysROMSharp.Actor;

/// <summary>
/// The tables about actors that are always loaded (RSDB): ActorInfo (engine::rsdb::ActorInfoTable, 0x7100a89da8), GameActorInfo
/// (game::GameActorInfoTable, 0x7100cc57a0) and Tag (engine::rsdb::TagTable, 0x7101213844), and the <see cref="ActorInfo"/> the game
/// makes of their rows. Get it from <see cref="ResourceSystem.ActorInfos"/>. Can be used by several threads.
/// </summary>
public sealed class ActorInfoTable
{
    private readonly Dictionary<string, ByamlIter> _rows = new(StringComparer.Ordinal), _gameRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActorInfo> _infos = new(StringComparer.Ordinal);
    private readonly List<string> _names = new();
    private readonly string[] _tags = [], _paths = [];
    private readonly ReadOnlyMemory<byte> _bits;

    internal ActorInfoTable(ResourceSystem sys)
    {
        foreach (var row in Rows("RSDB/ActorInfo.Product.rstbl.byml"))
            if (row.TryGetStringByKey("__RowId", out var id) && _rows.TryAdd(id, row)) _names.Add(id);
        foreach (var row in Rows("RSDB/GameActorInfo.Product.rstbl.byml"))
            if (row.TryGetStringByKey("__RowId", out var id)) _gameRows.TryAdd(id, row);
        if (Document("RSDB/Tag.Product.rstbl.byml") is { } tag)
        {
            _tags = tag.Root["TagList"].Elements().Select(t => t.TryGetString(out var s) ? s : "").ToArray();
            var parts = tag.Root["PathList"].Elements().Select(t => t.TryGetString(out var s) ? s : "").ToArray();
            _paths = parts.Chunk(3).Select(p => string.Concat(p)).ToArray();
            tag.Root.TryGetBinaryByKey("BitTable", out _bits);
        }
        foreach (string n in _names) _infos.Add(n, new ActorInfo(n, _rows[n], this));

        ByamlDocument? Document(string path) { path = sys.LookupAddress(path); return sys.IsResident(path) || sys.Exists(path) ? sys.LoadByml(path) : null; }
        IEnumerable<ByamlIter> Rows(string path) => Document(path)?.Root.Elements() ?? [];
    }

    /// <summary>The names in the ActorInfo table, in its order.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>What the tables say about an actor, or null without a row in ActorInfo. (The game then looks into the pack of the actor.)</summary>
    public ActorInfo? Find(string name) => _infos.GetValueOrDefault(name);

    internal ByamlIter? GameRow(string name) => _gameRows.TryGetValue(name, out var r) ? r : null;

    /// <summary>engine::rsdb::RSDBModule::hasTag. The Tag table goes by the path of the ActorParam.</summary>
    public bool HasTag(string actor, string tag) => HasTag(TagPath(actor), tag);

    /// <summary>The tags of an actor, in the order of the table.</summary>
    public IEnumerable<string> Tags(string actor) { int p = TagPath(actor); for (int i = 0; i < _tags.Length; i++) if (HasBit(p, i)) yield return _tags[i]; }

    internal int TagPath(string actor) => Search(_paths, $"Work/Actor/{actor}.engine__actor__ActorParam.gyml");
    internal bool HasTag(int path, string tag) => path >= 0 && Search(_tags, tag) is var t and >= 0 && HasBit(path, t);
    private bool HasBit(int path, int tag) { if (path < 0) return false; long i = tag + (long)_tags.Length * path; return i >> 3 < _bits.Length && (_bits.Span[(int)(i >> 3)] >> (int)(i & 7) & 1) != 0; }

    // both lists are sorted by strcmp
    private static int Search(string[] list, string s) => Array.BinarySearch(list, s, StringComparer.Ordinal) is var i and >= 0 ? i : -1;
}
