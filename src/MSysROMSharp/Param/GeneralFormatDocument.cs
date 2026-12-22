using MSysROMSharp.Byml;

namespace MSysROMSharp.Param;

/// <summary>
/// A general-format (.bgyml) parameter document with its <c>$parent</c> references resolved.
///
/// Engine flow: pp::GeneralFormatMgr::loadDocumentImpl_ (0x71008942d8) builds the document's
/// TypedParam tree, then pp::TypedParam::resolveParent (0x7100894860) runs over it. The child does
/// not copy values: each getter checks its field's presence bit and otherwise asks the parent
/// TypedParam (e.g. GlobalResidentEvent::getInvStartGameData 0x7100cb29c8). Rules, all read from the
/// exe:
/// <list type="bullet">
///   <item>Any struct (the root, a nested struct, an array element, a map value) can carry its own
///   string "$parent". If it is non-empty, pp::ParentResolver::initParent (0x7100894b38) loads that
///   document (relative to the document holding the struct) and the struct inherits from it alone.
///   "*" means no parent. An empty string counts as no own parent.</item>
///   <item>A struct without its own "$parent" inherits from the struct at the same path in its
///   enclosing context: pp::ParentResolver::trySetParent (0x71008962e8) searches the context's parent
///   chain with the visitor at vtable 0x71045d0a38, joining keys with "%s.%s" (FUN_710229fecc).
///   The context is the nearest enclosing struct that has its own "$parent".</item>
///   <item>Array elements never inherit by index: pp::TypedParamBuffer::resolveParent (0x71022a0a50)
///   gives each element only its own "$parent", and resolves its children with no context.</item>
/// </list>
/// <see cref="Merged"/> applies these rules eagerly to the BYML tree. Scalars and arrays come whole
/// from the nearest document that sets them, and dictionaries merge per key.
///
/// The rest depends on the schema, which the data does not carry. A TypedParamBuffer only takes its
/// parent's array when its mode (+0x20) is 1. A TypedParamMap (0x71022a17d8) or TypedParamEnumMap
/// (0x7101278a38) takes its parent's map when its mode (+0x28) is non-zero, and merges entries per key
/// only when that mode is 2. Merged acts as if every array has mode 1 and every dictionary is a
/// struct or a mode-2 map. For a field with another mode, the engine inherits less than Merged shows.
/// </summary>
public sealed class GeneralFormatDocument
{
    public const string ParentKey = "$parent";

    /// <summary>Resource path this document was loaded from.</summary>
    public string ResourcePath { get; }
    /// <summary>The file itself, before inheritance.</summary>
    public ByamlDocument Raw { get; }
    /// <summary>The file as a tree, before inheritance ("$parent" keys included).</summary>
    public ByamlNode Own { get; }
    /// <summary>Raw root <c>$parent</c> string, if present.</summary>
    public string? ParentValue { get; }
    public ParentReference? Parent { get; }
    /// <summary>The resolved root parent, or null.</summary>
    public GeneralFormatDocument? ParentDocument { get; }
    /// <summary>Documents loaded for "$parent" values below the root, by resource path.</summary>
    public IReadOnlyDictionary<string, GeneralFormatDocument> NestedParents => _nested;
    /// <summary>Merged view: every "$parent" resolved (rules in the class summary). No "$parent" keys remain.</summary>
    public ByamlNode Merged { get; }

    /// <summary>Type component of the file name (e.g. "game__actor__ActorParam").</summary>
    public string? TypeName => GeneralFormatPath.GetTypeName(ResourcePath);

    private readonly Dictionary<string, GeneralFormatDocument> _nested = new(StringComparer.Ordinal);
    private readonly Func<string, GeneralFormatDocument>? _loadDocument;

    // loadDocument loads another general-format document by resource path, for "$parent" values
    // below the root. Null: nested "$parent" values throw.
    internal GeneralFormatDocument(string resourcePath, ByamlDocument raw, GeneralFormatDocument? parentDoc, string? parentValue, ParentReference? parent,
                                   Func<string, GeneralFormatDocument>? loadDocument)
    {
        ResourcePath = resourcePath;
        Raw = raw;
        ParentValue = parentValue;
        Parent = parent;
        ParentDocument = parentDoc;
        _loadDocument = loadDocument;
        Own = raw.ToNode();

        ByamlNode? rootBase = null;
        if (parentDoc != null)
            rootBase = parent?.SubPath is { Length: > 0 } sub
                ? SelectSubPath(parentDoc, sub) ?? throw new ResourceLoadException($"$parent sub-path '{sub}' not found in '{parentDoc.ResourcePath}'")
                : parentDoc.Merged;
        Merged = Own.Value is ByamlDictionary ? ResolveStruct(Own, rootBase) : Own.Clone();
    }

