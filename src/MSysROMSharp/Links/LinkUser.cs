using MSysROMSharp.Hashing;

namespace MSysROMSharp.Links;

/// <summary>A user of a link file: its assets, and what starts them.</summary>
public sealed class LinkUser
{
    private readonly LinkFile _file; private readonly long _params = -1, _sorted; private readonly LinkEntry[] _entries = [];
    public uint NameHash { get; }
    /// <summary>Where it begins in the file; 0 for <see cref="LinkFile.Empty"/>.</summary>
    public long FileOffset { get; }
    /// <summary>The names of its own properties that it asks for.</summary>
    public IReadOnlyList<string> PropertyNames { get; } = [];
    /// <summary>How many different global properties it asks for. The game does not read this.</summary>
    public int GlobalPropertyCount { get; }
    /// <summary>How many of its entries are assets, and how many are containers of the kind <see cref="LinkContainerType.RandomNoRepeat"/>. The game makes room for as many (UserInstance::setupInstanceParam_ 0x7100d77f98).</summary>
    public uint AssetCount { get; }
    /// <inheritdoc cref="AssetCount"/>
    public uint RandomNoRepeatCount { get; }
    /// <summary>Assets and containers. A container has the numbers of the entries in it.</summary>
    public IReadOnlyList<LinkEntry> Entries => _entries;
    /// <summary>The numbers of the entries, in the order of the bytes of their names.</summary>
    public IReadOnlyList<ushort> SortedEntries { get; } = [];
    /// <summary>The slots for actions of an actor: what it does now, or what an animation of it plays.</summary>
    public IReadOnlyList<LinkActionSlot> ActionSlots { get; } = [];
    /// <summary>The actions of all slots.</summary>
    public IReadOnlyList<LinkAction> Actions { get; } = [];
    public IReadOnlyList<LinkPropertyTriggers> Properties { get; } = [];
    /// <summary>What it starts at once and as long as it is there.</summary>
    public IReadOnlyList<LinkAlwaysTrigger> AlwaysTriggers { get; } = [];
    /// <summary>All triggers of actions and of properties, which <see cref="ActionSlots"/> and <see cref="Properties"/> have parts of.</summary>
    public IReadOnlyList<LinkActionTrigger> ActionTriggers { get; } = [];
    /// <inheritdoc cref="ActionTriggers"/>
    public IReadOnlyList<LinkPropertyTrigger> PropertyTriggers { get; } = [];

    internal LinkUser(LinkFile file) { _file = file; IsEmpty = true; }

