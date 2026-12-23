using System.Numerics;
using MSysROMSharp.Actor;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;
using MSysROMSharp.Param;

namespace MSysROMSharp.Banc;

/// <summary>Actors of a map that are made, or deleted, together (engine::banc::BancGroup).</summary>
public sealed class BancActorGroup
{
    // how much an ActorCreatePriority counts against the others
    private static readonly int[] Rank = [3, 2, 0, 1, 4, 5, -1];
    internal BancActorGroup(BancActor[] members) => Members = members;

    public IReadOnlyList<BancActor> Members { get; }
    /// <summary>For groups that are made together: the most urgent of the members. Null for others.</summary>
    public ActorCreatePriority? CreatePriority { get; private set; }
    /// <summary>An AI group starts with an actor of this group.</summary>
    public bool HasAIGroup { get; internal set; }

    internal void SetPriority()
    {
        int p = -1;
        foreach (var a in Members)
        {
            if (a.IsForLoadingPause) { p = 0; continue; }
            int v = (int)(a.Info.CreatePriority ?? ActorCreatePriority.Auto);
            if (v >= 0 && (p >= 0 ? Rank[v] > Rank[p] : v != (int)ActorCreatePriority.HighIfSingle)) p = v;
            if (p < 0) p = (int)ActorCreatePriority.Normal;
        }
        CreatePriority = p < 0 ? null : (ActorCreatePriority)p;
    }
}

/// <summary>A path that actors follow (engine::banc::Rail, 0x7100b8ed34).</summary>
public sealed class BancRail
{
    private readonly BancRailPoint[] _points = [];

    /// <summary>All the file says about the rail.</summary>
    public ByamlIter Iter { get; }
    public int Index { get; }
    public string Name { get; } = "";
    public ulong Hash { get; }
    public bool IsClosed { get; }
    public ByamlIter Dynamic { get; }
    public IReadOnlyList<BancRailPoint> Points => _points;
    /// <summary>False if the game stops reading it halfway, for something that is missing.</summary>
    public bool IsValid { get; }

    internal BancRail(ByamlIter it, int index)
    {
        Iter = it; Index = index;
        if (it.TryGetStringByKey("Name", out var name)) Name = name;
        if (!it.TryGetU64ByKey("Hash", out ulong hash)) return;
        Hash = hash;
        if (!it.TryGetBoolByKey("IsClosed", out bool closed)) return;
        IsClosed = closed; Dynamic = it["Dynamic"];
        if (!it.TryGetIterByKey("Points", out var list)) return;
        var points = new BancRailPoint[list.Size];
        for (int i = 0; i < points.Length; i++) if (BancRailPoint.Read(list.GetIterByIndex(i)) is { } p) points[i] = p; else return;
        _points = points; IsValid = true;
    }

    public override string ToString() => $"{Name} {Hash:x}";
}

/// <summary>0x7100b8f198.</summary>
public sealed class BancRailPoint
{
    /// <summary>All the file says about the point; the game reads the rest from there when it needs it.</summary>
    public ByamlIter Iter { get; private init; }
    public ulong Hash { get; private init; }
    public string Name { get; private init; } = "";
    public Vector3 Translate { get; private init; }
    /// <summary>NaN if there is none.</summary>
    public Vector3 Control1 { get; private init; }
    public ByamlIter Dynamic { get; private init; }

    internal static BancRailPoint? Read(ByamlIter it)
    {
        if (!it.TryGetU64ByKey("Hash", out ulong hash)) return null;
        it.TryGetStringByKey("Name", out var name);
        var t = it["Translate"]; if (!Floats(t, out var translate)) return null;
        return new() { Iter = it, Hash = hash, Name = name, Translate = translate, Control1 = Floats(it["Control1"], out var c) ? c : new Vector3(float.NaN), Dynamic = it["Dynamic"] };
    }

    internal static bool Floats(ByamlIter it, out Vector3 v) { v = default; return it.TryGetFloatByIndex(0, out v.X) && it.TryGetFloatByIndex(1, out v.Y) && it.TryGetFloatByIndex(2, out v.Z); }
}

/// <summary>An actor that belongs to a <see cref="BancAIGroup"/>.</summary>
public sealed class BancAIReference(ulong hash, ByamlIter iter)
{
    public ulong Hash => hash;
    /// <summary>All the file says about it: "Id" is the name the logic has for the actor.</summary>
    public ByamlIter Iter => iter;
    public string Id => iter.TryGetStringByKey("Id", out var s) ? s : "";
    /// <summary>Null if the map does not have it.</summary>
    public BancActor? Actor { get; internal set; }
}

/// <summary>A logic file of a <see cref="BancAIGroup"/> (engine::actor::ActorLogicFileBinder): the root, or a module that the root uses.</summary>
public sealed class BancLogicFile
{
    /// <summary>As in the file, "Logic/….logic.root.ain" or "….logic.module.ain".</summary>
    public string Source { get; }
    /// <summary>In the romfs.</summary>
    public string Path => RuntimePath.Format(Source);
    public string InstanceName { get; }
    /// <summary>The modules this one is in, e.g. "_6d49/_407c". Empty for the root.</summary>
    public string Directory { get; }
    /// <summary>The last part of <see cref="Directory"/>.</summary>
    public string Name { get; }
    /// <summary><see cref="Directory"/> without its last part.</summary>
    public string ParentDirectory { get; }
    /// <summary>What <see cref="Directory"/> is found by.</summary>
    public uint DirectoryHash => Murmur3.Hash(Directory);
    /// <summary>The element of "References" it is from. Not valid for the root.</summary>
    public ByamlIter Iter { get; }

