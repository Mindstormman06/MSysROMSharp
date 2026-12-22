using System.Globalization;
using System.Text;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;

namespace MSysROMSharp.Param;

// The objects pp::GeneralFormatMgr builds from a document, one class per pp::Composite kind. A member
// the file does not set still exists as a default object, because path searches go through it.
//   Load     loadBgyml: takes what the class declares, and remembers which members were set
//   Resolve  resolveParent: links each object to the one it inherits from. Nothing is copied.
//   Find     findComposite: the search behind both "$parent" sub-paths and inheritance by position
//   Merge    what the getters return, as a tree: only what files set, or with the defaults for the rest
internal abstract class ParamComposite
{
    public abstract void Load(ByamlIter node, ParamLoader loader, string where);
    public virtual void Resolve(ParamStruct? context, string path, ParamLoader loader) { }
    public abstract ByamlNode Merge(bool defaults);

    /// <summary>pp::Composite::findComposite (0x710268bfc4): only the end of a path. Containers of structs override it.</summary>
    public virtual bool Find(string path, ref ParamSearch search)
    {
        if (path.Length != 0) return false;
        search.Found = this;
        return true;
    }

    /// <summary>
    /// pp::ParentResolver::findComposite (0x7100ca768c): the same path in the context's parent, then in
    /// that one's parent, and so on. The first one whose file sets the member counts.
    /// </summary>
    protected static ParamSearch? FindInParents(ParamStruct? context, string path)
    {
        for (var p = context?.Parent; p != null; p = p.Parent)
        {
            var search = new ParamSearch { IsSet = true };
            if (p.Find(path, ref search) && search.IsSet) return search;
        }
        return null;
    }

    /// <summary>A path as the exe builds it, in a 0x100-byte buffer: what does not fit is cut off.</summary>
    protected static string Cut(string path)
    {
        if (path.Length <= 255 / 3 || Encoding.UTF8.GetByteCount(path) <= 255) return path;
        var bytes = Encoding.UTF8.GetBytes(path);
        int n = 255;
        while ((bytes[n] & 0xC0) == 0x80) n--;
        return Encoding.UTF8.GetString(bytes, 0, n);
    }

    protected static bool IsKeyed(ByamlIter node) => ByamlNodeTypeInfo.IsKeyedDictionary(node.Type);

    /// <summary>A map's entries as its loadBgyml walks them (tryGetIterAndKeyByIndex, with its quirk for 0xC4).</summary>
    protected static IEnumerable<(string Key, ByamlIter Value)> Entries(ByamlIter node)
    {
        for (int i = 0; i < node.Size; i++)
            if (node.TryGetDictItemAndKeyByIndex(i, out var d, out var k)) yield return (k, new ByamlIter(node.Document!, d));
    }
}

internal struct ParamSearch
{
    /// <summary>The last struct the search entered, also when it left it again.</summary>
    public ParamStruct? Last;
    /// <summary>Where the path ends.</summary>
    public ParamComposite? Found;
    /// <summary>False when the path ends on a struct's member that its file does not set.</summary>
    public bool IsSet;
}

/// <summary>What loading and resolving one document needs.</summary>
internal sealed class ParamLoader(ParamSchema schema, Func<string, ParamStruct?> findParent, List<string> warnings)
{
    /// <summary>pp::ParentResolver::loadParent: the struct a "$parent" value names.</summary>
    public ParamStruct? FindParent(string value) => findParent(value);
    public void Warn(string where, string message) => warnings.Add(where.Length == 0 ? message : $"{where}: {message}");

    /// <summary>The class of a struct: its "$type" if that is a registered class derived from <paramref name="declared"/>, else <paramref name="declared"/>.</summary>
    public ParamType TypeOf(ByamlIter node, ParamType declared, string where)
    {
        if (!node.TryGetStringByKey("$type", out var name) || name == declared.Name) return declared;
        if (schema.Find(name) is { } t && t.IsDerivedFrom(declared)) return t;
        Warn(where, $"$type '{name}' is not a class derived from {declared.Name}");
        return declared;
    }
}

