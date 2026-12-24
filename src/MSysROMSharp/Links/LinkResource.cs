using System.Text;
using MSysROMSharp.Banc;

namespace MSysROMSharp.Links;

/// <summary>
/// What the system for effects and the one for sounds (xlink2::SystemELink, SystemSLink) each have for all of their users: random numbers (sead::Random), which begin with the time
/// (System::System 0x7100df375c), so that the same choices do not come twice; and for sounds, which ones were taken last.
/// </summary>
public sealed class LinkSystem
{
    private uint _x, _y, _z, _w;
    public LinkSystem(uint x, uint y, uint z, uint w) { _x = x; _y = y; _z = z; _w = w; }
    /// <summary>sead::Random::init: the four numbers from one. The game takes the lower half of the tick counter.</summary>
    public LinkSystem(uint seed) { _x = Next(seed, 1); _y = Next(_x, 2); _z = Next(_y, 3); _w = Next(_z, 4); static uint Next(uint s, uint i) => (s ^ s >> 30) * 0x6C078965 + i; }

    public uint NextU32() { uint t = _x ^ _x << 11; _x = _y; _y = _z; _z = _w; return _w = _w ^ _w >> 19 ^ t ^ t >> 8; }
    /// <summary>Goes on from these four numbers.</summary>
    public void SetState(uint x, uint y, uint z, uint w) { _x = x; _y = y; _z = z; _w = w; }

    // For sounds: which child each container of the kind RandomNoRepeat took last, by the hash of its name, so that containers with the same name in several users share it. There is room for
    // 2,048 of them (game::sound::GameSoundModule::prepare_ 0x710110c684); any more share one place. 255 at first. The game keeps the last three, but only looks at the last.
    private readonly Dictionary<uint, byte> _taken = []; private byte _takenByOthers = 255;
    internal int LastTaken(uint name) => _taken.TryGetValue(name, out byte last) ? last : name != 0 && _taken.Count < 2048 ? _taken[name] = 255 : _takenByOthers;
    internal void SetLastTaken(uint name, int child) { if (_taken.ContainsKey(name)) _taken[name] = (byte)child; else _takenByOthers = (byte)child; }

    /// <summary>From 0 to below 1.</summary>
    public float NextFloat() => BitConverter.UInt32BitsToSingle(NextU32() >> 9 | 0x3f800000) - 1;
}

/// <summary>
/// A user of a link file together with the properties of an actor (UserResource::setupResourceParam_ 0x7100d79be8): the file only has names of properties and values,
/// their places and numbers come from the actor.
/// </summary>
public sealed class LinkResource
{
    private readonly sbyte[] _local; private readonly short[] _solved; private readonly Dictionary<LinkGrid, short[]> _grids = []; private readonly Dictionary<LinkPropertyTrigger, int> _triggers = [];
    private readonly Dictionary<int, (int Property, byte Start, byte After, byte Length)> _brackets = [];
    public LinkFile File { get; }
    public LinkUser User { get; }
    /// <summary>The properties of the actor: those of its <see cref="LinkPropertyList"/>, then those of its blackboard (XLinkComponent::postInitialize 0x7100d75a44).</summary>
    public IReadOnlyList<LinkProperty?> Properties { get; }