    /// <summary>ResourceParamCreator::createUserBinParam (0x7100d1bed0) has the same places.</summary>
    internal LinkUser(LinkFile file, uint hash, long at)
    {
        _file = file; var d = file.Data; NameHash = hash; FileOffset = at; int names = d.U16(at + 4); GlobalPropertyCount = d.U16(at + 6); uint count = d.U32(at + 8), slots = d.U32(at + 0x14), actions = d.U32(at + 0x18), actionTriggers = d.U32(at + 0x1c), properties = d.U32(at + 0x20), propertyTriggers = d.U32(at + 0x24), always = d.U32(at + 0x28);
        AssetCount = d.U32(at + 0xc); RandomNoRepeatCount = d.U32(at + 0x10); long o = at + 0x38; PropertyNames = [.. Enumerable.Range(0, names).Select(i => d.Name(d.S64(o + 8L * i)))]; _params = o += 8L * names;
        _sorted = o = d.Table(o, (uint)file.Parameters.User.Count, 4); long calls = o = d.Table(o, count + (count & 1), 2), containers = d.Table(o, count, 0x30); SortedEntries = [.. Enumerable.Range(0, (int)count).Select(i => d.U16(_sorted + 2L * i))];
        _entries = new LinkEntry[count]; for (int i = 0; i < count; i++) _entries[i] = new(this, file, i, calls + 0x30L * i, containers);
        long slotTable = at + d.S64(at + 0x30), actionTable = d.Table(slotTable, slots, 16), triggerTable = d.Table(actionTable, actions, 16), propertyTable = d.Table(triggerTable, actionTriggers, 0x28), propertyTriggerTable = d.Table(propertyTable, properties, 0x18), alwaysTable = d.Table(propertyTriggerTable, propertyTriggers, 0x20); d.Table(alwaysTable, always, 0x18);
        LinkEntry Target(long x) => x % 0x30 == 0 && x >= 0 && x / 0x30 < count ? _entries[x / 0x30] : throw new ResourceLoadException("a trigger is for something that is not there");
        LinkParams? Overwrite(long x) => (int)x == -1 ? null : new LinkParams(file, file.TriggerParams + x, true);
        ActionTriggers = [.. Enumerable.Range(0, (int)actionTriggers).Select(i =>
        {
            long t = triggerTable + 0x28L * i; var flags = (LinkTriggerFlags)d.U16(t + 0x1c); bool after = ((int)flags & 0x1c) == 0x10; long start = d.S64(t + 0x10);
            return new LinkActionTrigger(d.U32(t), Target(d.S64(t + 8)), flags, d.U16(t + 0x1e), Overwrite(d.S64(t + 0x20)), after ? 0 : (int)start, d.S32(t + 0x18), after ? d.Name(start) : null);
        })];
        PropertyTriggers = [.. Enumerable.Range(0, (int)propertyTriggers).Select(i => { long t = propertyTriggerTable + 0x20L * i; return new LinkPropertyTrigger(d.U32(t), Target(d.S64(t + 8)), (LinkTriggerFlags)d.U16(t + 4), d.U16(t + 6), Overwrite(d.S64(t + 0x18)), file.Condition(d.S64(t + 0x10))); })];
        AlwaysTriggers = [.. Enumerable.Range(0, (int)always).Select(i => { long t = alwaysTable + 0x18L * i; return new LinkAlwaysTrigger(d.U32(t), Target(d.S64(t + 8)), (LinkTriggerFlags)d.U16(t + 4), d.U16(t + 6), Overwrite(d.S64(t + 0x10))); })];
        Actions = [.. Enumerable.Range(0, (int)actions).Select(i => { long a = actionTable + 16L * i; return new LinkAction(d.Name(d.S64(a)), d.U8(a + 0xa) != 0, d.S16(a + 8), Part(ActionTriggers, d.S16(a + 8), d.S32(a + 0xc))); })];
        ActionSlots = [.. Enumerable.Range(0, (int)slots).Select(i => { long s = slotTable + 16L * i; return new LinkActionSlot(d.Name(d.S64(s)), d.S16(s + 8), Part(Actions, d.S16(s + 8), d.S16(s + 0xa))); })];
        Properties = [.. Enumerable.Range(0, (int)properties).Select(i => { long p = propertyTable + 0x18L * i; return new LinkPropertyTriggers(d.Name(d.S64(p)), d.U32(p + 8) != 0, d.S32(p + 0xc), Part(PropertyTriggers, d.S32(p + 0xc), d.S32(p + 0x10))); })];
        static IReadOnlyList<T> Part<T>(IReadOnlyList<T> l, int first, int last) => last < first ? [] : first >= 0 && last < l.Count ? [.. l.Skip(first).Take(last - first + 1)] : throw new ResourceLoadException("a user of a link file asks for a trigger that is not there");
    }

    /// <summary>Nothing is in it: see <see cref="LinkFile.Empty"/>.</summary>
    public bool IsEmpty { get; }
    internal LinkEntry EntryAt(int i) => (uint)i < _entries.Length ? _entries[i] : throw new ResourceLoadException("an entry of a link file is not there");

    /// <summary>The entry of a parameter of the user; see <see cref="LinkParamDefineTable.User"/>. All of them are in the file.</summary>
    public LinkValue GetParam(int index) => _params >= 0 && (uint)index < _file.Parameters.User.Count ? new(_file.Data.U32(_params + 4L * index)) : throw new ResourceLoadException("a user has no parameter with this number");
    public int GetInt(int index) => (int)_file.DirectValue(GetParam(index).Index);
    public float GetFloat(int index) => BitConverter.UInt32BitsToSingle(_file.DirectValue(GetParam(index).Index));
    public string GetString(int index) => _file.Data.Name(GetParam(index).Index);

