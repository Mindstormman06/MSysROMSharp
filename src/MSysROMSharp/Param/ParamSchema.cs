using System.Globalization;
using System.Reflection;
using MSysROMSharp.Byml;

namespace MSysROMSharp.Param;

/// <summary>What a parameter member is. Everything but <see cref="Value"/> is a pp::Composite in the exe.</summary>
public enum ParamMemberKind
{
    /// <summary>One value (pp::PropAccessor).</summary>
    Value,
    /// <summary>A nested pp::TypedParam.</summary>
    Struct,
    /// <summary>pp::TypedParamBuffer: an array of structs.</summary>
    List,
    /// <summary>pp::TypedParamMap: string key to struct.</summary>
    Map,
    /// <summary>pp::TypedParamEnumMap: one struct per key of a fixed set.</summary>
    EnumMap,
    /// <summary>pp::PropBuffer: an array of values.</summary>
    ValueList,
    /// <summary>pp::PropMap: string key to value.</summary>
    ValueMap,
    /// <summary>pp::PropEnumMap: one value per key of a fixed set.</summary>
    ValueEnumMap,
}

public enum ParamValueKind { Bool, S32, U32, U64, F32, String, Vector2f, Vector3f, Vector2i, Vector3i, Color, Curve, Enum }

/// <summary>An enum of the exe, or the fixed keys of an enum map in their order.</summary>
public sealed class ParamEnum
{
    public IReadOnlyList<string> Names { get; }
    /// <summary>The integer the exe stores for each name.</summary>
    public IReadOnlyList<int> Values { get; }
    /// <summary>What the exe stores for an entry it refuses in a list or map of any length, where there is no default: 0, or -1 for a few enums.</summary>
    public int Refused { get; }
    private readonly HashSet<string> _names;

    internal ParamEnum(string[] names, int[] values, int refused) { Names = names; Values = values; Refused = refused; _names = new(names, StringComparer.Ordinal); }

    public bool Contains(string name) => _names.Contains(name);
}

/// <summary>A value type: which BYML nodes the exe's setValueFromBgyml takes for it.</summary>
public sealed class ParamValueType
{
    public ParamValueKind Kind { get; }
    /// <summary>The names, for <see cref="ParamValueKind.Enum"/>.</summary>
    public ParamEnum? Enum { get; }

    internal ParamValueType(ParamValueKind kind, ParamEnum? e = null) { Kind = kind; Enum = e; }

    /// <summary>What a refused entry of a list or map of any length reads as in the game.</summary>
    internal string RefusedText => Kind == ParamValueKind.String ? "an empty string" : Enum is { Refused: not 0 } ? $"{Enum.Refused}" : "0";