    /// <remarks>user: null for a user that the file does not have.</remarks>
    public LinkResource(LinkFile file, LinkUser? user, IReadOnlyList<LinkProperty?> properties)
    {
        File = file; User = user ?? file.Empty; Properties = properties; _local = new sbyte[user == null ? 0 : file.LocalPropertyNames.Count]; Array.Fill(_local, (sbyte)-1); _solved = new short[User.Entries.Count]; Array.Fill(_solved, (short)-1);
        var names = file.LocalPropertyNameBytes;
        for (int i = 0; i < properties.Count && _local.Length > 0; i++)
        {
            if (properties[i] is not { } p) continue; var key = Encoding.UTF8.GetBytes(p.Name);
            for (int low = 0, high = _local.Length - 1; low <= high;) { int at = low + high >> 1, c = key.AsSpan().SequenceCompareTo(names[at]); if (c == 0) { _local[at] = (sbyte)i; break; } if (c > 0) low = at + 1; else high = at - 1; }
        }
        foreach (var e in User.Entries)
        {
            if (e.Container is { ChoosesByProperty: true } c)
            {
                if (!c.IsGlobal && c.PropertyIndex >= 0 && Local(c.PropertyIndex) is { Type: LinkPropertyType.Enum } p) for (int k = c.First; k <= c.Last; k++) if (User.EntryAt(k).Condition is { } condition) _solved[k] = Solve(p, condition.NameIndex);
            }
            else if (e.Container?.Grid is { } g)
            {
                var v = new short[g.Values(0).Length + g.Values(1).Length]; int o = 0;
                for (int axis = 0; axis < 2; o = g.Values(0).Length, axis++) if (!g.IsGlobal(axis) && g.PropertyIndices[axis] >= 0 && Local(g.PropertyIndices[axis]) is { Type: LinkPropertyType.Enum } p) for (int k = 0; k < g.Values(axis).Length; k++) v[o + k] = Solve(p, (int)g.Values(axis)[k]);
                _grids[g] = v;
            }
            if (e.Params?[1] is { } asset) FindBracket(e.Index, Encoding.UTF8.GetBytes(file.Data.Name(asset.Index)));
        }
        // UserResource::solveNeedObserveFlag_ (0x71007cfa4c): a jump that leads back to itself starts nothing
        foreach (var e in User.Entries) if (e.ParentIndex < 0 || !User.EntryAt(e.ParentIndex).IsContainer) { int depth = 0; if (GoesRound(e, ref depth) && e.Container is { Type: LinkContainerType.Jump } jump) jump.IsEndless = true; }
        foreach (var t in User.Properties) if (!t.IsGlobal && IndexOf(t.Name) is var i and >= 0 && properties[i] is { Type: LinkPropertyType.Enum } p) foreach (var trigger in t.Triggers) _triggers[trigger] = Solve(p, trigger.Condition?.NameIndex ?? throw new ResourceLoadException($"a trigger of {t.Name} has no condition"));
        bool GoesRound(LinkEntry e, ref int depth)
        {
            if (depth > 31) return true; if (e.Container is not { First: >= 0, Last: >= 0 } c) return false; depth++;
            for (int k = c.First; k <= c.Last; k++) if (GoesRound(User.EntryAt(k), ref depth)) return true;
            depth--; return false;
        }
        short Solve(LinkProperty p, int name) => p.Entries.Count == 0 ? (short)-1 : (short)(p.FindValue((uint)name < file.LocalEnumNames.Count ? file.LocalEnumNames[name] : throw new ResourceLoadException("a name of a value is not in the table")) ?? -1);
    }

    private void FindBracket(int entry, byte[] name)
    {
        int start = Array.IndexOf(name, (byte)'['); if (start < 0) return; int end = Array.IndexOf(name, (byte)']', start); if (end < 0) return;
        var key = name.AsSpan(start + 1, Math.Min(end - start - 1, 63));
        for (int i = 0; i < Properties.Count; i++)
        {
            if (Properties[i] is not { } p) throw new ResourceLoadException("a user asks for a property that is not there"); if (!key.SequenceEqual(Encoding.UTF8.GetBytes(p.Name))) continue;
            if (p.Type == LinkPropertyType.Enum) _brackets[entry] = (i, (byte)start, (byte)(end + 1), (byte)(name.Length - end)); return;
        }
    }

    /// <summary>The place in <see cref="Properties"/> of a number in <see cref="LinkFile.LocalPropertyNames"/>, or -1.</summary>
    public int LocalPropertyIndex(int fileIndex) => _local.Length == 0 ? throw new ResourceLoadException("a user asks for a property, and the file has none") : _local[(uint)fileIndex < _local.Length ? fileIndex : 0];
    private LinkProperty? Local(int fileIndex) => LocalPropertyIndex(fileIndex) is var i and >= 0 ? Properties[i] : null;
    /// <summary>User::searchPropertyIndex: the first property with a name, or -1.</summary>
    public int IndexOf(string name) { for (int i = 0; i < Properties.Count; i++) if (Properties[i]?.Name == name) return i; return -1; }
    /// <summary>The number that an entry needs the property to have, for a switch by a property of the actor with names; -1 if there is no such name.</summary>
    public short SolvedValue(int entry) => _solved[entry];
    /// <summary>The same for the two axes of a grid, one after the other.</summary>
    public IReadOnlyList<short> SolvedValues(LinkGrid grid) => _grids[grid];
    /// <summary>The same for a trigger.</summary>
    public int SolvedValue(LinkPropertyTrigger trigger) => _triggers.GetValueOrDefault(trigger, -1);
    internal (int Property, byte Start, byte After, byte Length)? Bracket(int entry) => _brackets.TryGetValue(entry, out var b) ? b : null;
    /// <summary>The property whose value stands in brackets in the name of an asset, or -1.</summary>
    public int BracketProperty(LinkEntry entry) => Bracket(entry.Index)?.Property ?? -1;
}

