using System.Numerics;
using System.Runtime.InteropServices;
using MSysROMSharp.Actor;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;
using MSysROMSharp.Param;

namespace MSysROMSharp.Banc;

/// <summary>
/// One map file (….bcett.byml), read as engine::banc::BancEntity does: initializePlacementGroups (0x7100b85974), then initializeMapUnits
/// (0x7100b85d98). What a file names by hash is looked up as the game does it, and what the game leaves out is left out here.
/// The actors are what the game has before it makes them (engine::actor::PreActor); make one with <see cref="ActorLoader"/>.
/// </summary>
public sealed class BancFile
{
    // what the parts of the game have room for
    private const int MaxBlackboards = 16, MaxBlackboardTables = 32, MaxAIReferences = 512, MaxLogicFiles = 64, MaxPlacementGroups = 256;
    private static readonly ParamType BlackboardInfo = ParamSchema.Default.Find("engine__component__BlackboardInfo")!, BlackboardParamTable = ParamSchema.Default.Find("engine__component__BlackboardParamTable")!;

    private readonly ActorInfoTable _infos;
    private readonly Func<string, ActorInfo?> _info;
    private readonly Func<string, GeneralFormatDocument?> _document;
    private readonly List<BancActor> _actors = new();
    private readonly List<BancActorGroup> _simultaneous = new(), _farDelete = new();
    private readonly List<BancRail> _rails = new();
    private readonly List<BancAIGroup> _ai = new();
    private PlacementGroup[] _placement = [];
    private readonly List<PlacementGameData> _placementData = new();
    internal readonly List<(ulong Hash, int Index)> ActorTable = new(), RailTable = new();
    /// <summary>All groups in the order they are made, also the ones the game takes back.</summary>
    internal readonly List<(BancActorGroup Group, bool IsFarDelete, bool IsKept)> AllGroups = new();
    /// <summary>Of each actor hash with "Rails", the last list.</summary>
    internal readonly SortedDictionary<ulong, BancRail?[]> ActorRails = new();

    public ByamlDocument Document { get; }
    /// <summary>What the file says its source is, "Work/Banc/Scene/….bcett.json".</summary>
    public string FilePath { get; } = "";
    /// <summary>Where the whole map stands.</summary>
    public Matrix34 Transform { get; }

    /// <summary>In the order of the file, without those the game does not take.</summary>
    public IReadOnlyList<BancActor> Actors => _actors;
    /// <summary>"SimultaneousGroups": actors that are made at the same time.</summary>
    public IReadOnlyList<BancActorGroup> SimultaneousGroups => _simultaneous;
    /// <summary>"FarDeleteGroups".</summary>
    public IReadOnlyList<BancActorGroup> FarDeleteGroups => _farDelete;
    public IReadOnlyList<BancRail> Rails => _rails;
    /// <summary>"AiGroups": actors that share logic, a blackboard or an AI above them.</summary>
    public IReadOnlyList<BancAIGroup> AIGroups => _ai;
    /// <summary>"PhiveHeader/PlacementGroups": what actors stand on, and may move with. Empty if the game refuses one of them.</summary>
    public IReadOnlyList<PlacementGroup> PlacementGroups => _placement;
    /// <summary>"PlgGdTable": the save data that moves placement groups. Only read if there are placement groups.</summary>
    public IReadOnlyList<PlacementGameData> PlacementGameData => _placementData;

    /// <param name="document">The file.</param>
    /// <param name="infos">The tables about actors.</param>
    /// <param name="info">What to use for an actor that is not in the tables. Null: such an actor is left out.</param>
    /// <param name="document_">Loads a parameter document by its path in the romfs, or gives null. Used for the blackboards of AI groups.</param>
    /// <param name="transform">Where the whole map stands (BancEntity +0x248). Only maps that are placed at runtime have one.</param>
    public BancFile(ByamlDocument document, ActorInfoTable infos, Func<string, ActorInfo?>? info = null, Func<string, GeneralFormatDocument?>? document_ = null, Matrix34? transform = null)
    {
        Document = document; _infos = infos; _info = info ?? (_ => null); _document = document_ ?? (_ => null); Transform = transform ?? Matrix34.Identity;
        var root = document.Root;
        ReadPlacementGroups(root);
        if (root.TryGetStringByKey("FilePath", out var path)) FilePath = RuntimePath.Cut(path, 255);
        if (root.TryGetIterByKey("AiGroups", out var groups)) for (int i = 0; i < groups.Size; i++) _ai.Add(ReadAIGroup(groups.GetIterByIndex(i)));
        ReadActors(root);
        ReadGroups(root, "SimultaneousGroups", false);
        ReadGroups(root, "FarDeleteGroups", true);
        bool rails = ReadRails(root);
        ReadLinks(root, rails);
        foreach (var g in _ai) Resolve(g);
    }