    /// <summary>
    /// A value as a node of the kind files have, from the schema's text: numbers with '/' between the parts of
    /// a vector, colour or curve. An enum's number becomes its name; one without a name stays an Int node.
    /// </summary>
    internal ByamlNode Parse(string text)
    {
        static ByamlNode Float(string s) => new(ByamlNodeType.Float, float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture));
        static ByamlNode Int(string s) => new(ByamlNodeType.Int, int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture));
        ByamlNode Parts(Func<string, ByamlNode> part, params string[] keys)
        {
            var p = text.Split('/');
            if (p.Length != keys.Length) throw new InvalidDataException($"ParamSchema: '{text}' is no {Kind}");
            return ParamStruct.Dictionary(keys.Select((k, i) => (k, part(p[i]))).ToList());
        }
        switch (Kind)
        {
            case ParamValueKind.Bool: return new(ByamlNodeType.Bool, text == "1");
            case ParamValueKind.S32: return Int(text);
            case ParamValueKind.U32: return new(ByamlNodeType.UInt, uint.Parse(text, CultureInfo.InvariantCulture));
            case ParamValueKind.U64: return new(ByamlNodeType.UInt64, ulong.Parse(text, CultureInfo.InvariantCulture));
            case ParamValueKind.F32: return Float(text);
            case ParamValueKind.String: return new(ByamlNodeType.String, text);
            case ParamValueKind.Vector2f: return Parts(Float, "X", "Y");
            case ParamValueKind.Vector3f: return Parts(Float, "X", "Y", "Z");
            case ParamValueKind.Vector2i: return Parts(Int, "X", "Y");
            case ParamValueKind.Vector3i: return Parts(Int, "X", "Y", "Z");
            case ParamValueKind.Color: return Parts(Float, "R", "G", "B", "A");
            case ParamValueKind.Enum:
                var number = Int(text);
                for (int i = 0; i < Enum!.Names.Count; i++) if (Enum.Values[i] == (int)number.Value!) return new(ByamlNodeType.String, Enum.Names[i]);
                return number;
            default:
                var c = text.Split('/');
                return ParamStruct.Dictionary([("Data", new(ByamlNodeType.Array, c.Skip(2).Select(Float).ToList())), ("MaxX", Float(c[1])), ("Type", new(ByamlNodeType.String, c[0]))]);
        }
    }

    /// <summary>What a refused entry of a list or map of any length reads as: zeros, an empty string or <see cref="ParamEnum.Refused"/>.</summary>
    internal ByamlNode RefusedNode() => Parse(Kind switch
    {
        ParamValueKind.String => "",
        ParamValueKind.Enum => Enum!.Refused.ToString(CultureInfo.InvariantCulture),
        ParamValueKind.Vector2f or ParamValueKind.Vector2i => "0/0",
        ParamValueKind.Vector3f or ParamValueKind.Vector3i => "0/0/0",
        ParamValueKind.Color => "0/0/0/0",
        ParamValueKind.Curve => throw new NotSupportedException("no list or map of the game holds curves"),
        _ => "0",
    });

    // sead::hostio::Curve type names (0x7101021e30)
    private static readonly HashSet<string> CurveTypes = new(StringComparer.Ordinal)
        { "Linear", "Hermit", "Step", "Sin", "Cos", "SinPow2", "Linear2D", "Hermit2D", "Step2D", "NonuniformSpline", "Hermit2DSmooth", "Hermit2DSplit" };

    /// <summary>
    /// True if the exe takes the node. There is no conversion between number types,
    /// except that the unsigned types take non-negative signed ones. A vector needs every component;
    /// other keys are ignored. An enum needs one of its names exactly.
    /// </summary>
    public bool Accepts(ByamlIter it) => Kind switch
    {
        ParamValueKind.Bool => it.Type == 0xD0,
        ParamValueKind.S32 => it.Type == 0xD1,
        ParamValueKind.U32 => it.TryGetU32(out _),
        ParamValueKind.U64 => it.TryGetU64(out _),
        ParamValueKind.F32 => it.Type == 0xD2,
        ParamValueKind.String => it.TryGetString(out _),
        ParamValueKind.Vector2f => All(it, 0xD2, "X", "Y"),
        ParamValueKind.Vector3f => All(it, 0xD2, "X", "Y", "Z"),
        ParamValueKind.Vector2i => All(it, 0xD1, "X", "Y"),
        ParamValueKind.Vector3i => All(it, 0xD1, "X", "Y", "Z"),
        ParamValueKind.Color => All(it, 0xD2, "R", "G", "B", "A"),
        ParamValueKind.Enum => it.TryGetString(out var s) && Enum!.Contains(s),
        _ => AcceptsCurve(it),
    };

    private static bool All(ByamlIter it, byte type, params ReadOnlySpan<string> keys)
    {
        foreach (var k in keys) if (!it.TryGetDataByKey(k, out var d) || d.Type != type) return false;
        return true;
    }

    // sead::hostio::Curve::initFromByaml (0x7101021c18). "MaxX" is optional and a bad one is ignored.
    private static bool AcceptsCurve(ByamlIter it)
    {
        if (!it.TryGetStringByKey("Type", out var type) && !it.TryGetStringByKey("type", out type)) return false;
        if (!CurveTypes.Contains(type) || it.Document!.BigEndian) return false;
        return (it.TryGetIterByKey("Data", out var data) || it.TryGetIterByKey("data", out data)) && data.IsArray && data.Elements().All(e => e.Type == 0xD2);
    }
}