/// <summary>
/// A user as it is in the game at one moment, with the values of its properties and what it does. It answers which entries are started, and with what numbers.
/// The values are bits: a whole number, the bits of a float, or 0 and 1, as the property has them.
/// </summary>
public sealed class LinkInstance(LinkResource resource, uint[] globals)
{
    private readonly (int Container, int Child)[] _last = new (int, int)[Math.Min(resource.User.RandomNoRepeatCount, (uint)resource.User.Entries.Count)];      // a place with container 0 is free
    public LinkResource Resource { get; } = resource;
    /// <summary>The values of <see cref="LinkFile.GlobalProperties"/>. All users have the same.</summary>
    public uint[] Globals { get; } = globals;
    /// <summary>The values of <see cref="LinkResource.Properties"/>.</summary>
    public uint[] Values { get; } = new uint[resource.Properties.Count];
    /// <summary>The slots for actions that the actor has, with the CRC32 of the name of what each does; null: nothing.</summary>
    public Dictionary<string, uint?> Actions { get; } = new(StringComparer.Ordinal);

    private bool TryGetValue(bool global, int index, out LinkPropertyType type, out uint value)
    {
        type = 0; value = 0; if (index < 0) return false; if (!global) index = Resource.LocalPropertyIndex(index); if (index < 0) return false;
        if ((global ? Resource.File.GlobalProperties?.Global(index) : Resource.Properties[index]) is not { } p) return false; type = p.Type; value = (global ? Globals : Values)[index]; return true;
    }

    private static float ToFloat(LinkPropertyType type, uint value) => type switch { LinkPropertyType.F32 or LinkPropertyType.F32Reference => BitConverter.UInt32BitsToSingle(value), LinkPropertyType.Enum or LinkPropertyType.S32 or LinkPropertyType.BoolReference or LinkPropertyType.S32Reference => (int)value, _ => 0 };

    private static bool Matches(LinkPropertyType type, LinkCompareType compare, uint value, uint than)
    {
        if (type is LinkPropertyType.F32 or LinkPropertyType.F32Reference)
        {
            GameFloat a = BitConverter.UInt32BitsToSingle(value), b = BitConverter.UInt32BitsToSingle(than);
            return compare switch { LinkCompareType.Equal => a == b, LinkCompareType.Greater => a > b, LinkCompareType.GreaterOrEqual => a >= b, LinkCompareType.Less => a < b, LinkCompareType.LessOrEqual => a <= b, LinkCompareType.NotEqual => a != b, _ => false };
        }
        int x = (int)value, y = (int)than; if (type > LinkPropertyType.F32Reference) return false;
        return compare switch { LinkCompareType.Equal => x == y, LinkCompareType.Greater => x > y, LinkCompareType.GreaterOrEqual => x >= y, LinkCompareType.Less => x < y, LinkCompareType.LessOrEqual => x <= y, LinkCompareType.NotEqual => x != y, _ => false };
    }

    /// <summary>
    /// What a container starts now, each with its share of the whole. For <see cref="LinkContainerType.Sequence"/> that is the first one, for <see cref="LinkContainerType.Jump"/> the entry
    /// where it goes on. <see cref="LinkContainerType.RandomNoRepeat"/> remembers what it took. Empty if nothing fits: then nothing is started.
    /// </summary>
    public IReadOnlyList<(LinkEntry Entry, float Share)> Choose(LinkEntry entry, LinkSystem system)
    {
        if (entry.Container is not { } c) return []; LinkEntry? one;
        switch (c.Type)
        {
            case LinkContainerType.Switch: one = Switch(entry.User, c); break;
            case LinkContainerType.Random: one = Random(entry.User, c, system, -1); break;
            case LinkContainerType.RandomNoRepeat:
                if (Resource.File.Kind == LinkKind.Sound)
                {
                    int last = system.LastTaken(entry.NameHash); if (c.First == c.Last) { one = entry.User.EntryAt(c.First); break; }
                    one = Random(entry.User, c, system, c.First + last); if (one != null) system.SetLastTaken(entry.NameHash, one.Index - c.First); break;
                }
                // UserInstance::searchRandomHistory (0x7100f26424) and setRandomHistory (0x7100f265c8)
                int at = Array.FindIndex(_last, l => l.Container == entry.Index); one = Random(entry.User, c, system, c.First == c.Last ? -1 : at >= 0 ? _last[at].Child : 0);
                if (one != null && (at >= 0 || (at = Array.FindIndex(_last, l => l.Container == 0)) >= 0)) _last[at] = (entry.Index, one.Index); break;
            case LinkContainerType.Blend: return c.PropertyFlag != 0 ? Blend(entry.User, c) : [.. c.Children.Select(e => (e, 1f))];
            case LinkContainerType.Grid: one = Grid(entry.User, c, c.Grid!); break;
            case LinkContainerType.Jump: one = !c.IsEndless && (uint)c.First < entry.User.Entries.Count ? entry.User.Entries[c.First] : null; break;
            default: one = c.First <= c.Last ? entry.User.EntryAt(c.First) : null; break;
        }
        return one == null ? [] : [(one, 1f)];
    }

