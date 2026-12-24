using System.Buffers.Binary;
using System.Text;
using MSysROMSharp.Hashing;

namespace MSysROMSharp.Links;

/// <summary>Which of the two kinds of link files. They have the same form, but other parameters.</summary>
public enum LinkKind { /// <summary>"ELink2/….belnk": effects.</summary>
    Effect, /// <summary>"SLink2/….bslnk": sounds.</summary>
    Sound }

/// <summary>Bytes that the game reads without a look at where they end. Here a read behind the end is refused.</summary>
internal sealed class LinkData(ReadOnlyMemory<byte> data)
{
    private readonly Dictionary<long, string> _names = [];
    public long NameTable;
    public int Length => data.Length;
    public ReadOnlySpan<byte> Bytes(long at, int size) => at >= 0 && at + size <= data.Length ? data.Span.Slice((int)at, size) : throw new ResourceLoadException("a link file goes on past its end");
    public byte U8(long at) => Bytes(at, 1)[0];
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(at, 2));
    public short S16(long at) => (short)U16(at);
    public uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(at, 4));
    public int S32(long at) => (int)U32(at);
    public long S64(long at) => BinaryPrimitives.ReadInt64LittleEndian(Bytes(at, 8));
    public float F32(long at) => BinaryPrimitives.ReadSingleLittleEndian(Bytes(at, 4));
    public ReadOnlySpan<byte> TextBytes(long at)
    {
        if (at < 0 || at >= data.Length) throw new ResourceLoadException("a name is outside of a link file"); var s = data.Span[(int)at..]; int n = s.IndexOf((byte)0);
        return n >= 0 ? s[..n] : throw new ResourceLoadException("a link file goes on past its end");
    }
    public string Text(long at) => Encoding.UTF8.GetString(TextBytes(at));
    /// <summary>A name by its place in the table of names.</summary>
    public string Name(long offset) { lock (_names) return _names.TryGetValue(offset, out var s) ? s : _names[offset] = Text(NameTable + offset); }
    /// <summary>A part of the file that a table with this many entries takes up.</summary>
    public long Table(long at, uint count, int size) => at >= 0 && at + (long)count * size <= data.Length ? at + (long)count * size : throw new ResourceLoadException("a table goes on past the end of a link file");
}

/// <summary>
/// All links of effects or of sounds: for every user (an actor, mostly) what it starts for its actions, for the values of its properties, or always
/// (xlink2::ResourceBuffer::load 0x7100f2a9bc, ResourceParamCreator::createParamAndSolveResource 0x710130bf3c). What an effect or a sound itself is stands elsewhere, these
/// files only have its name. <see cref="LinkResource"/> is a user together with the properties that an actor has, and <see cref="LinkInstance"/> answers what the game asks for.
/// </summary>
public sealed class LinkFile
{
    /// <summary>The only versions that the game takes (0x24, 0x21): SystemELink and SystemSLink::getResourceVersion.</summary>
    public const uint EffectVersion = 36, SoundVersion = 33;
    internal readonly LinkData Data;
    internal readonly long AssetParams, TriggerParams, DirectValues, Randoms, Curves, CurvePoints, Conditions, ExRegion;
    internal readonly uint DirectValueCount, RandomCount, CurveCount, CurvePointCount;
    private readonly uint[] _hashes;
    private readonly LinkUser[] _users;
    private readonly Dictionary<long, LinkCondition> _conditions = [];

    public LinkKind Kind { get; }
    public uint Version { get; }
    /// <summary>The size of the file as it stands in it. The game does not look at it.</summary>
    public uint DataSize { get; }
    public LinkParamDefineTable Parameters { get; }
    /// <summary>All users, in the order of their hashes. Their names are not in the file, only the CRC32 of them.</summary>
    public IReadOnlyList<LinkUser> Users => _users;
    /// <summary>The names of all properties of single users that the file asks for, in the order of their bytes.</summary>
    public IReadOnlyList<string> LocalPropertyNames { get; }
    /// <summary>The names of all values of properties of single users that the file asks for.</summary>
    public IReadOnlyList<string> LocalEnumNames { get; }
    /// <summary>The properties that are the same for all users, or null if there are none yet.</summary>
    public LinkPropertyList? GlobalProperties { get; }
    /// <summary>A user without anything, which the game takes for a name that is not in the file (0x7100d783ac).</summary>
    public LinkUser Empty { get; }