/// <summary>pp::TypedParam.</summary>
internal sealed class ParamStruct(ParamType type, ParamType declared) : ParamComposite
{
    public ParamType Type => type;
    /// <summary>The struct this one inherits from.</summary>
    public ParamStruct? Parent { get; private set; }

    private string _parentValue = "";
    private string _where = "";
    private readonly ByamlNode?[] _values = new ByamlNode?[type.Values.Count];
    private readonly ParamComposite?[] _composites = new ParamComposite?[type.Composites.Count];
    private readonly bool[] _isSet = new bool[type.Composites.Count];

    /// <summary>A composite member, set or not.</summary>
    internal ParamComposite Composite(int i) => _composites[i] ??= Create(type.Composites[i], null);
    internal bool IsSet(int i) => _isSet[i];
    internal bool IsValue(string name) => type.Find(name) is { Kind: ParamMemberKind.Value };
    /// <summary>The number the game has for the value of an enum member.</summary>
    internal int EnumValue(string name)
    {
        var e = type.Find(name)!.ValueType!.Enum!; var v = Read(name).Value;
        for (int i = 0; i < e.Names.Count; i++) if (v is string s && e.Names[i] == s) return e.Values[i];
        return v is null or string ? e.Refused : Convert.ToInt32(v, CultureInfo.InvariantCulture);
    }
    /// <summary>The empty one that a member's getter returns if no file sets it.</summary>
    internal ParamComposite? Default(string name) => type.TryGetIndex(name, out int i) && type.Find(name)!.Kind != ParamMemberKind.Value ? Composite(i) : null;

    private static ParamComposite Create(ParamMember m, ParamType? structType) => m.Kind switch
    {
        ParamMemberKind.Struct => new ParamStruct(structType ?? m.ElementType!, m.ElementType!),
        ParamMemberKind.List => new ParamList(m),
        ParamMemberKind.Map => new ParamMap(m),
        ParamMemberKind.EnumMap => new ParamEnumMap(m),
        ParamMemberKind.ValueList => new ParamValueList(m),
        ParamMemberKind.ValueMap => new ParamValueMap(m),
        _ => new ParamValueEnumMap(m),
    };

