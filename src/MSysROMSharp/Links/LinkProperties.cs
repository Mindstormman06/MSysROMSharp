using System.Globalization;
using MSysROMSharp.Actor;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;

namespace MSysROMSharp.Links;

/// <summary>What kind of value a property has. The last three are read from somewhere else in the game, the blackboard of an actor.</summary>
public enum LinkPropertyType { /// <summary>A number that stands for a name.</summary>
    Enum, S32, F32, BoolReference, S32Reference, F32Reference }

/// <summary>A property that links go by: xlink2::PropertyDefinition with its kinds.</summary>
public sealed class LinkProperty
{
    /// <remarks>entries: the names of the values, for <see cref="LinkPropertyType.Enum"/>. The game takes the place of a name in this list for its number in some places: see <see cref="LinkInstance.GetAssetName"/>.</remarks>
    public LinkProperty(string name, LinkPropertyType type, IReadOnlyList<(string Name, int Value)>? entries = null) { Name = RuntimePath.Cut(name, 63); Type = type; Entries = entries ?? []; }

    /// <summary>At most 63 bytes.</summary>
    public string Name { get; }
    public LinkPropertyType Type { get; }
    public IReadOnlyList<(string Name, int Value)> Entries { get; }
    /// <summary>The range of a number, for <see cref="LinkPropertyType.S32"/>.</summary>
    public int IntMin { get; init; }
    /// <inheritdoc cref="IntMin"/>
    public int IntMax { get; init; }
    /// <summary>The range of a number, for <see cref="LinkPropertyType.F32"/>.</summary>
    public float FloatMin { get; init; }
    /// <inheritdoc cref="FloatMin"/>
    public float FloatMax { get; init; }

    /// <summary>The number for a name, or null.</summary>
    public int? FindValue(string name) { foreach (var e in Entries) if (e.Name == name) return e.Value; return null; }
    public override string ToString() => $"{Name} ({Type})";
}

/// <summary>A row of RSDB/XLinkPropertyTable: some properties that belong together (0x710109d048).</summary>
public sealed class LinkPropertyTable
{
    private static readonly Lazy<Dictionary<(uint Table, uint Name), LinkProperty>> BuiltIn = new(LoadBuiltIn);
    public string Path { get; }
    /// <summary>null for one with names that the program should make, but does not know.</summary>
    public IReadOnlyList<LinkProperty?> Properties { get; }

    internal LinkPropertyTable(string path, ByamlIter properties)
    {
        Path = path; if (!properties.IsContainerNode) { Properties = []; return; }
        var l = new List<LinkProperty?>();
        for (int i = 0; i < properties.Size; i++) l.Add(properties.TryGetIterByIndex(i, out var p) ? Make(path, p) : throw new ResourceLoadException($"{path}: a property is not a structure"));
        Properties = l;
    }

    private static LinkProperty? Make(string path, ByamlIter p)
    {
        p.TryGetStringByKey("PropertyName", out string name); if (!p.TryGetStringByKey("PropertyType", out string type)) throw new ResourceLoadException($"{path}: a property without a type"); p.TryGetFloatByKey("Minimum", out float min); p.TryGetFloatByKey("Maximum", out float max);
        if (type == "F32") return new(name, LinkPropertyType.F32) { FloatMin = min, FloatMax = (GameFloat)min == max ? (GameFloat)min + 1 : max };
        if (type is not ("Enum" or "EnumGeyml")) return new(name, LinkPropertyType.S32) { IntMin = (int)min, IntMax = (int)min == (int)max ? unchecked((int)min + 100) : (int)max };
        if (!p.TryGetIterByKey("EnumParam", out var e)) return null; if (e.TryGetBoolByKey("IsCreateEntriesInRuntime", out bool own) && own) return FindBuiltIn(path, name);
        var entries = new List<(string, int)>(); e.TryGetBoolByKey("IsSpecifyEnumValue", out bool numbered);
        if (e.TryGetIterByKey("Entries", out var list) && list.IsContainerNode) for (int i = 0; i < list.Size; i++)
        {
            int value = i; string? entry = null; if (list.TryGetIterByIndex(i, out var x)) { if (x.TryGetStringByKey("EntryName", out var s)) entry = s; if (numbered) value = x.TryGetS32ByKey("EntryValue", out int v) ? v : 0; } else if (numbered) value = 0;
            if (entry == null) throw new ResourceLoadException($"{path}: a value of {name} has no name"); if (!entries.Exists(o => o.Item1 == entry)) entries.Add((entry, value));
        }
        return new(name, LinkPropertyType.Enum, entries);
    }

    /// <summary>
    /// XLinkModule::createEnumEntries (0x710109da98): a property whose names the program has itself. They are registered at 0x71012e0a8c; tools/LinkFiles ran that and what it registers
    /// to get them, so that they are those of version 1.2.1.
    /// </summary>
    public static LinkProperty? FindBuiltIn(string tablePath, string name) => BuiltIn.Value.GetValueOrDefault((Murmur3.Hash(RuntimePath.Cut(RuntimePath.FileName(tablePath), 255)), Murmur3.Hash(name)));