    /// <summary>SwitchContainer::getConditionMatchChildCallTable_ (0x71007c6ae8).</summary>
    private LinkEntry? Switch(LinkUser user, LinkContainer c)
    {
        if (c.IsByAction)
        {
            if (!Actions.TryGetValue(c.PropertyName, out uint? now)) return null; uint action = now ?? 0;
            foreach (var e in c.Children) if (e.Condition is not { } k || (k.CompareType == LinkCompareType.Equal ? action == (uint)k.GlobalValue : k.CompareType == LinkCompareType.NotEqual && action != (uint)k.GlobalValue)) return e;
            return null;
        }
        if (!TryGetValue(c.IsGlobal, c.PropertyIndex, out var type, out uint value)) return null;
        foreach (var e in c.Children) if (e.Condition is not { } k || Matches(type, k.CompareType, value, type != LinkPropertyType.Enum ? k.Value : c.IsGlobal ? (uint)k.GlobalValue : (uint)Resource.SolvedValue(e.Index))) return e;
        return null;
    }

    /// <summary>RandomContainer::start (0x7102298314) and RandomContainer2::start (0x7100f25b5c).</summary>
    private static LinkEntry? Random(LinkUser user, LinkContainer c, LinkSystem system, int without)
    {
        GameFloat sum = 0, at = 0; foreach (var e in c.Children) if (e.Condition is { } k && e.Index != without) sum += k.Weight; if (!(sum > 0)) return null; GameFloat r = sum * system.NextFloat() + 0;
        foreach (var e in c.Children) if (e.Condition is { } k && e.Index != without) { at += k.Weight; if (r < at) return e; }
        return null;
    }

    /// <summary>GridContainer::getConditionMatchChildCallTable_ (0x7100bc4c44).</summary>
    private LinkEntry? Grid(LinkUser user, LinkContainer c, LinkGrid g)
    {
        Span<int> at = stackalloc int[2];
        for (int axis = 0; axis < 2; axis++)
        {
            bool global = g.IsGlobal(axis); if (!TryGetValue(global, g.PropertyIndices[axis], out var type, out uint value) || type != LinkPropertyType.Enum) return null; var v = g.Values(axis); int i = 0, o = axis == 0 ? 0 : g.Values(0).Length;
            while (i < v.Length && (global ? v[i] : (uint)Resource.SolvedValues(g)[o + i]) != value) i++; if (i == v.Length) return null; at[axis] = i;
        }
        int n = g.Entry(at[0], at[1]); return n >= 0 && n < user.Entries.Count && n >= c.First && n <= c.Last ? user.Entries[n] : null;
    }

    /// <summary>BlendContainer2 (0x7100f41188): at most two, whose shares go by how far the value is into where their ranges overlap.</summary>
    private IReadOnlyList<(LinkEntry, float)> Blend(LinkUser user, LinkContainer c)
    {
        if (!TryGetValue(c.IsGlobal, c.PropertyIndex, out var type, out uint value)) return []; bool real = type is LinkPropertyType.F32 or LinkPropertyType.F32Reference; GameFloat v = real ? BitConverter.UInt32BitsToSingle(value) : (int)value; LinkEntry? first = null, second = null;
        foreach (var e in c.Children)
        {
            if (e.Condition is not { } k || !((real || type is LinkPropertyType.S32 or LinkPropertyType.S32Reference) && v >= k.Min && v < k.Max)) continue;
            if (first == null) first = e; else { second = e; break; }
        }
        if (first == null) return []; if (second == null) return [(first, 1)]; var a = first.Condition!; var b = second.Condition!;
        if ((GameFloat)b.Max >= a.Max) { GameFloat t = (v - b.Min) / ((GameFloat)a.Max - b.Min); return [(first, Curve((GameFloat)1 - t, a.MaxCurve)), (second, Curve(t, a.MinCurve))]; }
        else { GameFloat t = (v - a.Min) / ((GameFloat)b.Max - a.Min); return [(first, Curve(t, a.MinCurve)), (second, Curve((GameFloat)1 - t, a.MaxCurve))]; }
        static float Curve(GameFloat x, LinkBlendCurve curve) => curve switch
        {
            LinkBlendCurve.Linear => x, LinkBlendCurve.Square => x * x, LinkBlendCurve.SquareRoot => GameFloat.Sqrt(x), LinkBlendCurve.Sine => SdkMath.Sin(x * 1.5707963705062866f), LinkBlendCurve.Half => x > 0.5f ? 1 : x + x, LinkBlendCurve.One => 1, _ => 0,
        };
    }