    // 0x710229f330. A node that is no dictionary leaves every member unset.
    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        _where = where;
        if (!IsKeyed(node)) { loader.Warn(where, "not a dictionary"); return; }
        node.TryGetStringByKey(GeneralFormatDocument.ParentKey, out _parentValue);
        int known = 0;
        for (int i = 0; i < _values.Length; i++)
        {
            var m = type.Values[i];
            if (!node.TryGetIterByKey(m.Name, out var v)) continue;
            known++;
            if (m.ValueType!.Accepts(v)) _values[i] = ByamlNode.FromIter(v);
            else loader.Warn(Join(where, m.Name), "the game refuses this value and acts as if it were not there");
        }
        for (int i = 0; i < _composites.Length; i++)
        {
            var m = type.Composites[i];
            if (!node.TryGetIterByKey(m.Name, out var v)) continue;
            known++;
            string at = Join(where, m.Name);
            _isSet[i] = true;
            (_composites[i] = Create(m, m.Kind == ParamMemberKind.Struct ? loader.TypeOf(v, m.ElementType!, at) : null)).Load(v, loader, at);
        }
        if (known == node.Size) return;
        foreach (var (k, _) in node.Pairs())
            if (k is not (GeneralFormatDocument.ParentKey or "$type") && type.Find(k) == null) loader.Warn(Join(where, k), $"{type.Name} has no such member");
    }

    private static string Join(string where, string name) => where.Length == 0 ? name : $"{where}.{name}";

    // 0x7100894860, and the visitor for its members FUN_710229fecc: only members the file sets.
    public override void Resolve(ParamStruct? context, string path, ParamLoader loader)
    {
        Parent = null;
        if (_parentValue.Length != 0)
        {
            Parent = loader.FindParent(_parentValue);
            context = this; // members inherit from this struct's parent, also when it was not found
            path = "";
        }
        else Parent = FindInParents(context, path)?.Last;

        if (Parent != null && !type.IsDerivedFrom(Parent.Type)) // verifyParent
        {
            loader.Warn(_where, $"parent dropped: {type.Name} does not derive from {Parent.Type.Name}");
            Parent = null;
        }
        for (int i = 0; i < _composites.Length; i++)
            if (_isSet[i]) _composites[i]!.Resolve(context, path.Length == 0 ? type.Composites[i].Name : Cut($"{path}.{type.Composites[i].Name}"), loader);
    }

    // 0x710124e1c4, FUN_71022a032c
    public override bool Find(string path, ref ParamSearch search)
    {
        search.Last = this;
        if (path.Length == 0) { search.Found = this; return true; }
        for (int i = 0; i < _composites.Length; i++)
        {
            if (!GeneralFormatDocument.CompareKeys(path, type.Composites[i].Name, out var rest)) continue;
            if (!Composite(i).Find(rest, ref search)) continue;
            if (rest.Length == 0 && !_isSet[i]) search.IsSet = false;
            return true;
        }
        return false;
    }

    /// <summary>The value the member's getter returns: this struct's, else its parent's, and so on. Null: the class's default.</summary>
    public ByamlNode? GetValue(string name)
    {
        for (var s = this; s != null; s = s.Parent)
            if (s.Type.Find(name) is { Kind: ParamMemberKind.Value } && s.Type.TryGetIndex(name, out int i) && s._values[i] is { } v) return v;
        return null;
    }

    /// <summary><see cref="GetValue"/> with the default filled in.</summary>
    public ByamlNode Read(string name) => GetValue(name) ?? type.Find(name)!.Default!;

    /// <summary>The same for a struct or container.</summary>
    public ParamComposite? GetComposite(string name)
    {
        for (var s = this; s != null; s = s.Parent)
            if (s.Type.Find(name) is { } m && m.Kind != ParamMemberKind.Value && s.Type.TryGetIndex(name, out int i) && s._isSet[i]) return s._composites[i];
        return null;
    }

    public override ByamlNode Merge(bool defaults)
    {
        var set = new List<(string Key, ByamlNode Node)>();
        if (type != declared) set.Add(("$type", new ByamlNode(ByamlNodeType.String, type.Name)));
        foreach (var m in type.Values) if ((GetValue(m.Name) ?? (defaults ? m.Default : null)) is { } v) set.Add((m.Name, v.Clone()));
        for (int i = 0; i < _composites.Length; i++)
            if ((GetComposite(type.Composites[i].Name) ?? (defaults ? Composite(i) : null)) is { } c) set.Add((type.Composites[i].Name, c.Merge(defaults)));
        return Dictionary(set);
    }

    /// <summary>A dictionary with its keys in the order a BYML file has them.</summary>
    internal static ByamlNode Dictionary(List<(string Key, ByamlNode Node)> pairs)
    {
        pairs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        var n = ByamlNode.Dictionary();
        foreach (var (k, v) in pairs) n.AsDictionary[k] = v;
        return n;
    }
}

/// <summary>pp::TypedParamBuffer. No list of the game has an inheriting mode, so a list that is set replaces the parent's.</summary>
internal sealed class ParamList(ParamMember m) : ParamComposite
{
    public readonly List<ParamStruct> Elements = Enumerable.Range(0, m.FixedCount).Select(_ => new ParamStruct(m.ElementType!, m.ElementType!)).ToList();