    /// <summary>PreActorMgr's lookup in the table of a map. Null if there is no such actor. With several of one hash, the one the game finds.</summary>
    public BancActor? Find(ulong hash) => Search(ActorTable, hash) is var i and >= 0 ? _actors[i] : null;
    public BancRail? FindRail(ulong hash) => Rail(hash) is { IsValid: true } r ? r : null;

    // ---------------------------------------------------------------- actors

    private void ReadActors(ByamlIter root)
    {
        var list = root["Actors"]; int n = list.Size; if (n == 0) return;
        for (int i = 0; i < n; i++)
        {
            if (!list.TryGetIterByIndex(i, out var it) || !BancActor.TryRead(it, out var a)) continue;
            string name = ActorName(a.Gyaml); var info = _infos.Find(name) ?? _info(name);
            int index = -1;
            if (info != null && (info.Flags & ActorInfoFlags.IsNotCreatePreActor) == 0)
            {
                index = a.Index = _actors.Count; a.Info = info; a.Place(Transform, _placement); a.ReadMapData(); _actors.Add(a);
            }
            ActorTable.Add((a.Hash, index));
        }
        Sort(ActorTable);
    }

    /// <summary>The name of an actor by its "Gyaml": as it is, or for the path of an ActorParam the file name up to the first '.'.</summary>
    private static string ActorName(string gyaml) => gyaml.StartsWith("Work/", StringComparison.Ordinal) ? RuntimePath.Cut(RuntimePath.BaseName(gyaml), 63) : gyaml;

    private void ReadGroups(ByamlIter root, string key, bool far)
    {
        var list = root[key]; int n = list.Size;
        for (int i = 0; i < n; i++)
        {
            var it = list.GetIterByIndex(i); var members = new BancActor[it.Size]; int k = 0;
            for (; k < members.Length; k++)
            {
                if (!it.TryGetU64ByIndex(k, out ulong hash) || Find(hash) is not { } a) break;
                members[k] = a;
            }
            var g = new BancActorGroup(members); bool kept = k == members.Length;
            for (int j = 0; j < k; j++) if (far) members[j].FarDeleteGroup = kept ? g : null; else members[j].SimultaneousGroup = kept ? g : null;
            if (kept) { (far ? _farDelete : _simultaneous).Add(g); if (!far) g.SetPriority(); }
            AllGroups.Add((g, far, kept));
        }
    }

    // ---------------------------------------------------------------- rails and links

    /// <summary>RailMgr::parseRails (0x7100b8e694).</summary>
    private bool ReadRails(ByamlIter root)
    {
        var list = root["Rails"]; int n = list.Size; if (n == 0) return false;
        for (int i = 0; i < n; i++)
        {
            if (!list.TryGetIterByIndex(i, out var it)) continue;
            var r = new BancRail(it, _rails.Count); RailTable.Add((r.Hash, _rails.Count)); _rails.Add(r);
        }
        Sort(RailTable);
        return true;
    }

    private void ReadLinks(ByamlIter root, bool rails)
    {
        // All links lie in one chain, those of the latest actor in front. The links of an actor are the ones from where its own begin to the first of
        // another one. So of two entries with the same hash the later one's count, and right after each other, both do.
        var runs = new List<BancLink[]>(); BancActor? latest = null;
        var list = root["Actors"]; int n = list.Size;
        for (int i = 0; i < n; i++)
        {
            if (!list.TryGetIterByIndex(i, out var it) || !it.TryGetU64ByKey("Hash", out ulong hash) || Find(hash) is not { } a) continue;
            var links = it["Links"]; int count = links.Size;
            if (count > 0)
            {
                var run = new BancLink[count];
                for (int k = 0; k < count; k++)
                {
                    var l = links.GetIterByIndex(k); l.TryGetStringByKey("Name", out var name);
                    var to = l.TryGetU64ByKey("Dst", out ulong dst) ? Find(dst) : null; run[k] = new(a, to, to != null ? name : "", l);      // without the actor, the game does not look at the name
                }
                if (latest != a) a._links.Clear();
                a._links.InsertRange(0, run); runs.Add(run); latest = a;
            }
            if (!rails) continue;
            var on = it["Rails"]; count = on.Size; if (count == 0) continue;
            var found = new BancRail?[count];
            for (int k = 0; k < count; k++) found[k] = on.GetIterByIndex(k).TryGetU64ByKey("Dst", out ulong dst) ? Rail(dst) : null;
            ActorRails[a.Hash] = found;
        }
        foreach (var run in runs) for (int i = run.Length - 1; i >= 0; i--) run[i].Target?._linkedFrom.Add(run[i]);
        if (ActorRails.Count > 0) foreach (var a in _actors) if (ActorRails.TryGetValue(a.Hash, out var r)) a.Rails = r;
    }

