using MSysROMSharp.Byml;
using MSysROMSharp.Param;

namespace MSysROMSharp.Actor;

/// <summary>When in a frame the actor is calculated.</summary>
public enum ActorCalcPriority { Before = 2, Default = 3, After = 4 }

/// <summary>How soon an actor is made (GameActorInfo, "CreatePriority").</summary>
public enum ActorCreatePriority : sbyte { Auto = -1, Highest = 0, High = 1, Normal = 2, Low = 3, NormalForce = 4, LowForce = 5, HighIfSingle = 6 }

/// <summary>
/// What the game keeps of the tables for each actor (engine::actor::ActorInfo +0xbc; loadActorInfo 0x7100abc1c0 and the game's half, 0x71007f27b0).
/// The numbers are the game's. Bit 10 is missing: it comes from the AttachmentActorInfo table, which maps do not look at.
/// </summary>
[Flags]
public enum ActorInfoFlags : uint
{
    None = 0,
    HasMiasmaConversion = 1 << 0,
    UseAreaShapeType = 1 << 1,
    IsRespawn = 1 << 2,
    IsShortCreateRadiusInHeavy = 1 << 3,
    IgnoreSystemCullingMgr = 1 << 4,
    IsAreaCullingDisable = 1 << 5,
    /// <summary>Tag PrefabMergeException.</summary>
    PrefabMergeException = 1 << 6,
    /// <summary>Not <see cref="IsAreaCullingDisable"/>, and either tag UsePreActorAreaCulling or not <see cref="IsNotTurnToActor"/>.</summary>
    UseAreaCulling = 1 << 7,
    /// <summary>Tag YLimitHeightLower.</summary>
    YLimitHeightLower = 1 << 8,
    /// <summary>Tag YLimitHeightUpper.</summary>
    YLimitHeightUpper = 1 << 9,
    /// <summary>Tag ForceEnableAreaCulling.</summary>
    ForceEnableAreaCulling = 1 << 11,
    IsMiasmaSwarmCulling = 1 << 12,
    /// <summary>Tag UsePreComputedCullingOnActorOnly.</summary>
    UsePreComputedCullingOnActorOnly = 1 << 13,
    /// <summary><see cref="UsePreActorRenderer"/>, not <see cref="IsNotTurnToActor"/>, a DisplayRadius under 200, and not the one actor the game leaves out by name.</summary>
    IsNearPreActorRender = 1 << 14,
    /// <summary>SkyObj_HugeMazeWall_A_01_Far to _04_Far.</summary>
    IsHugeMazeWallFar = 1 << 15,
    /// <summary>The actor "BombFruit".</summary>
    IsBombFruit = 1 << 16,
    UsePreActorRenderer = 1 << 17,
    IsSinglePreActorRender = 1 << 18,
    /// <summary>Tag IsNoUsePreActorRenderAlphaFade.</summary>
    IsNoUsePreActorRenderAlphaFade = 1 << 19,
    IsFarActor = 1 << 20,
    /// <summary>Tag UseForestRenderer.</summary>
    UseForestRenderer = 1 << 21,
    IsEventHideCharacter = 1 << 22,
    /// <summary>A map that has such an actor leaves it out.</summary>
    IsNotCreatePreActor = 1 << 23,
    IsNotTurnToActor = 1 << 24,
    NoUseIActorPresenceJudgeIfBanc = 1 << 25,
    IsCalcNodePushBack = 1 << 26,
}

/// <summary>
/// What the game knows about an actor before it is made (engine::actor::ActorInfo, initialize 0x7100abbb84): from its row in
/// the ActorInfo table (loadActorInfo, 0x7100abc1c0), or without one from its ActorParam (loadActorParam, 0x7100abf20c).
/// </summary>
public sealed class ActorInfo
{
    private const int MaxNameLength = 63;
    private readonly ByamlIter? _row, _gameRow;
    private ByamlNode? _node, _gameNode;