    /// <remarks>globalProperties: XLinkModule::initializeGlobalProperties (0x710109c51c) gives them to both systems.</remarks>
    public LinkFile(ReadOnlyMemory<byte> data, LinkKind kind, LinkPropertyList? globalProperties = null)
    {
        var d = Data = new LinkData(data); Kind = kind; if (!d.Bytes(0, 4).SequenceEqual("XLNK"u8)) throw new ResourceLoadException("not a link file"); Version = d.U32(8);
        if (Version != (kind == LinkKind.Effect ? EffectVersion : SoundVersion)) throw new ResourceLoadException($"version {Version} of a link file, the game takes {(kind == LinkKind.Effect ? EffectVersion : SoundVersion)}");
        DataSize = d.U32(4); uint users = d.U32(0x48), assets = d.U32(0x10), overwrites = d.U32(0x14), names = d.U32(0x28), enums = d.U32(0x2c); DirectValueCount = d.U32(0x30); RandomCount = d.U32(0x34); CurveCount = d.U32(0x38); CurvePointCount = d.U32(0x3c);
        d.Table(0x60, users, 12); long offsets = 0x60 + 4L * users + 7 & ~7, define = 0x60 + 12L * users + 7 & ~7; d.NameTable = d.S64(0x58); Conditions = d.S64(0x50); ExRegion = d.S64(0x40);
        Parameters = new(d, define, kind); AssetParams = assets != 0 ? offsets + 8L * users + d.U32(define) : -1; TriggerParams = overwrites != 0 ? d.S64(0x18) : -1;
        long at = d.S64(0x20); long nameTable = at, enumTable = at = d.Table(at, names, 8); DirectValues = at = d.Table(at, enums, 8); Randoms = at = d.Table(at, DirectValueCount, 4); Curves = at = d.Table(at, RandomCount, 8); CurvePoints = at = d.Table(at, CurveCount, 24); d.Table(at, CurvePointCount, 8);
        LocalPropertyNameBytes = [.. Enumerable.Range(0, (int)names).Select(i => d.TextBytes(d.NameTable + d.S64(nameTable + 8L * i)).ToArray())];
        LocalPropertyNames = [.. Enumerable.Range(0, (int)names).Select(i => d.Name(d.S64(nameTable + 8L * i)))]; LocalEnumNames = [.. Enumerable.Range(0, (int)enums).Select(i => d.Name(d.S64(enumTable + 8L * i)))];
        for (long c = Conditions; c < d.NameTable;) { var condition = new LinkCondition(d, c, c - Conditions); _conditions.Add(c - Conditions, condition); c += condition.Size; }
        _hashes = [.. Enumerable.Range(0, (int)users).Select(i => d.U32(0x60 + 4L * i))]; var seen = new Dictionary<long, LinkUser>(); _users = new LinkUser[users];
        for (int i = 0; i < users; i++) { long o = d.S64(offsets + 8L * i); _users[i] = seen.TryGetValue(o, out var u) ? u : seen[o] = new LinkUser(this, _hashes[i], o); }
        Empty = new LinkUser(this); GlobalProperties = globalProperties; if (globalProperties != null) SolveGlobals(globalProperties);
    }

    /// <summary>The CRC32 of the names of <see cref="Users"/>, in the order of the file.</summary>
    public IReadOnlyList<uint> Hashes => _hashes;

    /// <summary>The user with a name, or null: <see cref="Empty"/> stands in for it in the game.</summary>
    public LinkUser? FindUser(string name) => FindUser(Crc32.Compute(name));

    /// <summary>ResourceBuffer::searchResUserHeader (0x7100d1bd84): the user with this CRC32 of its name, or null.</summary>
    public LinkUser? FindUser(uint nameHash)
    {
        if (_hashes.Length == 0) return null; int low = 0, high = _hashes.Length, i = high >> 1;
        while (_hashes[i] != nameHash)
        {
            int before; if (nameHash <= _hashes[i]) { before = high; high = i; } else { before = low; low = i; }
            if (before == i) return null; i = low + high >> 1;
        }
        return _users[i];
    }

    internal readonly byte[][] LocalPropertyNameBytes;
    /// <summary>All conditions, with their places in the table of them.</summary>
    public IEnumerable<KeyValuePair<long, LinkCondition>> AllConditions => _conditions.OrderBy(c => c.Key);
    /// <summary>The text that an entry of a parameter stands for.</summary>
    public string Text(LinkValue value) => Data.Name(value.Index);
    /// <summary>The bits of the number that an entry of a parameter stands for.</summary>
    public uint Direct(LinkValue value) => DirectValue(value.Index);