    // ---------------------------------------------------------------- groups with an AI

    /// <summary>AIGroup::initialize (0x7100b8c610): parseAIGroupBcett (0x71007a0e38), and ParseActorLogic (0x7100b8de8c) for the logic files.</summary>
    private BancAIGroup ReadAIGroup(ByamlIter it)
    {
        var g = new BancAIGroup { Iter = it }; var blackboards = new List<string>();
        if (it.TryGetU64ByKey("Hash", out ulong hash)) g.Hash = hash;
        if (it.TryGetStringByKey("InstanceName", out var instance)) g.InstanceName = instance;
        it.TryGetStringByKey("Logic", out var logic); string? meta = it.TryGetStringByKey("Meta", out var own) ? own : null;
        ReadLogic(g, it, logic);
        Blackboards(it);
        if (it.TryGetIterByKey("References", out var list))
        {
            if (list.Size == 0) return g;
            for (int i = 0; i < list.Size; i++)
            {
                var r = list.GetIterByIndex(i);
                if (meta == null && r.TryGetStringByKey("Meta", out var m)) meta = m;
                Blackboards(r);
                if (r.TryGetStringByKey("Id", out var id) && id == "AiGroup") continue;
                if (r.TryGetU64ByKey("Reference", out ulong actor) && g._references.Count < MaxAIReferences) g._references.Add(new(actor, r));
            }
            if (g._references.Count == 0) return g;
        }
        ReadBlackboards(g, blackboards);
        if (meta != null) g.MetaAIPath = RuntimePath.Format(meta);
        return g;

        void Blackboards(ByamlIter from)
        {
            if (!from.TryGetIterByKey("Blackboards", out var names)) return;
            for (int i = 0; i < names.Size; i++) if (names.TryGetStringByIndex(i, out var s) && blackboards.Count < MaxBlackboards) blackboards.Add(s);
        }
    }

    private static void ReadLogic(BancAIGroup g, ByamlIter it, string logic)
    {
        var list = it["References"]; if (list.Size == 0) return;
        var files = new List<BancLogicFile>(); if (logic.Length != 0) files.Add(new(logic, RuntimePath.Cut(RuntimePath.BaseName(logic), 127), "", default));
        for (int i = 0; i < list.Size; i++)
        {
            var r = list.GetIterByIndex(i);
            if (!r.TryGetStringByKey("Id", out var id) || id != "AiGroup") continue;
            if (!r.TryGetStringByKey("Logic", out var file) || file.Length == 0 || !r.TryGetStringByKey("InstanceName", out var name) || name.Length == 0 || !r.TryGetStringByKey("Path", out var path) || path.Length == 0) continue;
            int slash = path.LastIndexOf('/'); var f = new BancLogicFile(file, RuntimePath.Cut(name, 127), RuntimePath.Cut(slash < 0 ? path : path[..slash], 127), r);
            // one too many takes the place of the first
            files.Add(f); if (files.Count > MaxLogicFiles) files[0] = f;
        }
        for (int i = 0; i < files.Count; i++) g._logic.Add(i < MaxLogicFiles ? files[i] : files[0]);
    }

    private void ReadBlackboards(BancAIGroup g, List<string> names)
    {
        // For each name that is there earlier too, the last one goes, whichever that is.
        int kept = names.Count;
        for (int i = names.Count - 1; i > 0; i--) if (names.IndexOf(names[i]) < i) kept--;
        var tables = new List<string>(); int count = 0;
        foreach (string n in names.Take(kept))
        {
            if (_document(RuntimePath.Format(n)) is not { } d || !d.Type.IsDerivedFrom(BlackboardInfo)) continue;
            g.BlackboardInfo ??= d;
            if (d.Root.GetComposite("BlackboardParamTables") is ParamValueList l) foreach (var v in l.All()) if (tables.Count < MaxBlackboardTables) { tables.Add(v?.Value as string ?? ""); count++; }
        }
        // of tables with the same name the last one stays
        for (int i = count - 1; i > 0; i--)
        {
            string last = tables[i];
            for (int j = i - 1; j >= 0; j--) if (tables[j] == last) { tables.RemoveAt(j); i--; }
        }
        foreach (string t in tables) g._tables.Add(new(t, _document(t) is { } d && d.Type.IsDerivedFrom(BlackboardParamTable) ? d : null));
    }