    // 0x71008ec380. A dictionary gives as many default elements as it has entries.
    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        if (!node.IsArray) loader.Warn(where, "not an array");
        int size = m.FixedCount > 0 ? m.FixedCount : node.Size;
        Elements.Clear();
        for (int i = 0; i < size; i++)
        {
            string at = $"{where}[{i}]";
            var e = node.IsArray ? node.GetIterByIndex(i) : default;
            var s = new ParamStruct(loader.TypeOf(e, m.ElementType!, at), m.ElementType!);
            if (e.IsValid) s.Load(e, loader, at);
            Elements.Add(s);
        }
    }

    // 0x71022a08d4: an element has a parent only if it names one itself.
    public override void Resolve(ParamStruct? context, string path, ParamLoader loader)
    {
        foreach (var e in Elements) e.Resolve(null, "", loader);
    }

    // 0x710124e09c: elements by index, written with "%d".
    public override bool Find(string path, ref ParamSearch search)
    {
        if (path.Length == 0) return base.Find(path, ref search);
        for (int i = 0; i < Elements.Count; i++)
            if (GeneralFormatDocument.CompareKeys(path, i.ToString(CultureInfo.InvariantCulture), out var rest) && Elements[i].Find(rest, ref search)) return true;
        return false;
    }

    public override ByamlNode Merge(bool defaults) => new(ByamlNodeType.Array, Elements.Select(e => e.Merge(defaults)).ToList());
}

/// <summary>pp::TypedParamMap. Entries are kept in the order of their key's hash, like the exe's tree.</summary>
internal sealed class ParamMap(ParamMember m) : ParamComposite
{
    public readonly SortedList<ulong, (string Key, ParamStruct Value)> Items = new();
    public ParamMap? Parent { get; private set; }

    // 0x7100a0f5ec
    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        if (!IsKeyed(node)) { loader.Warn(where, "not a dictionary"); return; }
        foreach (var (k, v) in Entries(node))
        {
            string at = $"{where}{{{k}}}";
            var s = new ParamStruct(loader.TypeOf(v, m.ElementType!, at), m.ElementType!);
            s.Load(v, loader, at);
            Items[Murmur64.Hash(k)] = (k, s);
        }
    }

    // 0x71022a17d8
    public override void Resolve(ParamStruct? context, string path, ParamLoader loader)
    {
        foreach (var (k, s) in Items.Values)
            if (m.Mode == 0) s.Resolve(null, "", loader); else s.Resolve(context, Cut($"{path}{{{k}}}"), loader);
        Parent = m.Mode == 0 ? null : FindInParents(context, path)?.Found as ParamMap;
    }

    // 0x7100a0ef8c
    public override bool Find(string path, ref ParamSearch search)
    {
        if (path.Length == 0) return base.Find(path, ref search);
        foreach (var (k, s) in Items.Values)
            if (GeneralFormatDocument.CompareKeys(path, k, out var rest) && s.Find(rest, ref search)) return true;
        return false;
    }

    /// <summary>Own entries, and the parent's for the keys this map lacks (at, 0x71006d5c30).</summary>
    public SortedList<ulong, (string Key, ParamStruct Value)> All()
    {
        var all = new SortedList<ulong, (string, ParamStruct)>();
        for (var p = this; p != null; p = p.Parent)
            foreach (var (h, e) in p.Items) all.TryAdd(h, e);
        return all;
    }

    public override ByamlNode Merge(bool defaults) => ParamStruct.Dictionary(All().Values.Select(e => (e.Key, e.Value.Merge(defaults))).ToList());
}

/// <summary>pp::TypedParamEnumMap.</summary>
internal sealed class ParamEnumMap(ParamMember m) : ParamComposite
{
    private readonly ParamStruct?[] _elements = new ParamStruct?[m.Keys!.Names.Count];
    private readonly bool[] _isSet = new bool[m.Keys!.Names.Count];
    public ParamEnumMap? Parent { get; private set; }
    public int Count => _elements.Length;

    private ParamStruct Element(int i) => _elements[i] ??= new ParamStruct(m.ElementType!, m.ElementType!);