    /// <summary>The name the actor is requested by. Its pack and its ActorParam have this name.</summary>
    public string Name { get; }
    /// <summary>The name the actor goes by once it is made. Several actors can share one, e.g. "Dm_Npc_Raul".</summary>
    public string ActorName { get; }
    /// <summary>Only "GameActor" is registered. The game cannot make an actor of another class.</summary>
    public string ClassName { get; }
    public ActorCalcPriority CalcPriority { get; }
    public ActorInfoFlags Flags { get; }
    /// <summary>From the GameActorInfo table; null without a row there.</summary>
    public ActorCreatePriority? CreatePriority { get; }
    /// <summary>The model that stands in for the actor until it is made. Both are empty if there is none.</summary>
    public string ModelProjectName { get; } = "";
    public string FmdbName { get; } = "";
    /// <summary>The LoadRadius of the ActorInfo table is not 0, or there is no row.</summary>
    public bool HasLoadRadius { get; } = true;
    /// <summary>Tag TraverseForLoadingPause.</summary>
    public bool TraverseForLoadingPause { get; }
    /// <summary>The row of the ActorInfo table with everything else it says, or null.</summary>
    public ByamlNode? Row => _node ??= _row is { } r ? ByamlNode.FromIter(r) : null;
    /// <summary>The row of the GameActorInfo table, or null.</summary>
    public ByamlNode? GameRow => _gameNode ??= _gameRow is { } r ? ByamlNode.FromIter(r) : null;

    // for maps: what the pre-actor gets from here
    internal bool IsCopyPresence { get; }
    internal bool DeleteAfterClearedSageOfFire { get; }

    internal ActorInfo(string name, ByamlIter row, ActorInfoTable table) : this(name, table)
    {
        _row = row;
        ActorName = Stem(Text("ActorName", ""), Name);
        ClassName = Text("ClassName", "ActorBase");
        CalcPriority = Text("CalcPriority", "") switch { "Before" => ActorCalcPriority.Before, "After" => ActorCalcPriority.After, _ => ActorCalcPriority.Default };
        ActorInfoFlags f = 0;
        // the one that is on unless the row turns it off
        foreach (var (key, flag) in RowFlags) if (row.TryGetBoolByKey(key, out bool b) ? b : flag == ActorInfoFlags.IsCalcNodePushBack) f |= flag;
        if ((f & ActorInfoFlags.UsePreActorRenderer) != 0 && Text("FmdbName", "") is { Length: > 0 } fmdb && Text("ModelProjectName", "") is { Length: > 0 } project) { FmdbName = fmdb; ModelProjectName = project; }
        HasLoadRadius = !row.TryGetFloatByKey("LoadRadius", out float load) || (GameFloat)load != 0;
        Flags = GameFlags(f, table.TagPath(name), table, row.TryGetFloatByKey("DisplayRadius", out float display) ? display : 1000);
        string Text(string key, string other) => row.TryGetStringByKey(key, out var s) ? s : other;
    }

    internal ActorInfo(string name, Func<string, string> reference, Func<string, GeneralFormatDocument?> load, ActorInfoTable table) : this(name, table)
    {
        ActorName = Stem(reference("ActorNameRef"), Name);
        ClassName = "ActorBase"; CalcPriority = ActorCalcPriority.Default;
        int tags = table.TagPath(name); var f = ActorInfoFlags.IsCalcNodePushBack;
        if (table.HasTag(tags, "UsePreActorRenderer")) f |= ActorInfoFlags.UsePreActorRenderer;
        if (table.HasTag(tags, "IsFarActor")) f |= ActorInfoFlags.IsFarActor;
        if (table.HasTag(tags, "EventHideCharacter")) f |= ActorInfoFlags.IsEventHideCharacter;
        Flags = GameFlags(f, tags, table, null);
        if (load(reference("SystemSetting")) is not { } d || !d.Type.IsDerivedFrom(ParamSchema.Default.Find("engine__actor__ActorSystemSetting")!)) return;
        ClassName = (string)d.Root.Read("ClassName").Value!;
        CalcPriority = Enum.Parse<ActorCalcPriority>((string)d.Root.Read("CalcPriority").Value!);
    }

