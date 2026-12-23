using System.Globalization;
using System.Numerics;
using MSysROMSharp.Actor;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;

namespace MSysROMSharp.Banc;

/// <summary>What the "Presence" of an actor says: there only while an entry of the save data is true, or false with <see cref="IsNegation"/>.</summary>
/// <remarks>Hash: what the save data knows the entry by. IsCheckLazy: the game keeps it for when the entry changes.</remarks>
public sealed record BancPresence(string FlagName, uint Hash, bool IsNegation, bool IsCheckLazy);

/// <summary>From one actor of a map to another. The target is null if the map has no such actor.</summary>
public sealed record BancLink(BancActor Source, BancActor? Target, string Name, ByamlIter Iter);

/// <summary>
/// An actor of a map (engine::actor::PreActor, 0x100 bytes). Read by 0x7100b8a134 and 0x71024618fc, and by the game's part,
/// game::banc::InitPreActorMapData (0x7100770cf0).
/// </summary>
public sealed class BancActor
{
    /// <summary>The game treats the actors with these hashes like those with the tag TraverseForLoadingPause. In the exe, 0x7100770cf0.</summary>
    private static readonly HashSet<ulong> LoadingPauseHashes = [0x8979892f05965178, 0x89d6b0175ebf92f4, 0x8e0cc9b0a09c7253, 0xa69a3fd72a90db89, 0x9b24a489025ffe06, 0x9d23ec01dc6946fb, 0xae077eae423ef0fb, 0xb0f33908b2f6dbd4,
        0xb22cc9f3e50e6816, 0xbe273027b96daa53, 0xbf8719e1541cbe71, 0xcd91999ebb15fb0d, 0xde40929136416f9a, 0xe11c578b2e517ee8, 0xf6f8fa99abb168f0, 0xfb600d4810679902, 0x0489c63d289b18e4, 0x0930a56eb0aae550,
        0x10bb5ae5293cc5e8, 0x126b36e1d7280835, 0x17087f0738e506fa, 0x198d311897942a22, 0x66a6a58e353840f6, 0x413b2fa68102e320];
    private const string SageOfFire = "SageOfFire_IsAfter_TouchSecretStone_Exp";

    internal readonly List<BancLink> _links = new(), _linkedFrom = new();
    private BancActor(ByamlIter it) => Iter = it;

    /// <summary>All the file says about the actor.</summary>
    public ByamlIter Iter { get; }
    /// <summary>The number of the actor in <see cref="BancFile.Actors"/>.</summary>
    public int Index { get; internal set; }
    /// <summary>What the tables say about an actor of this name.</summary>
    public ActorInfo Info { get; internal set; } = null!;
    /// <summary>The name of the actor as the file has it. <see cref="ActorLoader.Load(string)"/> takes the name of <see cref="Info"/>.</summary>
    public string Gyaml { get; private set; } = "";
    /// <summary>The name this one actor has in the map, mostly empty.</summary>
    public string Name { get; private set; } = "";
    public ulong Hash { get; private set; }
    /// <summary>What the save data knows the actor by: the hash of <see cref="Hash"/> as a decimal number.</summary>
    public uint GameDataHash => Murmur3.Hash(Hash.ToString(CultureInfo.InvariantCulture));
    public uint SRTHash { get; private set; }

    /// <summary>As in the file. Angles are in radians.</summary>
    public Vector3 Translate { get; private set; }
    public Vector3 Rotate { get; private set; }
    public Vector3 Scale { get; private set; } = Vector3.One;
    /// <summary>Where the actor stands, without <see cref="Scale"/>, with the transform of the map.</summary>
    public Matrix34 Transform { get; private set; }
    /// <summary>"Phive/Placement/GroupGUID": what the actor stands on, or null.</summary>
    public PlacementGroup? PlacementGroup { get; private set; }

    /// <summary>"Dynamic": the parameters of this one actor. Not valid if there are none.</summary>
    public ByamlIter Dynamic { get; private set; }
    /// <summary>"Phive": how physics joins it to others.</summary>
    public ByamlIter Phive { get; private set; }