    /// <summary>The groups of sounds that hold each other back (UserResourceSLink::onSetupResourceParam_ 0x7102297390), only in the file of sounds.</summary>
    public IReadOnlyList<LinkArrangeGroup> ArrangeGroups
    {
        get
        {
            const int i = 6; if (IsEmpty || _file.Kind != LinkKind.Sound) return [];      // the place is fixed (UserResourceSLink::onSetupResourceParam_ 0x7102297390)
            var d = _file.Data; long at = _file.ExRegion + GetParam(i).Index; uint n = d.U32(at); d.Table(at + 4, n, 16);
            return [.. Enumerable.Range(0, (int)n).Select(k => { long g = at + 4 + 16L * k; return new LinkArrangeGroup(d.Name(d.S64(g)), (sbyte)d.U8(g + 8), (sbyte)d.U8(g + 9), d.U8(g + 10)); })];
        }
    }

    /// <summary>UserResource::searchAssetCallTableByName (0x7100afd150): the entry with a name, or null. It is found by halving the list, so that of several with the same name it is not always the first.</summary>
    public LinkEntry? FindEntry(string name)
    {
        var key = System.Text.Encoding.UTF8.GetBytes(name); int low = 0, high = _entries.Length - 1;
        while (low <= high)
        {
            int i = low + high >> 1; var e = EntryAt(SortedEntries[i]); int c = key.AsSpan().SequenceCompareTo(e.NameBytes); if (c == 0) return e; if (c > 0) low = i + 1; else high = i - 1;
        }
        return null;
    }
}

/// <summary>An entry of a user: an asset (an effect or a sound with its parameters), or a container that chooses among other entries.</summary>
public sealed class LinkEntry
{
    private readonly LinkFile _file; private readonly long _name;
    public LinkUser User { get; }
    public int Index { get; }
    public string Name { get; }
    internal ReadOnlySpan<byte> NameBytes => _file.Data.TextBytes(_file.Data.NameTable + _name);
    /// <summary>The CRC32 of the first 256 bytes of its name. The game writes it over the one in the file.</summary>
    public uint NameHash { get; }
    /// <summary>The number among the assets, or -1 for a container.</summary>
    public short AssetIndex { get; }
    /// <summary>
    /// 1: a container. 8: is only started if it does not play already (UserInstance::emitImpl 0x7100afd2f0). 0x10: goes on while the rest of the user pauses (Event::pause 0x710127091c).
    /// 0x100 to 0x4000 only occur with sounds, and nothing in the game reads them.
    /// </summary>
    public ushort Flags { get; }
    public bool IsContainer => (Flags & 1) != 0;
    public bool StartsOnlyOnce => (Flags & 8) != 0;
    public bool IgnoresPause => (Flags & 0x10) != 0;
    /// <summary>How often it plays one after the other; -1 without an end.</summary>
    public int RepeatCount { get; }
    /// <summary>The number of the container that it is in, or -1.</summary>
    public int ParentIndex { get; }
    public uint Guid { get; }
    /// <summary>What it has to be, for the container that it is in to take it; or null: always.</summary>
    public LinkCondition? Condition { get; }
    /// <summary>The parameters of an asset.</summary>
    public LinkParams? Params { get; }
    /// <summary>What a container does; null for an asset, and for a container without anything, which starts nothing.</summary>
    public LinkContainer? Container { get; }

    internal LinkEntry(LinkUser user, LinkFile file, int index, long at, long containers)
    {
        _file = file; var d = file.Data; User = user; Index = index; Name = d.Name(_name = d.S64(at)); AssetIndex = d.S16(at + 8); Flags = d.U16(at + 0xa); RepeatCount = d.S32(at + 0xc); ParentIndex = d.S32(at + 0x10); Guid = d.U32(at + 0x14);
        var name = NameBytes; NameHash = Crc32.Compute(name[..Math.Min(name.Length, 256)]); long param = d.S64(at + 0x20); Condition = file.Condition(d.S64(at + 0x28));
        if (!IsContainer) Params = new LinkParams(file, file.AssetParams + param, false); else if ((int)param != -1) Container = new LinkContainer(user, file, containers + param);
    }