    // 0x71022a0fc0
    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        if (!IsKeyed(node)) { loader.Warn(where, "not a dictionary"); return; }
        for (int i = 0; i < Count; i++)
        {
            if (!node.TryGetIterByKey(m.Keys!.Names[i], out var v)) continue;
            string at = $"{where}{{{m.Keys.Names[i]}}}";
            _isSet[i] = true;
            (_elements[i] = new ParamStruct(loader.TypeOf(v, m.ElementType!, at), m.ElementType!)).Load(v, loader, at);
        }
        foreach (var (k, _) in node.Pairs()) if (!m.Keys!.Contains(k)) loader.Warn($"{where}{{{k}}}", "not a key of this map");
    }

    // 0x7101278a38: every element, whether the file sets it or not.
    public override void Resolve(ParamStruct? context, string path, ParamLoader loader)
    {
        for (int i = 0; i < Count; i++)
            if (m.Mode == 0) Element(i).Resolve(null, "", loader); else Element(i).Resolve(context, Cut($"{path}{{{m.Keys!.Names[i]}}}"), loader);
        Parent = m.Mode == 0 ? null : FindInParents(context, path)?.Found as ParamEnumMap;
    }

    // 0x71022a1314: whether the element is set does not matter here.
    public override bool Find(string path, ref ParamSearch search)
    {
        if (path.Length == 0) return base.Find(path, ref search);
        for (int i = 0; i < Count; i++)
            if (GeneralFormatDocument.CompareKeys(path, m.Keys!.Names[i], out var rest) && Element(i).Find(rest, ref search)) return true;
        return false;
    }

    /// <summary>The element a reader gets: from the nearest map that sets it, else the default one of the last map.</summary>
    public ParamStruct Get(int i)
    {
        var p = this;
        while (!p._isSet[i] && p.Parent != null) p = p.Parent;
        return p.Element(i);
    }

    public override ByamlNode Merge(bool defaults) => ParamStruct.Dictionary(Enumerable.Range(0, Count).Select(i => (m.Keys!.Names[i], Get(i).Merge(defaults))).ToList());
}

/// <summary>pp::PropBuffer. A null value stands for one the file lacks or the game refuses.</summary>
internal sealed class ParamValueList(ParamMember m) : ParamComposite
{
    public readonly List<ByamlNode?> Values = Enumerable.Repeat<ByamlNode?>(null, m.FixedCount).ToList();
    public ParamValueList? Parent { get; private set; }
    public ParamValueType ValueType => m.ValueType!;
    public bool IsFixed => m.FixedCount > 0;

    // 0x710229dce0. A dictionary counts as the array of its values.
    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        if (!node.IsContainerNode) loader.Warn(where, "not an array");
        int size = m.FixedCount > 0 ? m.FixedCount : node.Size;
        Values.Clear();
        for (int i = 0; i < size; i++)
        {
            bool ok = node.TryGetIterByIndex(i, out var v) && m.ValueType!.Accepts(v);
            if (v.IsValid && !ok) loader.Warn($"{where}[{i}]", IsFixed ? "the game refuses this value and uses the default" : $"the game refuses this value and reads it as {ValueType.RefusedText}");
            Values.Add(ok ? ByamlNode.FromIter(v) : null);
        }
    }

    // 0x710229e120
    public override void Resolve(ParamStruct? context, string path, ParamLoader loader) =>
        Parent = m.Mode == 0 ? null : FindInParents(context, path)?.Found as ParamValueList;

    /// <summary>With mode 1 the parent's values come first (getCount 0x71009fb520, getValue 0x71009fb56c).</summary>
    public IEnumerable<ByamlNode?> All() => Parent == null ? Values : Parent.All().Concat(Values);

    /// <summary>What a null value reads as: the default, or without one what a refused value leaves.</summary>
    public ByamlNode Missing => m.Default?.Clone() ?? ValueType.RefusedNode();

    public override ByamlNode Merge(bool defaults) => new(ByamlNodeType.Array, All().Select(v => v?.Clone() ?? (defaults ? Missing : ByamlNode.Null())).ToList());
}