public sealed class ParamMember
{
    public required string Name { get; init; }
    public required ParamMemberKind Kind { get; init; }
    /// <summary>
    /// How a container uses the parent's container at the same path once the document sets it. 0: not
    /// at all, the document's replaces the parent's. <see cref="ParamMemberKind.ValueList"/> 1: the
    /// parent's values come first. Maps 2: keys the document lacks come from the parent, and structs
    /// with the same key merge member by member. No other value occurs in the exe.
    /// </summary>
    public int Mode { get; init; }
    /// <summary>Length of a fixed-size array, 0 for any length.</summary>
    public int FixedCount { get; init; }
    /// <summary>Class of a struct member, or the element class of a container of structs.</summary>
    public ParamType? ElementType { get; internal set; }
    /// <summary>Type of a value, or of a value container's elements.</summary>
    public ParamValueType? ValueType { get; init; }
    /// <summary>The keys of an enum map.</summary>
    public ParamEnum? Keys { get; init; }
    /// <summary>
    /// What the game reads when no file sets the member: for a <see cref="ParamMemberKind.Value"/> its value, for a
    /// fixed-size value list or a <see cref="ParamMemberKind.ValueEnumMap"/> the value of each entry. Null for the
    /// rest: an unset struct has its own class's defaults, an unset list or map of any length is empty.
    /// </summary>
    public ByamlNode? Default => DefaultText == null ? null : _default ??= ValueType!.Parse(DefaultText);
    private ByamlNode? _default;

    internal string? DefaultText { get; init; }
    internal string? ElementTypeName { get; init; }

    public override string ToString() => $"{Name} ({Kind})";
}

/// <summary>A pp::TypedParam class.</summary>
public sealed class ParamType
{
    /// <summary>Class name as files write it, "::" as "__".</summary>
    public string Name { get; }
    /// <summary>Members with a single value, in the exe's order.</summary>
    public IReadOnlyList<ParamMember> Values { get; }
    /// <summary>Structs and containers, in the exe's order (path searches go through them in this order).</summary>
    public IReadOnlyList<ParamMember> Composites { get; }

    private readonly HashSet<string> _bases;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    internal ParamType(string name, string[] bases, List<ParamMember> members)
    {
        Name = name;
        _bases = new(bases, StringComparer.Ordinal);
        Values = members.Where(m => m.Kind == ParamMemberKind.Value).ToArray();
        Composites = members.Where(m => m.Kind != ParamMemberKind.Value).ToArray();
        for (int i = 0; i < Values.Count; i++) _index.Add(Values[i].Name, i);
        for (int i = 0; i < Composites.Count; i++) _index.Add(Composites[i].Name, i);
    }

    /// <summary>checkDerivedRuntimeTypeInfo: this class is <paramref name="other"/> or derives from it.</summary>
    public bool IsDerivedFrom(ParamType other) => this == other || _bases.Contains(other.Name);

    /// <summary>The member with this name, or null.</summary>
    public ParamMember? Find(string name) => !_index.TryGetValue(name, out int i) ? null : i < Values.Count && Values[i].Name == name ? Values[i] : Composites[i];

    internal bool TryGetIndex(string name, out int index) => _index.TryGetValue(name, out index);

    public override string ToString() => Name;
}

/// <summary>
/// The game's parameter classes: all 1,751 that TotK 1.2.1 registers in pp::TypedParamFactory. The
/// table (Param/ParamSchema-1.2.1.txt, embedded) is written by tools/ParamSchema/extract.py, which runs
/// the exe's own registration, member visitors, value setters and getters.
/// </summary>
public sealed class ParamSchema
{
    private static readonly Lazy<ParamSchema> _default = new(() =>
    {
        using var s = typeof(ParamSchema).Assembly.GetManifestResourceStream("MSysROMSharp.ParamSchema-1.2.1.txt")!;
        using var r = new StreamReader(s);
        return new ParamSchema(r);
    });

    /// <summary>The TotK 1.2.1 classes.</summary>
    public static ParamSchema Default => _default.Value;

    private readonly Dictionary<string, ParamType> _types = new(StringComparer.Ordinal);

    public IReadOnlyCollection<ParamType> Types => _types.Values;