    /// <summary>The name of the effect or the sound ("RuntimeAssetName", ResourceAccessor::getAssetName), as it stands in the file. "AssetName" is <see cref="Name"/> again. <see cref="LinkInstance.GetAssetName"/> fills in what stands in brackets in it. "" for a container.</summary>
    public string AssetName => Params?.GetString(1) ?? "";
    public override string ToString() => Name;
}

public enum LinkContainerType : byte
{
    /// <summary>The first one whose condition holds for the value of a property, or for an action.</summary>
    Switch, /// <summary>One by chance, by the weights.</summary>
    Random, /// <summary>The same, but not the same one twice in a row.</summary>
    RandomNoRepeat, /// <summary>All at once; or the one or two that are for the value of a property, mixed.</summary>
    Blend, /// <summary>One after the other.</summary>
    Sequence, /// <summary>One by the values of two properties.</summary>
    Grid, /// <summary>Goes on at another entry, which can be one before it.</summary>
    Jump,
}

/// <summary>A container. <see cref="LinkInstance.Choose"/> has what each kind of it takes.</summary>
public sealed class LinkContainer
{
    private readonly LinkUser _user;
    public LinkContainerType Type { get; }
    /// <summary>The second byte. Not 0: the container goes by a property. A <see cref="LinkContainerType.Blend"/> without it plays all.</summary>
    public byte PropertyFlag { get; }
    public bool ChoosesByProperty => Type == LinkContainerType.Switch || PropertyFlag != 0;
    /// <summary>A <see cref="LinkContainerType.Jump"/> that leads back to itself, which starts nothing. The game finds that out when it gets a user ready (<see cref="LinkResource"/>); in its files the byte is 0.</summary>
    public bool IsEndless { get; internal set; }
    /// <summary>The numbers of the entries in it. For <see cref="LinkContainerType.Jump"/>, <see cref="First"/> is the entry where it goes on.</summary>
    public int First { get; }
    /// <inheritdoc cref="First"/>
    public int Last { get; }
    public IEnumerable<LinkEntry> Children { get { for (int i = First; i <= Last; i++) yield return _user.EntryAt(i); } }
    /// <summary>The property that it goes by, or the slot for actions if <see cref="IsByAction"/>.</summary>
    public string PropertyName { get; } = "";
    /// <summary>-1 in all files of the game, which does not read it.</summary>
    public int WatchPropertyId { get; } = -1;
    /// <summary>The place in <see cref="LinkFile.GlobalProperties"/>, or in <see cref="LinkFile.LocalPropertyNames"/>; -1: none.</summary>
    public short PropertyIndex { get; internal set; } = -1;
    public bool IsGlobal { get; }
    /// <summary>A switch that goes by what a slot does at the moment.</summary>
    public bool IsByAction { get; }
    public LinkGrid? Grid { get; }

    internal LinkContainer(LinkUser user, LinkFile file, long at)
    {
        var d = file.Data; _user = user; Type = (LinkContainerType)d.U8(at); PropertyFlag = d.U8(at + 1); IsEndless = d.U8(at + 2) != 0; First = d.S32(at + 4); Last = d.S32(at + 8);
        if (Type > LinkContainerType.Jump) throw new ResourceLoadException($"container of the kind {(int)Type}");
        if (ChoosesByProperty) { PropertyName = d.Name(d.S64(at + 0x10)); WatchPropertyId = d.S32(at + 0x18); PropertyIndex = d.S16(at + 0x1c); IsGlobal = d.U8(at + 0x1e) != 0; IsByAction = d.U8(at + 0x1f) != 0; }
        else if (Type == LinkContainerType.Grid) Grid = new LinkGrid(d, at);
    }
}

/// <summary>A table of entries by the values of two properties with names for their values.</summary>
public sealed class LinkGrid
{
    private readonly uint[][] _values = new uint[2][]; private readonly int[] _entries; private readonly ushort _flags;
    public string[] PropertyNames { get; }
    /// <summary>As <see cref="LinkContainer.PropertyIndex"/>.</summary>
    public short[] PropertyIndices { get; }
    public bool IsGlobal(int axis) => (_flags >> axis & 1) != 0;
    /// <summary>
    /// The values along an axis. For a global property they are those of the property (before there are any, places of names); for one of a user, numbers in <see cref="LinkFile.LocalEnumNames"/>.
    /// </summary>
    public uint[] Values(int axis) => _values[axis];
    public int Entry(int first, int second) => _entries[first * _values[1].Length + second];

