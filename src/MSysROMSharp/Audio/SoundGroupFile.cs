using System.Buffers.Binary;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;
using MSysROMSharp.IO;

namespace MSysROMSharp.Audio;

/// <summary>How a fade runs from one volume to the other. The names are the exe's.</summary>
public enum SoundFadeType { Linear, Square, Sqrt, Sin }

/// <summary>What is done to a group while something is ducked.</summary>
/// <param name="Group">The group that gets quieter.</param>
/// <param name="Volume">Its volume meanwhile.</param>
/// <param name="DuckInTime">Seconds until it is that quiet.</param>
/// <param name="DuckOutTime">Seconds until it is as loud as before.</param>
/// <param name="FadeType">How it gets there. The words of a file are only compared with the four that are known, and another number stays what it is.</param>
/// <param name="IsImmediatelyFadeInIfEmpty">Only for manual ducking; false for that of a group.</param>
public readonly record struct SoundDuckingTarget(string Group, float Volume, float DuckInTime, float DuckOutTime, SoundFadeType FadeType, bool IsImmediatelyFadeInIfEmpty);

/// <summary>Makes groups quieter while something goes on (aal::GroupDucker).</summary>
/// <param name="StartDelayTime">Seconds until it starts.</param>
/// <param name="EndDelayTime">Seconds until it ends when what it is for has ended.</param>
/// <param name="ForceEndTime">It ends after so many seconds in any case. Not above 0: it does not.</param>
/// <param name="EnableStartInForceEndRecover">Whether it may start again while the volumes come back after such an end.</param>
/// <param name="Targets">The groups that get quieter: only such as there are, each once.</param>
public sealed record SoundDucking(float StartDelayTime, float EndDelayTime, float ForceEndTime, bool EnableStartInForceEndRecover, IReadOnlyList<SoundDuckingTarget> Targets);

/// <summary>Which sounds of a group stay when there are too many. The names are those of the exe's classes (aal::ActiveSoundLimiterPriorityEarlier and so on).</summary>
public enum SoundLimitKind { None, PriorityEarlier, PriorityLater, Earlier, Later }

/// <summary>How many sounds of a group are heard at once (aal::ActiveSoundLimiter).</summary>
/// <param name="Kind">Which ones stay.</param>
/// <param name="Count">How many. Below 0 there is no limit.</param>
/// <param name="SortsQuietLast">Sounds that are ending, or that something else keeps quiet, are set apart when the sounds are put in order.</param>
/// <param name="Stops">Those that are too many are stopped. Otherwise they are only not heard.</param>
public sealed record ActiveSoundLimit(SoundLimitKind Kind, int Count, bool SortsQuietLast, bool Stops);

/// <summary>How many sounds of a group may start in the same frame (aal::RequestSoundLimiter::calcLimit 0x7102285630).</summary>
/// <param name="Count">How many start. Below 0 there is no limit.</param>
/// <param name="DelayedCount">How many of the others start later instead of never.</param>
/// <param name="DelayTime">Seconds between them.</param>
/// <param name="VolumeRate">Each is quieter than the one before by this factor.</param>
/// <param name="PriorityRate">The same for its priority.</param>
public sealed record RequestSoundLimit(int Count, int DelayedCount, float DelayTime, float VolumeRate, float PriorityRate);

/// <summary>A volume with which a group goes to a bus.</summary>
/// <param name="Bus">"FinalMix", or a bus of Sound/Bus/BusSetting.byml. One that is not there is passed over.</param>
/// <param name="Volume">The volume.</param>
public readonly record struct SoundBusSend(string Bus, float Volume);

/// <summary>A sound group or a folder of them, with the values as the game has them after it read the file (aal::GroupMgr::setupGroupParamWithResource_ 0x7100fc9248).</summary>
public sealed class SoundGroup
{
    internal SoundGroup(string name, bool folder, SoundGroup? parent) { Name = name; IsFolder = folder; Parent = parent; }
    internal readonly List<SoundGroup> _children = [];