/// <summary>pp::PropMap.</summary>
internal sealed class ParamValueMap(ParamMember m) : ParamComposite
{
    public readonly SortedList<ulong, (string Key, ByamlNode? Value)> Items = new();
    public ParamValueMap? Parent { get; private set; }
    public ParamValueType ValueType => m.ValueType!;

    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        if (!IsKeyed(node)) { loader.Warn(where, "not a dictionary"); return; }
        foreach (var (k, v) in Entries(node))
        {
            bool ok = m.ValueType!.Accepts(v);
            if (!ok) loader.Warn($"{where}{{{k}}}", $"the game refuses this value and reads it as {ValueType.RefusedText}");
            Items[Murmur64.Hash(k)] = (k, ok ? ByamlNode.FromIter(v) : null);
        }
    }

    public override void Resolve(ParamStruct? context, string path, ParamLoader loader) =>
        Parent = m.Mode == 0 ? null : FindInParents(context, path)?.Found as ParamValueMap;

    public SortedList<ulong, (string Key, ByamlNode? Value)> All()
    {
        var all = new SortedList<ulong, (string, ByamlNode?)>();
        for (var p = this; p != null; p = p.Parent)
            foreach (var (h, e) in p.Items) all.TryAdd(h, e);
        return all;
    }

    public override ByamlNode Merge(bool defaults) => ParamStruct.Dictionary(All().Values.Select(e => (e.Key, e.Value?.Clone() ?? (defaults ? ValueType.RefusedNode() : ByamlNode.Null()))).ToList());
}

/// <summary>pp::PropEnumMap. An entry the file has but the game refuses is still set: it does not come from the parent.</summary>
internal sealed class ParamValueEnumMap(ParamMember m) : ParamComposite
{
    private readonly ByamlNode?[] _values = new ByamlNode?[m.Keys!.Names.Count];
    private readonly bool[] _isSet = new bool[m.Keys!.Names.Count];
    public ParamValueEnumMap? Parent { get; private set; }
    public int Count => _values.Length;
    public ParamValueType ValueType => m.ValueType!;

    public override void Load(ByamlIter node, ParamLoader loader, string where)
    {
        if (!IsKeyed(node)) { loader.Warn(where, "not a dictionary"); return; }
        for (int i = 0; i < Count; i++)
        {
            if (!node.TryGetIterByKey(m.Keys!.Names[i], out var v)) continue;
            _isSet[i] = true;
            if (m.ValueType!.Accepts(v)) _values[i] = ByamlNode.FromIter(v);
            else loader.Warn($"{where}{{{m.Keys.Names[i]}}}", "the game refuses this value and uses a default");
        }
        foreach (var (k, _) in node.Pairs()) if (!m.Keys!.Contains(k)) loader.Warn($"{where}{{{k}}}", "not a key of this map");
    }

    public override void Resolve(ParamStruct? context, string path, ParamLoader loader) =>
        Parent = m.Mode == 0 ? null : FindInParents(context, path)?.Found as ParamValueEnumMap;

    private ParamValueEnumMap Source(int i)
    {
        var p = this;
        while (!p._isSet[i] && p.Parent != null) p = p.Parent;
        return p;
    }

    public ByamlNode? Get(int i) => Source(i)._values[i];
    /// <summary>Whether a file has the entry, refused or not.</summary>
    public bool IsEntrySet(int i) => Source(i)._isSet[i];

    public ByamlNode Default => m.Default!;

    public override ByamlNode Merge(bool defaults) => ParamStruct.Dictionary(Enumerable.Range(0, Count).Select(i => (m.Keys!.Names[i], Get(i)?.Clone() ?? (defaults ? Default.Clone() : ByamlNode.Null()))).ToList());
}