    internal LinkGrid(LinkData d, long at)
    {
        PropertyNames = [d.Name(d.S64(at + 0x10)), d.Name(d.S64(at + 0x18))]; PropertyIndices = [d.S16(at + 0x20), d.S16(at + 0x22)]; _flags = d.U16(at + 0x24); int a = d.U8(at + 0x26), b = d.U8(at + 0x27); long o = at + 0x28;
        _values[0] = Read(a); _values[1] = Read(b); _entries = [.. Read(a * b).Select(x => (int)x)];
        uint[] Read(int n) { var r = new uint[n]; for (int i = 0; i < n; i++, o += 4) r[i] = d.U32(o); return r; }
    }
}

public enum LinkCompareType : byte { Equal, Greater, GreaterOrEqual, Less, LessOrEqual, NotEqual }

/// <summary>How the share of an entry goes up and down towards the ends of its range (0x7100f415f8).</summary>
public enum LinkBlendCurve : byte { Linear, Square, SquareRoot, Sine, /// <summary>Full from the middle on.</summary>
    Half, /// <summary>Always full.</summary>
    One }

/// <summary>What an entry needs to be taken by the container that it is in, or a trigger by the value of a property.</summary>
public sealed class LinkCondition
{
    internal readonly int Size;
    /// <summary>The place of the name of the value among those of the file. The game looks here whatever the condition is made for.</summary>
    internal readonly int NameIndex;
    /// <summary>The kind of container that it is made for.</summary>
    public LinkContainerType ContainerType { get; }
    /// <summary>What kind of value the property has. The game goes by the property itself.</summary>
    public LinkPropertyType PropertyType { get; }
    public LinkCompareType CompareType { get; }
    /// <summary>The game has found <see cref="GlobalValue"/>.</summary>
    public bool IsSolved { get; internal set; }
    public bool IsGlobal { get; }
    /// <summary>The value of a global property, or the CRC32 of the name of an action. Else the number of <see cref="ValueName"/> in <see cref="LinkFile.LocalEnumNames"/>.</summary>
    public int GlobalValue { get; internal set; }
    /// <summary>The name of the value, or of the action.</summary>
    public string? ValueName { get; }
    /// <summary>The value for a property that has no names, as its bits: <see cref="LinkPropertyType"/> says which kind of number it is.</summary>
    public uint Value { get; }
    /// <summary>How likely it is for <see cref="LinkContainerType.Random"/> and <see cref="LinkContainerType.RandomNoRepeat"/>, as against the others.</summary>
    public float Weight { get; }
    /// <summary>For <see cref="LinkContainerType.Sequence"/>: goes on with the next one also when it fades out.</summary>
    public bool ContinuesOnFade { get; }
    /// <summary>The range of <see cref="LinkContainerType.Blend"/>.</summary>
    public float Min { get; }
    /// <inheritdoc cref="Min"/>
    public float Max { get; }
    public LinkBlendCurve MinCurve { get; }
    public LinkBlendCurve MaxCurve { get; }

    internal LinkCondition(LinkData d, long at, long offset)
    {
        // the game takes the numbers without a look at the kind, so all are read, as far as the file goes
        uint U32(int o) => at + o + 4 <= d.Length ? d.U32(at + o) : 0; uint type = d.U32(at); ContainerType = (LinkContainerType)type; uint first = U32(4), third = U32(12); NameIndex = GlobalValue = (int)U32(8); Value = third;
        PropertyType = (LinkPropertyType)(byte)first; CompareType = (LinkCompareType)(byte)(first >> 8); IsSolved = (byte)(first >> 16) != 0; IsGlobal = first >> 24 != 0;
        Weight = Min = BitConverter.UInt32BitsToSingle(first); Max = BitConverter.Int32BitsToSingle(NameIndex); MinCurve = (LinkBlendCurve)(byte)third; MaxCurve = (LinkBlendCurve)(byte)(third >> 8);
        Size = type switch
        {
            0 => PropertyType == LinkPropertyType.Enum ? 24 : 16, 1 or 2 or 4 => 8, 3 => 16,
            _ => throw new ResourceLoadException($"a condition at {offset:x} is of the kind {type}"),       // the exe goes round for ever here (0x710130c194)
        };
        if (type == 0 && PropertyType == LinkPropertyType.Enum) ValueName = d.Name(d.S64(at + 0x10)); ContinuesOnFade = type == 4 && first != 0;
        d.Bytes(at, Size);
    }
}