    public IReadOnlyList<BancLink> Links => _links;
    /// <summary>The links of actors to this one, by the order of the actors. Of several from the same actor the last is first.</summary>
    public IReadOnlyList<BancLink> LinkedFrom => _linkedFrom;
    /// <summary>The rails the actor moves on. Null in the list for one that is not in the map.</summary>
    public IReadOnlyList<BancRail?> Rails { get; internal set; } = [];
    public BancActorGroup? SimultaneousGroup { get; internal set; }
    public BancActorGroup? FarDeleteGroup { get; internal set; }
    public BancAIGroup? AIGroup { get; internal set; }

    public BancPresence? Presence { get; private set; }
    /// <summary>How far away the actor is made, if the map says so; NaN for what the tables say.</summary>
    public float CreateRadius { get; private set; } = float.NaN;
    /// <summary>The file has "Bakeable".</summary>
    public bool IsBakeable { get; private set; }
    /// <summary>"Version" is over 100.</summary>
    public bool IsNewVersion { get; private set; }
    public bool IsPhysicsStable { get; private set; }
    public bool IsForceActive { get; private set; }
    public bool IsInWater { get; private set; }
    /// <summary>"TurnActorNearEnemy", or physics joins an actor to it that is drawn without being made.</summary>
    public bool IsTurnActorNearEnemy { get; private set; }
    public bool IsLevelSensorTarget { get; private set; }
    /// <summary>"Dynamic/RigidBodyShapeType" of an actor that has one (<see cref="ActorInfoFlags.UseAreaShapeType"/>). 0 to 7, otherwise 1.</summary>
    public int RigidBodyShapeType { get; private set; } = 1;
    /// <summary>From "ExternalParameter", or the tables.</summary>
    public bool IsMiasmaSwarmCulling { get; private set; }
    public bool IsShortCreateRadiusInHeavy { get; private set; }
    /// <summary>The game waits for the actor when it loads a scene: by its tag, or because its hash is in the exe.</summary>
    public bool IsForLoadingPause { get; private set; }
    /// <summary>The hash is in the exe's list.</summary>
    internal bool IsInHashList { get; private set; }

    /// <summary>0x7100b8a134. False if the game does not take the element at all.</summary>
    internal static bool TryRead(ByamlIter it, out BancActor a)
    {
        a = new BancActor(it);
        if (!it.TryGetStringByKey("Gyaml", out var gyaml) || !it.TryGetU64ByKey("Hash", out ulong hash)) return false;
        a.Gyaml = gyaml; a.Hash = hash;
        a.Translate = Vector(it, "Translate", Vector3.Zero); a.Rotate = Vector(it, "Rotate", Vector3.Zero); a.Scale = Vector(it, "Scale", Vector3.One);
        if (it.TryGetStringByKey("Name", out var name)) a.Name = name;
        if (it.TryGetU32ByKey("SRTHash", out uint srt)) a.SRTHash = srt;
        a.IsBakeable = it.TryGetBoolByKey("Bakeable", out _);
        a.Dynamic = it["Dynamic"]; a.Phive = it["Phive"];
        return true;
    }

    private static Vector3 Vector(ByamlIter it, string key, Vector3 v)
    {
        if (!it.TryGetIterByKey(key, out var l)) return v;
        for (int i = 0; i < 3; i++) if (l.TryGetFloatByIndex(i, out float f)) v[i] = f;
        return v;
    }