    /// <summary>Whether a trigger of a property holds now (PropertyTriggerCtrl::calc 0x7100a3f288). The game looks at it when the value has changed. If a user has the same property twice, only the last one counts.</summary>
    public bool IsTriggered(LinkPropertyTriggers property, LinkPropertyTrigger trigger)
    {
        int i = property.IsGlobal ? Resource.File.GlobalProperties?.IndexOfGlobal(property.Name) ?? -1 : Resource.IndexOf(property.Name); if (i < 0 || trigger.Condition is not { } c || Resource.User.Properties.Last(p => p.IsGlobal == property.IsGlobal && p.Name == property.Name) != property) return false;
        var type = (property.IsGlobal ? Resource.File.GlobalProperties!.Global(i) : Resource.Properties[i])!.Type; uint value = (property.IsGlobal ? Globals : Values)[i];
        return Matches(type, c.CompareType, value, type != LinkPropertyType.Enum ? c.Value : property.IsGlobal ? (uint)c.GlobalValue : (uint)Resource.SolvedValue(trigger));
    }

    /// <summary>The number of a parameter now: ResourceAccessor::getResParamValueFloat_ (0x71007af848), or its default if it is not set.</summary>
    public float GetFloat(LinkParams p, int index, LinkSystem system)
    {
        if (p[index] is not { } v) return p.GetConstantFloat(index)!.Value; var kind = v.Kind; if (kind == LinkValueKind.Direct) return p.GetConstantFloat(index)!.Value;
        if (kind == LinkValueKind.Curve) { var c = p.GetCurve(index)!; return c.UsedFlag >= 0 && TryGetValue(c.IsGlobal, c.IsGlobal ? c.PropertyIndex : Math.Max(c.PropertyIndex, (short)0), out var type, out uint x) ? c.Evaluate(ToFloat(type, x)) : float.PositiveInfinity; }
        if (p.GetRandom(index) is not { } range) return 0; GameFloat min = range.Min, max = range.Max;
        if (kind == LinkValueKind.Random) return min <= max ? min + (max - min) * system.NextFloat() : min;
        GameFloat size = max - min; if (!(size >= 0)) size = -size; float u = system.NextFloat(), power = ((int)kind - 6 & 3) switch { 0 => 2, 1 => 3, 2 => 4, _ => 1.5f };
        if (kind >= LinkValueKind.RandomMax2) return min + size * ((GameFloat)1 - SdkMath.Pow(u, power)); if (kind >= LinkValueKind.RandomMin2) return min + size * SdkMath.Pow(u, power);
        GameFloat r = (GameFloat)u + u + -1, half = size * 0.5f, part = half * SdkMath.Pow(Math.Abs(r), power); return half + min + (r >= 0 ? part : -part);
    }

    /// <summary>
    /// The name of a sound with the value of a property in the place of the brackets: "Foot_[material]" (AssetExecutorSLink::emitSound_ 0x7100ef7638). An effect keeps its name as it is.
    /// The game takes the value for the place in <see cref="LinkProperty.Entries"/>. Names that begin with "@Blank", and empty ones, play nothing.
    /// </summary>
    public string GetAssetName(LinkEntry entry)
    {
        string name = entry.AssetName; if (Resource.File.Kind != LinkKind.Sound || Resource.Bracket(entry.Index) is not { } b) return name; var bytes = Encoding.UTF8.GetBytes(name); uint i = Values[b.Property]; var entries = Resource.Properties[b.Property]!.Entries;
        if (i >= entries.Count) throw new ResourceLoadException($"{entry.Name}: the property has no value {i}");
        var r = new List<byte>(bytes[..b.Start]); r.AddRange(Encoding.UTF8.GetBytes(entries[(int)i].Name)); r.AddRange(bytes.AsSpan(b.After, Math.Min(b.Length, bytes.Length - b.After))); return Encoding.UTF8.GetString(r.ToArray().AsSpan(0, Math.Min(r.Count, 63)));
    }
}