    /// <summary>0x7100b8e994.</summary>
    private void Resolve(BancAIGroup g)
    {
        bool first = true;
        foreach (var r in g._references)
        {
            if ((r.Actor = Find(r.Hash)) is not { } a) continue;
            a.AIGroup = g;
            if (first && a.SimultaneousGroup is { } s) s.HasAIGroup = true;
            first = false;
        }
    }

    // ---------------------------------------------------------------- placement groups

    private void ReadPlacementGroups(ByamlIter root)
    {
        if (root["PhiveHeader"]["PlacementGroups"] is not { Size: > 0 } list) return;
        ReadPlacementGameData(root);
        // PlacementGroupSet::initialize (0x7100b90980): all or none
        if (list.Size > MaxPlacementGroups) return;
        var groups = new PlacementGroup[list.Size];
        for (int i = 0; i < groups.Length; i++) if ((groups[i] = PlacementGroup.Read(list.GetIterByIndex(i), i)!) == null) return;
        foreach (var g in groups) if ((uint)g.ParentLocalId < groups.Length) g.Parent = groups[g.ParentLocalId];
        _placement = groups;
    }

    /// <summary>PlgGdTable::initialize (0x7100fa530c).</summary>
    private void ReadPlacementGameData(ByamlIter root)
    {
        var list = root["PlgGdTable"]; var all = new List<PlacementGameData>();
        for (int i = 0; i < list.Size; i++)
        {
            var it = list.GetIterByIndex(i);
            if (!it.TryGetU64ByKey("PlgGuid", out ulong guid) || !it.TryGetStringByKey("GameDataType", out var type) || !it.TryGetStringByKey("GameDataPath", out var path) || path.Length == 0) return;
            all.Add(new(guid, RuntimePath.GameData(path), type switch { "Bool" => PlacementGameDataType.Bool, "BoolExp" => PlacementGameDataType.BoolExp, _ => PlacementGameDataType.Int }));
        }
        _placementData.AddRange(all);
    }

    // ---------------------------------------------------------------- the game's sort and search

    /// <summary>The heap sort of the game (0x7100b8ffc0). It does not keep the order of equal hashes, and the search below then finds another one.</summary>
    private static void Sort(List<(ulong Hash, int Index)> list)
    {
        int n = list.Count; if (n < 2) return;
        var a = CollectionsMarshal.AsSpan(list);
        for (int i = n >> 1; i >= 1; i--) Sift(a, i, n, a[i - 1]);
        for (int count = n; count >= 2; count--) { var v = a[count - 1]; a[count - 1] = a[0]; Sift(a, 1, count - 1, v); }

        static void Sift(Span<(ulong Hash, int Index)> a, int hole, int n, (ulong Hash, int Index) v)
        {
            for (int c = hole * 2; c <= n; c *= 2)
            {
                if (c < n && a[c - 1].Hash < a[c].Hash) c++;
                if (a[c - 1].Hash <= v.Hash) break;
                a[hole - 1] = a[c - 1]; hole = c;
            }
            a[hole - 1] = v;
        }
    }

    private static int Search(List<(ulong Hash, int Index)> list, ulong hash) => Position(list, list.Count, hash) is var i and >= 0 ? list[i].Index : -1;

    private static int Position(List<(ulong Hash, int Index)> list, int count, ulong hash)
    {
        if (count == 0) return -1;
        ulong At(int i) => i < list.Count ? list[i].Hash : ulong.MaxValue;
        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            int mid = lo + hi >> 1; ulong h = At(mid);
            if (h == hash) return mid;
            if (h > hash) hi = mid - 1; else lo = mid + 1;
        }
        return lo < count && At(lo) == hash ? lo : -1;
    }

    /// <summary>
    /// RailMgr::getRail (0x7100b90550). It searches the whole table of the game, also the places without a rail, which come last with the highest
    /// hash. So its size counts for which of two rails with the same hash is found, and that highest hash stands for the first rail.
    /// </summary>
    private BancRail? Rail(ulong hash) => _rails.Count == 0 ? null : Position(RailTable, RailTableSize, hash) switch { < 0 => null, var i => _rails[i < RailTable.Count ? RailTable[i].Index : 0] };

    /// <summary>Of the group of rails that the maps of a scene share (game::module::ModuleMgr::getModuleCreateArg, 0x71012b79c4).</summary>
    private const int RailTableSize = 4000;
}