    internal LinkCondition? Condition(long offset) => (int)offset == -1 ? null : _conditions.TryGetValue(offset, out var c) ? c : throw new ResourceLoadException("a condition is not where one begins");

    /// <summary>ResourceParamCreator::solveAboutGlobalProperty (0x7100ce648c): looks up the global properties and their values by name, once for the whole file.</summary>
    private void SolveGlobals(LinkPropertyList globals)
    {
        foreach (var user in _users.Distinct())
        {
            foreach (var e in user.Entries)
            {
                if (e.Container is not { } c) continue;
                if (c.ChoosesByProperty)
                {
                    if (!c.IsGlobal) continue; if (c.PropertyIndex == -1) { int i = globals.IndexOfGlobal(c.PropertyName); if (i < 0) continue; c.PropertyIndex = (short)i; }
                    if (c.Type == LinkContainerType.Switch && globals.Global(c.PropertyIndex) is { Type: LinkPropertyType.Enum } p) for (int k = c.First; k <= c.Last; k++) Solve(user.EntryAt(k).Condition, p);
                }
                else if (c.Grid is { } g) for (int axis = 0; axis < 2; axis++)
                    if (g.IsGlobal(axis) && g.PropertyIndices[axis] == -1 && globals.IndexOfGlobal(g.PropertyNames[axis]) is var i and >= 0)
                    {
                        g.PropertyIndices[axis] = (short)i; if (globals.Global(i) is not { Type: LinkPropertyType.Enum } p) continue; var v = g.Values(axis); for (int k = 0; k < v.Length; k++) v[k] = (uint)(p.FindValue(Data.Name((int)v[k])) ?? -1);
                    }
            }
            foreach (var t in user.Properties) if (t.IsGlobal && globals.IndexOfGlobal(t.Name) is var i and >= 0 && globals.Global(i) is { Type: LinkPropertyType.Enum } p) foreach (var trigger in t.Triggers) Solve(trigger.Condition, p);
        }
        static void Solve(LinkCondition? c, LinkProperty p) { if (c is { IsSolved: false }) { c.GlobalValue = p.FindValue(c.ValueName ?? throw new ResourceLoadException("a condition of a property with names has no name")) ?? -1; c.IsSolved = true; } }
    }

    internal LinkCurve Curve(uint index)
    {
        if (index >= CurveCount) throw new ResourceLoadException("a curve is not in the table"); long at = Curves + 24L * index; bool global = Data.S16(at + 6) == 1; short property = Data.S16(at + 0x14); string name = Data.Name(Data.S64(at + 8));
        if (Data.S16(at + 6) != 0 && property == -1 && GlobalProperties is { } g) property = (short)g.IndexOfGlobal(name);
        return new(this, Data.U16(at), Data.U16(at + 2), Data.U16(at + 4), global, name, Data.S32(at + 0x10), property);
    }

    internal (float Min, float Max) Random(uint index) => index < RandomCount ? (Data.F32(Randoms + 8L * index), Data.F32(Randoms + 8L * index + 4)) : throw new ResourceLoadException("a random value is not in the table");
    internal uint DirectValue(uint index) => index < DirectValueCount ? Data.U32(DirectValues + 4L * index) : throw new ResourceLoadException("a value is not in the table");
}

/// <summary>The type of a parameter in the table of all of them.</summary>
public enum LinkParamType { Int, Float, Bool, /// <summary>A number of the program's own.</summary>
    Enum, String, /// <summary>The groups of sounds that hold each other back: <see cref="LinkUser.ArrangeGroups"/>.</summary>
    ArrangeGroups }

/// <remarks>Name: as in the file. IntDefault: what counts when an asset does not have the parameter: for numbers without a fraction, and 0 or 1.</remarks>
public sealed record LinkParamDefinition(string Name, LinkParamType Type, uint IntDefault, float FloatDefault, string? StringDefault);