/// <summary>When a trigger starts and stops what it is for.</summary>
[Flags]
public enum LinkTriggerFlags : ushort
{
    /// <summary>Of a trigger of an action: goes on with what the action before has started already, instead of starting it again. Of one of a property: does not start by the value that the property has from the beginning.</summary>
    Once = 1, /// <summary>As soon as the action begins.</summary>
    OnBegin = 4, /// <summary>When the action ends.</summary>
    OnEnd = 8, /// <summary>When the action begins right after another one: <see cref="LinkActionTrigger.PreviousAction"/>.</summary>
    AfterAction = 0x10,
}

/// <remarks>Overwrite: the parameters that it puts in the place of those of the asset, or null. OverwriteHash: of what is in Overwrite. The game does not read it.</remarks>
public abstract record LinkTrigger(uint Guid, LinkEntry Target, LinkTriggerFlags Flags, ushort OverwriteHash, LinkParams? Overwrite);

/// <remarks>StartFrame: the frame of the action that it starts at, if Flags does not say something else. EndFrame: the frame from which on it is over, for what plays without an end.</remarks>
public sealed record LinkActionTrigger(uint Guid, LinkEntry Target, LinkTriggerFlags Flags, ushort OverwriteHash, LinkParams? Overwrite, int StartFrame, int EndFrame, string? PreviousAction) : LinkTrigger(Guid, Target, Flags, OverwriteHash, Overwrite)
{
    public bool GoesByFrame => ((int)Flags & 0x1c) == 0;
}

public sealed record LinkPropertyTrigger(uint Guid, LinkEntry Target, LinkTriggerFlags Flags, ushort OverwriteHash, LinkParams? Overwrite, LinkCondition? Condition) : LinkTrigger(Guid, Target, Flags, OverwriteHash, Overwrite);

public sealed record LinkAlwaysTrigger(uint Guid, LinkEntry Target, LinkTriggerFlags Flags, ushort OverwriteHash, LinkParams? Overwrite) : LinkTrigger(Guid, Target, Flags, OverwriteHash, Overwrite);

/// <summary>A place for actions, one at a time.</summary>
public sealed record LinkActionSlot(string Name, int FirstAction, IReadOnlyList<LinkAction> Actions)
{
    /// <summary>ActionTriggerCtrl::changeAction (0x7100a35bf8): what counts for an action with a name. null if there is nothing for it.</summary>
    public LinkAction? Find(string action) => Actions.FirstOrDefault(a => a.IsPrefix ? action.StartsWith(a.Name, StringComparison.Ordinal) : a.Name == action);
}

/// <remarks>IsPrefix: is for all actions whose name begins like this.</remarks>
public sealed record LinkAction(string Name, bool IsPrefix, int FirstTrigger, IReadOnlyList<LinkActionTrigger> Triggers);

/// <summary>What a user starts by the values of one property.</summary>
/// <remarks>FirstTrigger: the number of the first trigger in <see cref="LinkUser.PropertyTriggers"/>.</remarks>
public sealed record LinkPropertyTriggers(string Name, bool IsGlobal, int FirstTrigger, IReadOnlyList<LinkPropertyTrigger> Triggers);

/// <summary>A group of sounds of which only some play at once.</summary>
/// <remarks>Limit: how many. Method: which one gives way. Below 0, the group does not count. Flag: the game turns it round.</remarks>
public readonly record struct LinkArrangeGroup(string Name, sbyte Limit, sbyte Method, byte Flag);