    public string Name { get; }
    /// <summary>A folder only passes its values on. Sounds are in groups.</summary>
    public bool IsFolder { get; }
    public SoundGroup? Parent { get; }
    public IReadOnlyList<SoundGroup> Children => _children;
    /// <summary>Bits that the game's own code goes by. The sound system only keeps them.</summary>
    public uint Flags { get; internal set; }
    public float Volume { get; internal set; } = 1;
    public float Pitch { get; internal set; } = 1;
    /// <summary>Between the channels and the deep one (LFE), 0 to 2: above 1 the channels get quieter, below 1 the deep one.</summary>
    public float LfeBalance { get; internal set; }
    /// <summary>The kind of the first filter; -1 leaves it to the group above.</summary>
    public int FilterType { get; internal set; } = -1;
    /// <summary>How far the first filter goes, 0 to 1. Added to that of the group above.</summary>
    public float FilterValue { get; internal set; }
    /// <summary>The kind of the second filter; -1 leaves it to the group above.</summary>
    public int Filter2Type { get; internal set; } = -1;
    public float Filter2Value { get; internal set; }
    /// <summary>Degrees by which the sounds are turned around the listener.</summary>
    public int Angle { get; internal set; }
    /// <summary>-1 to 1, added to how far apart the channels are.</summary>
    public float Spread { get; internal set; }
    /// <summary>A volume for the channels at the side only.</summary>
    public float SideVolume { get; internal set; } = 1;
    /// <summary>The lowest volume that ducking may lead to.</summary>
    public float DuckingFloor { get; internal set; }
    /// <summary>False: the volumes of several duckings are multiplied. True: the lowest one counts.</summary>
    public bool DuckingTakesLowest { get; internal set; } = true;
    /// <summary>What a sound of this group does to other groups.</summary>
    public SoundDucking Ducking { get; internal set; } = new(0, 0, 0, false, []);
    /// <summary>The <see cref="SoundGroupFile.ManualDuckings"/> that is on while a sound of this group is heard; null for none.</summary>
    public string? ManualDucking { get; internal set; }
    /// <summary>The number that says which kind of limit there is, as it is in the file: <see cref="ActiveLimit"/> is null for one that is unknown.</summary>
    public int ActiveLimitKind { get; internal set; }
    public ActiveSoundLimit? ActiveLimit { get; internal set; }
    public RequestSoundLimit? RequestLimit { get; internal set; }
    /// <summary>Seconds that have to pass between the starts of two sounds; null if it does not matter.</summary>
    public float? RequestInterval { get; internal set; }
    /// <summary>A value that only groups have. It is 0 for all in the game's file, and what it does was not found.</summary>
    public float Value1B0 { get; internal set; }
    /// <summary>The volumes for certain buses, in the order of the file.</summary>
    public IReadOnlyList<SoundBusSend> BusSends { get; internal set; } = [];
    /// <summary>A bus that is chosen for the group, with two switches; null if there is none. The game looks it up in the bus settings and leaves all this alone if it is not there.</summary>
    public (string Name, byte Switch0, byte Switch1)? Bus { get; internal set; }
    public override string ToString() => Name;
}

/// <summary>Groups that can be paused together.</summary>
/// <param name="Name">What the game asks for.</param>
/// <param name="Targets">The names of the groups. They are not looked up here.</param>
public sealed record SoundPause(string Name, IReadOnlyList<string> Targets);

/// <summary>
/// The groups that all sounds are sorted into ("AGST", .bagst; aal::GroupReader 0x7100f2e1c4 and aal::GroupMgr::setupWithResource_ 0x7100f2dac8). The game has
/// one, Sound/Group/GroupSetting.Product.110.bagst.
/// </summary>
public sealed class SoundGroupFile
{
    /// <summary>What alto::System::initialize 0x7100f28c1c puts in front of the name of the sound settings, and behind it.</summary>
    public static string PathOf(string config) => config == "altoConfig" ? "Sound/Group/GroupSetting.bagst" : $"Sound/Group/GroupSetting.{config}.bagst";

    private readonly FileData _f;
    private readonly int _table, _strings;
    private readonly Dictionary<string, SoundGroup> _byName = new(StringComparer.Ordinal);
    private readonly List<SoundGroup> _groups = [];

    /// <summary>2 to 9. The game's file has 9.</summary>
    public int Version { get; }
    /// <summary>The folder that all others are in. Its name does not come from the file.</summary>
    public SoundGroup Root { get; }
    /// <summary>All groups and folders, each before its children.</summary>
    public IReadOnlyList<SoundGroup> Groups => _groups;
    /// <summary>The group of sounds that name none, or one that is not there.</summary>
    public SoundGroup DefaultGroup { get; }
    /// <summary>Duckings that the game or a group turns on by name (aal::ManualDuckingMgr::initialize 0x7100fa33e0).</summary>
    public IReadOnlyDictionary<string, SoundDucking> ManualDuckings { get; }
    /// <summary>(aal::PauseMgr::setupWithResource 0x710126b880)</summary>
    public IReadOnlyList<SoundPause> Pauses { get; }