/// <summary>Which parameters there are: ParamDefineTable (0x71022990f4). What the game makes of each of them is up to its effect and sound code.</summary>
public sealed class LinkParamDefineTable
{
    /// <summary>The parameters of a user.</summary>
    public IReadOnlyList<LinkParamDefinition> User { get; }
    /// <summary>The parameters of an asset.</summary>
    public IReadOnlyList<LinkParamDefinition> Asset { get; }
    /// <summary>The parameters that a trigger can put in the place of those of the asset.</summary>
    public IReadOnlyList<LinkParamDefinition> Trigger { get; }
    /// <summary>From here on, the parameters are not xlink2's own, but this game's.</summary>
    public int FirstCustomUser { get; }
    /// <inheritdoc cref="FirstCustomUser"/>
    public int FirstCustomAsset { get; }

    internal LinkParamDefineTable(LinkData d, long at, LinkKind kind)
    {
        uint users = d.U32(at + 4), assets = d.U32(at + 8), custom = d.U32(at + 0xc), triggers = d.U32(at + 0x10); long first = at + 0x1b & ~7, texts = d.Table(first, users, 24); texts = d.Table(texts, assets, 24); texts = d.Table(texts, triggers, 24);
        FirstCustomUser = kind == LinkKind.Effect ? 0 : 8; FirstCustomAsset = (int)(assets - custom); User = List(first, users); Asset = List(first + 24L * users, assets); Trigger = List(first + 24L * (users + assets), triggers);
        LinkParamDefinition[] List(long o, uint n) => [.. Enumerable.Range(0, (int)n).Select(i =>
        {
            long e = o + 24L * i, v = d.S64(e + 16); uint type = d.U32(e + 8);
            return new LinkParamDefinition(d.Text(texts + d.S64(e)), (LinkParamType)type, (uint)v, (float)BitConverter.Int64BitsToDouble(v), type == 4 ? d.Text(texts + v) : null);
        })];
    }

    /// <summary>ParamDefineTable::searchUserParamIdxFromCustomParamName (0x71010f0374) and System::getUserCustomAssetParamIdx (0x710110cd94): only the game's own parameters are found by name. -1 if there is none.</summary>
    public int IndexOfCustomUser(string name) => Find(User, FirstCustomUser, name);
    /// <inheritdoc cref="IndexOfCustomUser"/>
    public int IndexOfCustomAsset(string name) => Find(Asset, FirstCustomAsset, name);
    private static int Find(IReadOnlyList<LinkParamDefinition> l, int i, string name) { for (; i < l.Count; i++) if (l[i].Name == name) return i; return -1; }
}

/// <summary>Where the value of a parameter comes from: the upper 8 bits of its entry.</summary>
public enum LinkValueKind : byte
{
    /// <summary>A number of the table of values.</summary>
    Direct, Name, /// <summary>By the value of a property: <see cref="LinkCurve"/>.</summary>
    Curve, /// <summary>Any number from the smallest to the largest, all alike.</summary>
    Random, ArrangeGroups, /// <summary>As <see cref="Direct"/>, for numbers that are only bits.</summary>
    Bits,
    /// <summary>More often near the middle, by this power of the distance.</summary>
    RandomMiddle2, RandomMiddle3, RandomMiddle4, RandomMiddle1Point5,
    /// <summary>More often near the smallest.</summary>
    RandomMin2, RandomMin3, RandomMin4, RandomMin1Point5,
    /// <summary>More often near the largest.</summary>
    RandomMax2, RandomMax3, RandomMax4, RandomMax1Point5,
}

/// <summary>An entry of a parameter: where its value is.</summary>
public readonly record struct LinkValue(uint Raw)
{
    public LinkValueKind Kind => (LinkValueKind)(Raw >> 24);
    /// <summary>The place in the table that <see cref="Kind"/> stands for.</summary>
    public uint Index => Raw & 0xffffff;
}

/// <summary>
/// The parameters that an asset or a trigger has. The rest have the value of <see cref="LinkParamDefineTable"/> for an asset, and that of the asset for a trigger.
/// </summary>
public sealed class LinkParams
{
    private readonly LinkFile _file; private readonly long _at;
    public ulong Mask { get; }
    /// <summary>Of a trigger: what it does not set is 0.</summary>
    public bool IsOverwrite { get; }
    public IReadOnlyList<LinkParamDefinition> Definitions { get; }

    internal LinkParams(LinkFile file, long at, bool trigger)
    {
        _file = file; IsOverwrite = trigger; Mask = trigger ? file.Data.U32(at) : (ulong)file.Data.S64(at); _at = at + (trigger ? 4 : 8); Definitions = trigger ? file.Parameters.Trigger : file.Parameters.Asset;
    }