    private static Dictionary<(uint, uint), LinkProperty> LoadBuiltIn()
    {
        using var r = new StreamReader(typeof(LinkPropertyTable).Assembly.GetManifestResourceStream("MSysROMSharp.LinkEnums-1.2.1.txt")!); var l = new Dictionary<(uint, uint), LinkProperty>();
        while (r.ReadLine() is { } line) { var w = line.Split('\t'); l.Add((Hex(w[0]), Hex(w[1])), new(w[2], LinkPropertyType.Enum, [.. w.Skip(3).Select(e => { int i = e.LastIndexOf('='); return (e[..i], int.Parse(e.AsSpan(i + 1), CultureInfo.InvariantCulture)); })])); }
        return l; static uint Hex(string s) => uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }
}

/// <summary>A row of RSDB/XLinkPropertyTableList: the properties of some tables, one after the other (0x710109ca58). An actor names one, and one is for the global properties.</summary>
public sealed class LinkPropertyList
{
    private readonly Dictionary<string, int> _first = new(StringComparer.Ordinal);
    public string Path { get; }
    /// <summary>The tables that there are; the game leaves out others.</summary>
    public IReadOnlyList<LinkPropertyTable> Tables { get; }
    public IReadOnlyList<LinkProperty?> Properties { get; }

    public LinkPropertyList(string path, IEnumerable<LinkPropertyTable> tables)
    {
        Path = path; Tables = [.. tables]; Properties = [.. Tables.SelectMany(t => t.Properties)]; if (Tables.Any(t => t.Properties.Contains(null))) throw new ResourceLoadException($"{path}: a property has names that the program does not know");
        for (int i = 0; i < Properties.Count; i++) _first.TryAdd(Properties[i]!.Name, i);
    }

    /// <summary>The place of a global property, or -1. Of several with the same name only the first counts (System::setupGlobalPropertyDefinitions 0x7100ce61b4).</summary>
    public int IndexOfGlobal(string name) => _first.GetValueOrDefault(name, -1);
    /// <summary>A global property by its place, or null if there is none that counts.</summary>
    public LinkProperty? Global(int index) => (uint)index < Properties.Count && _first[Properties[index]!.Name] == index ? Properties[index] : null;
}

/// <summary>All tables of properties (XLinkModule::prepare_ 0x710109c058).</summary>
public sealed class LinkPropertyTables
{
    public const string GlobalListPath = "Work/XLink/PropertyTableListParam/Global.engine__xlink__PropertyTableListParam.gyml";
    private readonly Dictionary<uint, LinkPropertyTable> _tables = [];
    private readonly Dictionary<uint, LinkPropertyList> _lists = [];
    public IReadOnlyCollection<LinkPropertyTable> Tables => _tables.Values;
    public IReadOnlyCollection<LinkPropertyList> Lists => _lists.Values;
    /// <summary>The properties that are the same for all users.</summary>
    public LinkPropertyList? Global => FindList(GlobalListPath);

    /// <param name="tables">RSDB/XLinkPropertyTable.Product.*.rstbl.byml.</param>
    /// <param name="lists">RSDB/XLinkPropertyTableList.Product.*.rstbl.byml.</param>
    public LinkPropertyTables(ByamlIter tables, ByamlIter lists)
    {
        foreach (var row in tables.Elements()) { string path = RowId(row); row.TryGetIterByKey("Properties", out var p); _tables.TryAdd(Murmur3.Hash(path), new LinkPropertyTable(path, p)); }
        foreach (var row in lists.Elements())
        {
            string path = RowId(row); var l = new List<LinkPropertyTable>(); if (row.TryGetIterByKey("Tables", out var t) && t.IsContainerNode) for (int i = 0; i < t.Size; i++) if (t.TryGetStringByIndex(i, out var s) && FindTable(s) is { } table) l.Add(table);
            _lists.TryAdd(Murmur3.Hash(path), new LinkPropertyList(path, l));
        }
        static string RowId(ByamlIter row) => row.TryGetStringByKey("__RowId", out var s) ? s : throw new ResourceLoadException("a row of the properties of links has no name");
    }

    /// <summary>By the path that the lists have: "Work/XLink/PropertyTableParam/….engine__xlink__PropertyTableParam.gyml".</summary>
    public LinkPropertyTable? FindTable(string path) => _tables.GetValueOrDefault(Murmur3.Hash(path));
    /// <summary>XLinkModule::findPropertyTableList (0x7100f52250): by the path that "PropertyTableListRef" of an actor's XLinkParam has.</summary>
    public LinkPropertyList? FindList(string path) => _lists.GetValueOrDefault(Murmur3.Hash(path));
}