    private ActorInfo(string name, ActorInfoTable table)
    {
        Name = RuntimePath.Cut(name, MaxNameLength); ActorName = ClassName = ""; _gameRow = table.GameRow(name); int tags = table.TagPath(name);
        TraverseForLoadingPause = table.HasTag(tags, "TraverseForLoadingPause"); IsCopyPresence = table.HasTag(tags, "IsCopyPresenceAtTakeOverPreActor");
        DeleteAfterClearedSageOfFire = table.HasTag(tags, "DeleteAfterClearedSageOfFire");
        if (_gameRow is { } g) CreatePriority = g.TryGetStringByKey("CreatePriority", out var s) && Enum.TryParse<ActorCreatePriority>(s, out var p) ? p : ActorCreatePriority.Normal;
    }

    private static readonly (string, ActorInfoFlags)[] RowFlags = new[] { ActorInfoFlags.UsePreActorRenderer, ActorInfoFlags.IsSinglePreActorRender, ActorInfoFlags.IsFarActor, ActorInfoFlags.IsEventHideCharacter, ActorInfoFlags.IsNotCreatePreActor,
        ActorInfoFlags.IsNotTurnToActor, ActorInfoFlags.NoUseIActorPresenceJudgeIfBanc, ActorInfoFlags.IsCalcNodePushBack }.Select(f => (f.ToString(), f)).ToArray();
    private static readonly (string, ActorInfoFlags)[] GameRowFlags = new[] { ActorInfoFlags.HasMiasmaConversion, ActorInfoFlags.UseAreaShapeType, ActorInfoFlags.IsRespawn, ActorInfoFlags.IsShortCreateRadiusInHeavy,
        ActorInfoFlags.IgnoreSystemCullingMgr, ActorInfoFlags.IsAreaCullingDisable, ActorInfoFlags.IsMiasmaSwarmCulling }.Select(f => (f.ToString(), f)).ToArray();
    private static readonly (string, ActorInfoFlags)[] TagFlags = new[] { ActorInfoFlags.PrefabMergeException, ActorInfoFlags.YLimitHeightLower, ActorInfoFlags.YLimitHeightUpper, ActorInfoFlags.ForceEnableAreaCulling,
        ActorInfoFlags.UsePreComputedCullingOnActorOnly, ActorInfoFlags.IsNoUsePreActorRenderAlphaFade, ActorInfoFlags.UseForestRenderer }.Select(f => (f.ToString(), f)).ToArray();

    /// <summary>engine::actor::ActorInfo::load (0x71007f27b0): the GameActorInfo row, the tags and a few names.</summary>
    private ActorInfoFlags GameFlags(ActorInfoFlags f, int tags, ActorInfoTable table, float? displayRadius)
    {
        if (_gameRow is { } g) foreach (var (key, flag) in GameRowFlags) if (g.TryGetBoolByKey(key, out bool b) && b) f |= flag;
        foreach (var (tag, flag) in TagFlags) if (table.HasTag(tags, tag)) f |= flag;
        if ((f & ActorInfoFlags.IsAreaCullingDisable) == 0 && ((f & ActorInfoFlags.IsNotTurnToActor) == 0 || table.HasTag(tags, "UsePreActorAreaCulling"))) f |= ActorInfoFlags.UseAreaCulling;
        if (Name is "SkyObj_HugeMazeWall_A_01_Far" or "SkyObj_HugeMazeWall_A_02_Far" or "SkyObj_HugeMazeWall_A_03_Far" or "SkyObj_HugeMazeWall_A_04_Far") f |= ActorInfoFlags.IsHugeMazeWallFar;
        if ((f & (ActorInfoFlags.UsePreActorRenderer | ActorInfoFlags.IsNotTurnToActor)) == ActorInfoFlags.UsePreActorRenderer && (displayRadius ?? -1) < 200 && Name != "DgnObj_Fire_BridgeBoard_A_03") f |= ActorInfoFlags.IsNearPreActorRender;
        if (Name == "BombFruit") f |= ActorInfoFlags.IsBombFruit;
        return f;
    }

    /// <summary>The file name up to its first '.', or the actor's own name if there is none.</summary>
    private static string Stem(string path, string name)
    {
        string s = RuntimePath.BaseName(path);
        return s.Length == 0 ? name : RuntimePath.Cut(s, MaxNameLength);
    }

    public override string ToString() => Name;
}