    /// <summary>0x71024618fc, with the order of its additions.</summary>
    internal void Place(in Matrix34 m, PlacementGroup[] groups)
    {
        GameFloat tx = Translate.X, ty = Translate.Y, tz = Translate.Z, sx = SdkMath.Sin(Rotate.X), sy = SdkMath.Sin(Rotate.Y), sz = SdkMath.Sin(Rotate.Z), cx = SdkMath.Cos(Rotate.X), cy = SdkMath.Cos(Rotate.Y), cz = SdkMath.Cos(Rotate.Z);
        GameFloat a = cy * cz, b = sz * cy, c = sx * cy, d = cx * cy, e = sx * sy * cz - sz * cx, f = sx * sz + sy * (cx * cz), g = sy * (sz * cx) - sx * cz, h = sx * sy * sz + cx * cz;
        Matrix34 r = default;
        for (int i = 0; i < 12; i += 4)
        {
            GameFloat x = m[i], y = m[i + 1], z = m[i + 2];
            r[i] = a * x + b * y - sy * z;
            r[i + 1] = e * x + h * y + c * z;
            r[i + 2] = d * z + (y * g + x * f);
            r[i + 3] = m[i + 3] + (tx * x + ty * y + tz * z);
        }
        Transform = r;
        if (Phive["Placement"].TryGetU64ByKey("GroupGUID", out ulong guid) && guid != 0) PlacementGroup = Array.Find(groups, p => p.Guid == guid);
    }

    /// <summary>game::banc::InitPreActorMapData (0x7100770cf0), but for what depends on the save data.</summary>
    internal void ReadMapData()
    {
        var it = Iter;
        if (it.TryGetIterByKey("Presence", out var p))
        {
            if (p.TryGetStringByKey("FlagName", out var flag) && flag.Length > 0)
            {
                p.TryGetBoolByKey("IsNegation", out bool negation); p.TryGetBoolByKey("IsCheckLazy", out bool lazy);
                flag = RuntimePath.GameData(flag); Presence = new(flag, Murmur3.Hash(flag), negation, lazy);
            }
        }
        else if (Info.DeleteAfterClearedSageOfFire) Presence = new(SageOfFire, Murmur3.Hash(SageOfFire), true, false);

        Dynamic.TryGetBoolByKey("IsLevelSensorTarget", out bool sensor); IsLevelSensorTarget = sensor;
        Dynamic.TryGetBoolByKey("IsHiddenSmallDungeon", out bool hidden);
        if (Info.Flags.HasFlag(ActorInfoFlags.UseAreaShapeType) && Dynamic.TryGetS32ByKey("RigidBodyShapeType", out int shape)) RigidBodyShapeType = shape & 7;
        IsNewVersion = it.TryGetS32ByKey("Version", out int version) && version > 100;
        IsTurnActorNearEnemy = it.TryGetBoolByKey("TurnActorNearEnemy", out bool turn) && turn || Info.Flags.HasFlag(ActorInfoFlags.IsNearPreActorRender) && IsConstrained();

        GameFloat radius = 0;
        if (it.TryGetFloatByKey("MoveRadius", out float move)) radius += move;
        if (it.TryGetFloatByKey("ExtraCreateRadius", out float extra)) radius += extra;
        if (hidden) radius += 200;
        if (radius > 0) CreateRadius = radius;

        IsPhysicsStable = it.TryGetBoolByKey("IsPhysicsStable", out bool b) && b;
        IsForceActive = it.TryGetBoolByKey("IsForceActive", out b) && b;
        IsInWater = it.TryGetBoolByKey("IsInWater", out b) && b;
        var external = it["ExternalParameter"];
        IsMiasmaSwarmCulling = Switch("IsMiasmaSwarmCulling", ActorInfoFlags.IsMiasmaSwarmCulling);
        IsShortCreateRadiusInHeavy = Switch("IsShortCreateRadiusInHeavy", ActorInfoFlags.IsShortCreateRadiusInHeavy);
        IsInHashList = LoadingPauseHashes.Contains(Hash); IsForLoadingPause = IsInHashList || Info.TraverseForLoadingPause;

        // 0: as in the tables, 1: no, 2: yes, anything else: no
        bool Switch(string key, ActorInfoFlags flag) => external.TryGetS32ByKey(key, out int v) && v != 0 ? v == 2 : Info.Flags.HasFlag(flag);
    }

    private bool IsConstrained()
    {
        var link = Phive["ConstraintLink"]; if (link.IsExistKey("Refers")) return true;
        var owners = link["Owners"];
        for (int i = 0; i < owners.Size; i++) if (owners.GetIterByIndex(i).TryGetU64ByKey("Refer", out ulong r) && r != 0) return true;
        return false;
    }

    public override string ToString() => $"{Info?.Name ?? Gyaml} {Hash:x}";
}