    /// <summary>pp::CreateTypedParam's lookup: a registered class by name, or null.</summary>
    public ParamType? Find(string className) => _types.GetValueOrDefault(className);

    private ParamSchema(TextReader reader)
    {
        var enums = new List<ParamEnum>();
        var values = new Dictionary<string, ParamValueType>(StringComparer.Ordinal)
        {
            ["bool"] = new(ParamValueKind.Bool), ["s32"] = new(ParamValueKind.S32), ["u32"] = new(ParamValueKind.U32), ["u64"] = new(ParamValueKind.U64),
            ["f32"] = new(ParamValueKind.F32), ["str"] = new(ParamValueKind.String), ["vec2"] = new(ParamValueKind.Vector2f), ["vec3"] = new(ParamValueKind.Vector3f),
            ["ivec2"] = new(ParamValueKind.Vector2i), ["ivec3"] = new(ParamValueKind.Vector3i), ["rgba"] = new(ParamValueKind.Color), ["curve"] = new(ParamValueKind.Curve),
        };
        static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);
        ParamEnum EnumOf(string code) => enums[Int(code[1..])];

        string[]? type = null;
        var members = new List<ParamMember>();
        void Flush()
        {
            if (type != null) _types.Add(type[1], new ParamType(type[1], type[2].Split(',', StringSplitOptions.RemoveEmptyEntries), members));
            members = new();
        }
        while (reader.ReadLine() is { } line)
        {
            if (line[0] == '#') continue;
            var f = line.Split('\t');
            switch (f[0])
            {
                case "E":
                    var pairs = f[2].Split(' ').Select(p => p.Split('=')).ToArray();
                    enums.Add(new ParamEnum(pairs.Select(p => p[0]).ToArray(), pairs.Select(p => Int(p[1])).ToArray(), f.Length > 3 ? Int(f[3]) : 0));
                    values.Add("e" + f[1], new(ParamValueKind.Enum, enums[^1]));
                    break;
                case "T": Flush(); type = f; break;
                case "prop": members.Add(new() { Name = f[1], Kind = ParamMemberKind.Value, ValueType = values[f[2]], DefaultText = f[3] }); break;
                case "struct": members.Add(new() { Name = f[1], Kind = ParamMemberKind.Struct, ElementTypeName = f[2] }); break;
                case "list": members.Add(new() { Name = f[1], Kind = ParamMemberKind.List, Mode = Mode(f, 0), FixedCount = Int(f[3]), ElementTypeName = f[4] }); break;
                case "map": members.Add(new() { Name = f[1], Kind = ParamMemberKind.Map, Mode = Mode(f, 2), ElementTypeName = f[3] }); break;
                case "enummap": members.Add(new() { Name = f[1], Kind = ParamMemberKind.EnumMap, Mode = Mode(f, 2), Keys = EnumOf(f[3]), ElementTypeName = f[4] }); break;
                case "proplist": members.Add(new() { Name = f[1], Kind = ParamMemberKind.ValueList, Mode = Mode(f, 1), FixedCount = Int(f[3]), ValueType = values[f[4]], DefaultText = Int(f[3]) > 0 ? f[5] : null }); break;
                case "propmap": members.Add(new() { Name = f[1], Kind = ParamMemberKind.ValueMap, Mode = Mode(f, 2), ValueType = values[f[3]] }); break;
                case "propenummap": members.Add(new() { Name = f[1], Kind = ParamMemberKind.ValueEnumMap, Mode = Mode(f, 2), Keys = EnumOf(f[3]), ValueType = values[f[4]], DefaultText = f[5] }); break;
                default: throw new InvalidDataException($"ParamSchema: '{line}'");
            }
        }
        Flush();
        foreach (var t in _types.Values)
            foreach (var m in t.Composites)
                if (m.ElementTypeName != null) m.ElementType = _types[m.ElementTypeName];

        // Only the modes the 1.2.1 exe uses are implemented (TypedParam.cs).
        static int Mode(string[] f, int inherit) => Int(f[2]) is var m && (m == 0 || m == inherit) ? m : throw new InvalidDataException($"ParamSchema: mode {m} of a {f[0]}");
    }
}