    // A struct (dictionary): its own "$parent" (below the root) replaces the context; then each key
    // resolves against the base's value at the same key.
    private ByamlNode ResolveStruct(ByamlNode own, ByamlNode? context, bool nested = false)
    {
        var d = own.AsDictionary;
        ByamlNode? baseNode = context;
        if (nested && TryGetOwnParent(own, out var pv))
            baseNode = LoadNestedBase(pv);

        var result = baseNode?.Value is ByamlDictionary bd ? new ByamlNode(own.Type, bd.Clone()) : new ByamlNode(own.Type, new ByamlDictionary());
        var rd = result.AsDictionary;
        foreach (var (k, v) in d)
        {
            if (k == ParentKey && own.Type == ByamlNodeType.Dictionary && v.Type == ByamlNodeType.String) continue; // the struct's parent field, not data
            rd[k] = Resolve(v, baseNode?[k]);
        }
        return result;
    }

    private ByamlNode Resolve(ByamlNode own, ByamlNode? context) => own.Value switch
    {
        ByamlDictionary => ResolveStruct(own, context?.IsDictionary == true ? context : null, nested: true),
        // TypedParamBuffer::resolveParent: elements get no context, only their own "$parent".
        List<ByamlNode> a => new ByamlNode(own.Type, a.Select(e => e.Value is ByamlDictionary ? ResolveStruct(e, null, nested: true) : e.Clone()).ToList()),
        _ => own.Clone(),
    };

    /// <summary>
    /// A struct's own "$parent", as pp::TypedParam::loadBgyml reads it: a 0xA0 string under the key
    /// "$parent" of a 0xC1/0xC4 dictionary. Empty strings count as absent (resolveParent tests the
    /// first character).
    /// </summary>
    private static bool TryGetOwnParent(ByamlNode dict, out string value)
    {
        value = "";
        if (dict.Type != ByamlNodeType.Dictionary) return false;
        if (dict[ParentKey] is not { Type: ByamlNodeType.String, Value: string s } || s.Length == 0) return false;
        value = s;
        return true;
    }

    private ByamlNode? LoadNestedBase(string parentValue)
    {
        // initParent: "*" returns at once, so the struct has no parent and no context.
        if (parentValue == "*") return null;
        var r = GeneralFormatPath.ResolveParent(parentValue, ResourcePath);
        if (r is not { } pr) return null;
        if (_loadDocument == null) throw new ResourceLoadException($"'{ResourcePath}' has a nested $parent '{parentValue}' but no document loader");
        if (!_nested.TryGetValue(pr.ResourcePath, out var doc))
            _nested[pr.ResourcePath] = doc = _loadDocument(pr.ResourcePath);
        if (pr.SubPath is not { Length: > 0 } sub) return doc.Merged;
        return SelectSubPath(doc, sub) ?? throw new ResourceLoadException($"$parent sub-path '{sub}' not found in '{doc.ResourcePath}' (referenced from '{ResourcePath}')");
    }

    /// <summary>
    /// The <c>$parent</c> string as pp::TypedParam::loadBgyml reads it: a 0xA0 string under the key
    /// "$parent" of a 0xC1/0xC4 root dictionary.
    /// </summary>
    public static string? ReadParentValue(ByamlDocument doc)
    {
        var root = doc.Root;
        if (root.Type is not (0xC1 or 0xC4)) return null;
        return root.TryGetStringByKey(ParentKey, out var s) && s.Length > 0 ? s : null;
    }