    /// <summary>The entry of a parameter, or null if it is not set.</summary>
    public LinkValue? this[int index] => (Mask >> index & 1) == 0 ? null : new LinkValue(_file.Data.U32(_at + 4 * (System.Numerics.BitOperations.PopCount(Mask << 63 - index) - 1)));

    /// <summary>A parameter with a whole number, 0 or 1, or bits. The game reads it without a look at <see cref="LinkValue.Kind"/>.</summary>
    public int GetInt(int index) => this[index] is { } v ? (int)_file.DirectValue(v.Index) : !IsOverwrite && index < Definitions.Count ? (int)Definitions[index].IntDefault : 0;
    public bool GetBool(int index) => GetInt(index) != 0;
    /// <summary>A parameter with a text; "" if there is none.</summary>
    public string GetString(int index) => this[index] is { } v ? _file.Data.Name(v.Index) : !IsOverwrite && index < Definitions.Count ? Definitions[index].StringDefault ?? "" : "";
    /// <summary>A parameter with a number that is always the same, or null if it depends on a property or on chance: <see cref="LinkInstance.GetFloat"/> has them all.</summary>
    public float? GetConstantFloat(int index) => this[index] is not { } v ? !IsOverwrite && index < Definitions.Count ? Definitions[index].FloatDefault : 0 : v.Kind == LinkValueKind.Direct ? BitConverter.UInt32BitsToSingle(_file.DirectValue(v.Index)) : null;
    /// <summary>The curve of a parameter, if it has one.</summary>
    public LinkCurve? GetCurve(int index) => this[index] is { Kind: LinkValueKind.Curve } v ? _file.Curve(v.Index) : null;
    /// <summary>The smallest and the largest number of a parameter that depends on chance.</summary>
    public (float Min, float Max)? GetRandom(int index) => this[index] is { Kind: LinkValueKind.Random or >= LinkValueKind.RandomMiddle2 and <= LinkValueKind.RandomMax1Point5 } v ? _file.Random(v.Index) : null;
}

/// <summary>A number by the value of a property, from point to point.</summary>
public sealed class LinkCurve
{
    private readonly LinkFile _file; private readonly int _first, _count;
    internal LinkCurve(LinkFile file, int first, int count, ushort type, bool global, string name, int used, short property)
    { _file = file; _first = first; _count = count; Type = type; IsGlobal = global; PropertyName = name; UsedFlag = used; PropertyIndex = property; }

    /// <summary>0: straight lines between the points. For any other the game takes the last point; there are none in its files.</summary>
    public ushort Type { get; }
    public bool IsGlobal { get; }
    public string PropertyName { get; }
    /// <summary>Below 0, the curve has no value. 0 in all files of the game.</summary>
    public int UsedFlag { get; }
    /// <summary>The place in <see cref="LinkFile.GlobalProperties"/>, or in <see cref="LinkFile.LocalPropertyNames"/>.</summary>
    public short PropertyIndex { get; }
    public IReadOnlyList<(float X, float Y)> Points => [.. Enumerable.Range(0, _count).Select(Point)];

    private (float X, float Y) Point(int i) => i >= 0 && _first + i < _file.CurvePointCount ? (_file.Data.F32(_file.CurvePoints + 8L * (_first + i)), _file.Data.F32(_file.CurvePoints + 8L * (_first + i) + 4)) : throw new ResourceLoadException("a point of a curve is not in the table");

    /// <summary>
    /// The number for a value of the property (in ResourceAccessor::getResParamValueFloat_ 0x71007af848). Of two points at the same place, the second counts there. Before the first point it is that of
    /// the first, and after the last that of the last.
    /// </summary>
    public float Evaluate(float value)
    {
        if (_file.CurvePointCount == 0) return float.PositiveInfinity; GameFloat v = value;
        if (Type == 0) for (int i = 0; i < _count; i++)
        {
            var p = Point(i); float y;
            if (v == p.X) y = i + 1 < _count && Point(i + 1) is var next && (GameFloat)p.X == next.X ? next.Y : p.Y;
            else if (v < p.X) { y = p.Y; if (i > 0) { var (x0, y0) = Point(i - 1); y = (GameFloat)y0 + (v - x0) * (((GameFloat)y - y0) / ((GameFloat)p.X - x0)); } }
            else continue;
            if (y == float.PositiveInfinity) break; return y;
        }
        return Point(_count - 1).Y;
    }
}