    /// <exception cref="ResourceLoadException">The game refuses the file, and has nothing but the groups "Root" and "Default" then; or it is damaged.</exception>
    public SoundGroupFile(ReadOnlyMemory<byte> data)
    {
        var f = _f = new FileData(data, "sound groups"); if (f.U32(0) != 0x54534741) throw f.Broken("not AGST"); if (f.U8(4) == 0xfe && f.U8(5) == 0xff) throw f.Broken("big-endian");
        Version = f.U16(6); if (Version is < 2 or > 9) throw f.Broken($"the unknown version {Version}");
        int tree = f.I32(12); _table = f.I32(16); _strings = f.I32(Version switch { 2 or 3 => 0x14, 4 => 0x18, < 8 => 0x1c, _ => 0x20 });
        int ducking = Version >= 4 ? f.I32(0x14) : 0, pause = Version >= 5 ? f.I32(0x18) : 0;
        Record(f.I32(tree + 0x10)); Root = Add("Root", true, null); Children(tree + 0xc, Root); Set(tree + 0xc);
        DefaultGroup = _byName.GetValueOrDefault(f.Text(_strings + 8 + f.I32(tree + 8))) is { IsFolder: false } g ? g : throw f.Broken("the default group is not there");
        ManualDuckings = Duckings(Table(ducking)); Pauses = [.. ReadPauses(Table(pause))];
    }

    public SoundGroup? Find(string name) => _byName.GetValueOrDefault(name);

    private int Record(int index) => index < _f.I32(_table + 8) && _f.I32(_table + 0xc + 4 * index) is var o and not 0 ? o : throw _f.Broken($"there is no group {index}");
    private string Text(int at) => _f.Text(_strings + 8 + at);
    // a second group with a name is made, but only its children are used
    private SoundGroup Add(string name, bool folder, SoundGroup? parent) { var g = new SoundGroup(name, folder, parent); if (_byName.TryAdd(name, g)) { _groups.Add(g); parent?._children.Add(g); } return g; }

    private void Children(int node, SoundGroup parent)
    {
        int count = _f.I32(node + 8); node += 0xc;
        for (; count > 0; count--, node += _f.I32(node))
        {
            int r = Record(_f.I32(node + 4)); string name = Text(_f.I32(r)); bool folder = _f.I32(r + 4) != 0;
            if (name.Length > 0 && Add(name, folder, parent) is var g && folder) Children(node, g);
        }
    }