    internal BancLogicFile(string source, string instance, string directory, ByamlIter iter)
    {
        Source = source; InstanceName = instance; Directory = directory; Iter = iter; int slash = directory.LastIndexOf('/');
        Name = RuntimePath.Cut(directory[(slash + 1)..], 47); ParentDirectory = slash < 0 ? "" : directory[..slash];
    }
}

/// <summary>A blackboard table by its name, with its document if the game finds one.</summary>
public sealed record BancBlackboardTable(string Path, GeneralFormatDocument? Document);

/// <summary>Actors that share logic, a blackboard or an AI above them (engine::actor::ActorAIGroup).</summary>
public sealed class BancAIGroup
{
    internal readonly List<BancAIReference> _references = new();
    internal readonly List<BancLogicFile> _logic = new();
    internal readonly List<BancBlackboardTable> _tables = new();

    /// <summary>All the file says about the group.</summary>
    public ByamlIter Iter { get; internal init; }
    public ulong Hash { get; internal set; } = ulong.MaxValue;
    public string InstanceName { get; internal set; } = "";
    /// <summary>The actors, without other groups that the file has among them.</summary>
    public IReadOnlyList<BancAIReference> References => _references;
    /// <summary>The root first. Empty without "Logic".</summary>
    public IReadOnlyList<BancLogicFile> LogicFiles => _logic;
    /// <summary>The AI above the actors, in the romfs. Null if there is none. Of the group itself, or of its first reference with a "Meta", even an empty one.</summary>
    public string? MetaAIPath { get; internal set; }
    public GeneralFormatDocument? BlackboardInfo { get; internal set; }
    public IReadOnlyList<BancBlackboardTable> BlackboardTables => _tables;
}

public enum PlacementGameDataType { Int, Bool, BoolExp }

/// <summary>The entry of the save data that says where a placement group is.</summary>
public sealed record PlacementGameData(ulong GroupGuid, string Name, PlacementGameDataType Type)
{
    public uint Hash => Murmur3.Hash(Name);
}

/// <summary>What several actors of a map stand on (engine::phive::PlacementGroup, 0x7100b9173c).</summary>
public sealed class PlacementGroup
{
    private Matrix34[] _stops = [];

    public ByamlIter Iter { get; private init; }
    public int Index { get; private init; }
    public ulong Guid { get; private init; }
    internal int ParentLocalId { get; private init; }
    public PlacementGroup? Parent { get; internal set; }
    public Matrix34 Transform { get; private init; }
    public Matrix34 InverseTransform { get; private init; }
    /// <summary>"ResidentMoveTo": it moves between <see cref="Stops"/>.</summary>
    public bool IsMoving { get; private init; }
    /// <summary>Relative to <see cref="Transform"/>.</summary>
    public IReadOnlyList<Matrix34> Stops => _stops;
    public bool IsRotateBasedMoving { get; private set; }
    public float MoveSpeed { get; private set; }

    /// <summary>Null for what the game refuses, and all other groups of the map with it.</summary>
    internal static PlacementGroup? Read(ByamlIter it, int index)
    {
        if (!BancRailPoint.Floats(it["Trans"], out var trans) || !BancRailPoint.Floats(it["Rot"], out var rot) || !it.TryGetS32ByKey("ParentLocalID", out int parent) || !it.TryGetU64ByKey("GroupGUID", out ulong guid)) return null;
        bool moving = false;
        if (it.TryGetStringByKey("Type", out var type) && type != "Default") { if (type != "ResidentMoveTo") return null; moving = true; }
        var m = Matrix34.FromRotateTranslate(rot, trans); bool ok = m.TryInvert(out var inverse);
        var g = new PlacementGroup { Iter = it, Index = index, Guid = guid, ParentLocalId = (short)parent, Transform = m, InverseTransform = ok ? inverse : Matrix34.Identity, IsMoving = moving };
        return !moving || ok && g.ReadStops(it["TypeData"]) ? g : null;
    }

    /// <summary>ResidentMoveTo::initialize (0x7100b91b00).</summary>
    private bool ReadStops(ByamlIter data)
    {
        var list = data["Transforms"]; if (list.Size == 0) return false;
        _stops = new Matrix34[list.Size];
        for (int i = 0; i < _stops.Length; i++)
        {
            var it = list.GetIterByIndex(i);
            if (!BancRailPoint.Floats(it["Trans"], out var trans) || !BancRailPoint.Floats(it["Rot"], out var rot)) return false;
            _stops[i] = Matrix34.MultiplyFused(InverseTransform, Matrix34.FromRotateTranslate(rot, trans));
        }
        if (!data.TryGetBoolByKey("RotateBasedMoving", out bool rotate) || !data.TryGetFloatByKey("MoveSpeed", out float speed)) return false;
        IsRotateBasedMoving = rotate; MoveSpeed = speed;
        return true;
    }
}