    /// <summary>
    /// <c>pp::PathUtl::CompareKeys</c> (0x7100a0f0bc): matches <paramref name="key"/> at the start of
    /// <paramref name="path"/>. In the path, "%XY" stands for the byte with hex digits X and Y
    /// (pp::PathUtl::ParseDigit, 0x7100a0f4e0: 0-9, a-f, A-F; any other digit reads as 0). After the
    /// key the path must end or continue with one of '[', ']', '{', '}', '.'. All consecutive
    /// separators are skipped and the rest is returned in <paramref name="rest"/>.
    /// </summary>
    public static bool CompareKeys(string path, string key, out string rest)
    {
        rest = "";
        int p = 0;
        for (int k = 0; k < key.Length; k++)
        {
            if (p >= path.Length) return false;
            char c = path[p];
            if (c == '%')
            {
                if (p + 2 >= path.Length) return false;
                c = (char)((ParseDigit(path[p + 1]) << 4) + ParseDigit(path[p + 2]) & 0xFF);
                p += 3;
            }
            else p++;
            if (c != key[k]) return false;
        }
        if (p >= path.Length) return true;
        if (!IsSeparator(path[p])) return false;
        while (p < path.Length && IsSeparator(path[p])) p++;
        rest = path[p..];
        return true;

        static bool IsSeparator(char c) => c is '[' or ']' or '{' or '}' or '.';
        static int ParseDigit(char c) =>
            c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : 0;
    }

    /// <summary>
    /// The struct a '?' sub-path names inside <paramref name="target"/>, or null if the engine would
    /// not find one. pp::ParentResolver::loadParent (0x7100894e98) runs the visitor at vtable
    /// 0x71045d0a38 over the target document's root TypedParam and accepts only a struct.
    /// <list type="bullet">
    ///   <item>Struct members and map entries are matched with <see cref="CompareKeys"/>
    ///   (FUN_71022a032c, pp::TypedParamMap::findComposite 0x7100a0ef8c).</item>
    ///   <item>Array elements are matched by their index written with "%d" (0x71036db76d), so
    ///   "List[2].X" reaches element 2 (pp::TypedParamBuffer::findComposite 0x710124e09c). The target
    ///   document's buffer holds only the elements of its own file, so an array that the target only
    ///   inherits has no elements here.</item>
    ///   <item>When a key matches but the rest of the path fails beneath it, the search goes on with
    ///   the next key or index.</item>
    ///   <item>Scalars never match. A path that ends on an array or a map is refused: loadParent
    ///   accepts the result only when it is the struct the search ended in.</item>
    /// </list>
    /// Two limits come from the missing schema. The engine visits struct members in schema order and
    /// this method in BYML key order; that only matters if two keys both match, which needs a key
    /// containing one of "[]{}.". The engine also finds a struct member that no file in the chain
    /// sets, while this method only sees keys that are present.
    /// </summary>
    public static ByamlNode? SelectSubPath(GeneralFormatDocument target, string subPath) =>
        string.IsNullOrEmpty(subPath) ? target.Merged : SelectSubPath(target.Merged, target.Own, subPath);

    /// <summary>
    /// <see cref="SelectSubPath(GeneralFormatDocument, string)"/> over a merged tree and its own
    /// (pre-inheritance) counterpart. <paramref name="own"/> decides which arrays have elements.
    /// </summary>
    public static ByamlNode? SelectSubPath(ByamlNode merged, ByamlNode? own, string path)
    {
        if (path.Length == 0) return merged.Value is ByamlDictionary ? merged : null;
        switch (merged.Value)
        {
            case ByamlDictionary dict:
                foreach (var (k, v) in dict)
                {
                    if (k == ParentKey) continue;
                    if (!CompareKeys(path, k, out var rest)) continue;
                    var hit = SelectSubPath(v, own?[k], rest);
                    if (hit != null) return hit;
                }
                return null;
            case List<ByamlNode> list:
                if (own?.Value is not List<ByamlNode> ownList) return null;
                for (int i = 0; i < ownList.Count && i < list.Count; i++)
                {
                    if (!CompareKeys(path, i.ToString(System.Globalization.CultureInfo.InvariantCulture), out var rest)) continue;
                    var hit = SelectSubPath(list[i], ownList[i], rest);
                    if (hit != null) return hit;
                }
                return null;
            default:
                return null;
        }
    }

    /// <summary>Every document in the chain, child first.</summary>
    public IEnumerable<GeneralFormatDocument> Chain()
    {
        for (var d = this; d != null; d = d.ParentDocument) yield return d;
    }
}