    // the values are read when all groups are there, folder by folder. Where two groups have the same name, the first one gets the values of both, one after the other
    private void Set(int node)
    {
        var f = _f; int r = Record(f.I32(node + 4)); if (_byName.GetValueOrDefault(Text(f.I32(r))) is not { } g) throw f.Broken($"the group \"{Text(f.I32(r))}\" is not there");
        float F(int i) => f.F32(r + 4 * i); int I(int i) => f.I32(r + 4 * i); float Positive(int i, float otherwise) => F(i) >= 0 ? F(i) : otherwise;
        g.Flags = (uint)I(3); g.Volume = Positive(4, g.Volume); g.Pitch = Positive(5, g.Pitch); g.LfeBalance = F(6); g.FilterValue = F(7); g.Filter2Type = I(8); g.Filter2Value = F(9); g.Angle = I(10); g.Spread = F(11);
        g.SideVolume = Positive(14, g.SideVolume); if (F(15) != -1 && I(15) > -1) g.FilterType = I(15);
        g.ActiveLimitKind = I(22); if (I(22) is >= 1 and <= 4 and var kind) g.ActiveLimit = new((SoundLimitKind)kind, I(23), f.U8(r + 0x62) != 0, f.U8(r + 0x63) != 0);
        g.RequestLimit = I(25) == 0 ? null : new(I(26), Math.Max(I(27), 0), F(28) < 0 ? 0 : F(28), F(29) is >= 0 and <= 1 ? F(29) : 1, F(30) < 0 || F(30) > 1 ? 1 : F(30));
        g.RequestInterval = I(31) == 0 ? null : Positive(32, 0);
        if (F(37) is >= 0 and <= 1) g.DuckingFloor = F(37); g.DuckingTakesLowest = I(38) == 1;
        var targets = new List<SoundDuckingTarget>(g.Ducking.Targets); int count = I(39), behind = r + 0xa0 + 0x14 * count;
        for (int i = 0, t = r + 0xa0; i < count; i++, t += 0x14) Target(targets, Text(f.I32(t)), f.F32(t + 4), f.F32(t + 8), f.F32(t + 12), f.I32(t + 16), false);
        g.Ducking = new(F(34), F(35), F(36), false, targets); if (I(1) == 0 && !g.IsFolder) g.Value1B0 = Positive(33, 0);
        if (I(1) == 1) for (int n = f.I32(node + 8), child = node + 0xc; n > 0; n--, child += f.I32(child)) Set(child);
        g.Ducking = g.Ducking with { EnableStartInForceEndRecover = Version >= 3 && f.I32(behind) != 0 };
        g.ManualDucking = Version >= 3 && f.I32(behind + 4) is not 0 and var source && Text(source) is { Length: > 0 } name ? name : null; if (Version < 3) return;
        if (f.I32(behind + 0x14) > 0 && f.I32(behind + 0x18) is > 0 and var sends)
        {
            var b = new List<SoundBusSend>(g.BusSends); for (int i = 0, p = behind + 0x1c; i < sends; i++, p += 8) b.Add(new(f.Text(p + f.I32(p)), f.F32(p + 4))); g.BusSends = b;
        }
        if (Version > 5) { int p = behind + 0x14 + f.I32(behind + 0x14); if (f.Text(p + 10) is { Length: > 0 } bus) g.Bus = (bus, f.U8(p + 8), f.U8(p + 9)); }
    }

    private void Target(List<SoundDuckingTarget> to, string group, float volume, float duckIn, float duckOut, int fade, bool immediately)
    {
        if (_byName.ContainsKey(group) && !to.Exists(t => t.Group == group)) to.Add(new(group, volume, duckIn, duckOut, (SoundFadeType)fade, immediately));     // aal::GroupDucker::createAndAddTarget 0x7100fa3c18
    }

    // a part with a table in it: 4 letters, the size, and the table
    private ByamlIter Table(int at) => at != 0 && _f.I32(at + 4) is not 0 and var size ? new ByamlIter(new ByamlDocument(_f.Slice(at + 8, size))) : default;

    private Dictionary<string, SoundDucking> Duckings(ByamlIter all)
    {
        var r = new Dictionary<string, SoundDucking>(StringComparer.Ordinal);
        foreach (var (name, d) in all.IsValid ? all.Pairs() : [])
        {
            float start = 0, end = 0, force = 0; bool enable = false; var targets = new List<SoundDuckingTarget>();
            if (d.TryGetIterByKey("DuckerParams", out var p)) { p.TryGetFloatByKey("StartDelayTime", out start); p.TryGetFloatByKey("EndDelayTime", out end); p.TryGetFloatByKey("ForceEndTime", out force); p.TryGetBoolByKey("EnableStartInForceEndRecover", out enable); }
            if (d.TryGetIterByKey("Targets", out var list)) foreach (var t in list.Elements())
            {
                t.TryGetStringByKey("TargetGroupName", out var group); if (!t.TryGetFloatByKey("Volume", out float volume)) volume = 1; t.TryGetFloatByKey("DuckInTime", out float duckIn); t.TryGetFloatByKey("DuckOutTime", out float duckOut);
                t.TryGetStringByKey("FadeType", out var fade); t.TryGetBoolByKey("IsImmediatelyFadeInIfEmpty", out bool immediately);
                Target(targets, group, volume, duckIn, duckOut, fade switch { "Square" => 1, "Sqrt" => 2, "Sin" => 3, _ => 0 }, immediately);
            }
            r[name] = new(start, end, force, enable, targets);
        }
        return r;
    }

    private static IEnumerable<SoundPause> ReadPauses(ByamlIter all)
    {
        foreach (var (name, p) in all.IsValid ? all.Pairs() : [])
            yield return new(name, p.TryGetIterByKey("Targets", out var list) ? [.. list.Elements().Select(t => t.TryGetStringByKey("TargetGroupName", out var g) ? g : "")] : []);
    }

    /// <summary>What the game finds a ducking or a pause by.</summary>
    public static uint HashOf(string name) => Murmur3.Hash(name);
}
