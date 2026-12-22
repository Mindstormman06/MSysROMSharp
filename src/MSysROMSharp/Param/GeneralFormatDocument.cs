using System.Text;
using MSysROMSharp.Byml;

namespace MSysROMSharp.Param;

/// <summary>
/// A general-format (.bgyml) parameter document with its <c>$parent</c> references resolved.
///
/// Engine flow: pp::GeneralFormatMgr::loadDocumentImpl_ (0x71008942d8) creates the class named in the
/// file name and fills it (loadBgyml), then pp::TypedParam::resolveParent (0x7100894860) links it to
/// its parents. The class decides everything about a member: which values it takes, and how a list or
/// map inherits. <see cref="ParamSchema"/> has those definitions, read out of the exe. The rules:
/// <list type="bullet">
///   <item>Any struct (the root, a member, an array element, a map entry) can name its own
///   "$parent" document, relative to the document it is in. "*" means no parent; an empty string
///   counts as not there.</item>
///   <item>A struct without one inherits from the struct at the same path in the parents of the
///   nearest enclosing struct that has one: the first of them whose file sets it.</item>
///   <item>Array elements and the entries of a mode-0 map inherit only through their own
///   "$parent".</item>
///   <item>The child's class must be the parent's or derive from it, otherwise the parent is
///   dropped.</item>
///   <item>A value the file does not set, or sets to something its type does not take, comes from the
///   parent, else from the class's default. A list or map the file sets replaces the parent's,
///   except for the modes in <see cref="ParamMember.Mode"/>.</item>
///   <item>Keys the class does not declare are ignored.</item>
///   <item>If the parent's file does not exist, the struct has no parent and the game goes on. A file whose class does
///   not exist crashes it (ResourceGeneralFormat::initialize_, 0x7100ab2bd4), and here throws.</item>
/// </list>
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
    /// <summary>The class of the document, named in its file name.</summary>
    public ParamType Type { get; }
    /// <summary>Raw root <c>$parent</c> string, if present.</summary>
    public string? ParentValue { get; }
    public ParentReference? Parent { get; }
    /// <summary>The document the root's "$parent" names. Null if it names none, or one that does not exist (then <see cref="Parent"/> is not null).</summary>
    public GeneralFormatDocument? ParentDocument { get; private set; }
    /// <summary>Documents loaded for "$parent" values below the root, by resource path.</summary>
    public IReadOnlyDictionary<string, GeneralFormatDocument> NestedParents => _nested;
    /// <summary>
    /// The parameters as the game reads them, with every "$parent" resolved. Keys are sorted, and no
    /// "$parent" is left. A struct has a "$type" only when its class is not the one its member
    /// declares. Members that no file in the chain sets are left out: the game uses the class's
    /// default for them, see <see cref="MergedWithDefaults"/>. In a list or map of values, and in a map with fixed keys, such an entry is a
    /// Null node (an empty dictionary for a struct).
    /// A value refused in a list or map of any length is Null too, but has no default: the game reads
    /// 0 or an empty string there, for an enum <see cref="ParamEnum.Refused"/>.
    /// </summary>
    public ByamlNode Merged => _merged ??= Root.Merge(defaults: false);
    /// <summary>
    /// <see cref="Merged"/> with everything the game reads: every member of every class, with its built-in default
    /// where no file sets it, and no Null nodes. An enum value without a name (a refused entry can leave -1) is an
    /// Int node.
    /// </summary>
    public ByamlNode MergedWithDefaults => _full ??= Root.Merge(defaults: true);
    /// <summary>What the game ignores in this file: undeclared keys, values of the wrong type, parents it drops.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Type component of the file name (e.g. "game__actor__ActorParam").</summary>
    public string? TypeName => GeneralFormatPath.GetTypeName(ResourcePath);

    internal ParamStruct Root { get; }

    private ByamlNode? _merged, _full;
    private readonly List<string> _warnings = new();
    private readonly Dictionary<string, GeneralFormatDocument> _nested = new(StringComparer.Ordinal);
    private readonly Func<string, GeneralFormatDocument?> _loadDocument;

    // loadDocument loads another general-format document by resource path; null if it does not exist.
    internal GeneralFormatDocument(string resourcePath, ByamlDocument raw, Func<string, GeneralFormatDocument?> loadDocument)
    {
        ResourcePath = resourcePath;
        Raw = raw;
        Type = TypeName is { } n && ParamSchema.Default.Find(n) is { } t ? t
            : throw new ResourceLoadException($"'{resourcePath}': the game has no parameter class '{TypeName}'");
        _loadDocument = loadDocument;
        Own = raw.ToNode();
        ParentValue = ReadParentValue(raw);
        Parent = ParentValue != null ? GeneralFormatPath.ResolveParent(ParentValue, resourcePath) : null;

        Root = new ParamStruct(Type, Type);
        var loader = new ParamLoader(ParamSchema.Default, FindParent, _warnings);
        Root.Load(raw.Root, loader, "");
        if (Parent is { } p) ParentDocument = loadDocument(p.ResourcePath);
        Root.Resolve(null, "", loader);
    }

    // pp::ParentResolver::initParent (0x7100894b38), loadParent (0x7100894e98)
    private ParamStruct? FindParent(string value)
    {
        if (value == "*" || GeneralFormatPath.ResolveParent(value, ResourcePath) is not { } r) return null;
        GeneralFormatDocument? doc = ParentDocument;
        if (Parent?.ResourcePath != r.ResourcePath && !_nested.TryGetValue(r.ResourcePath, out doc) && (doc = _loadDocument(r.ResourcePath)) != null) _nested[r.ResourcePath] = doc;
        if (doc == null)
        {
            _warnings.Add($"$parent '{value}': '{r.ResourcePath}' does not exist, so the game uses no parent");
            return null;
        }

        var found = SelectSubPath(doc, r.SubPath ?? "");
        if (found == null) _warnings.Add($"$parent '{value}': '{doc.ResourcePath}' has no struct at that path, so the game uses no parent");
        return found;
    }

    /// <summary>
    /// The struct a '?' sub-path names in <paramref name="target"/>. loadParent searches only the
    /// target document itself, not its parents, and refuses a path that ends on a list or map. It does
    /// not ask whether the file sets the struct: an unset one is found with its defaults.
    /// </summary>
    internal static ParamStruct? SelectSubPath(GeneralFormatDocument target, string subPath)
    {
        var search = new ParamSearch();
        return target.Root.Find(subPath, ref search) ? search.Found as ParamStruct : null;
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
    /// <paramref name="path"/>, byte by byte. In the path, "%XY" stands for the byte with hex digits X
    /// and Y (pp::PathUtl::ParseDigit, 0x7100a0f4e0: 0-9, a-f, A-F; any other digit reads as 0). After
    /// the key the path must end or continue with one of '[', ']', '{', '}', '.'. All consecutive
    /// separators are skipped and the rest is returned in <paramref name="rest"/>.
    /// </summary>
    public static bool CompareKeys(string path, string key, out string rest)
    {
        if (Ascii.IsValid(path) && Ascii.IsValid(key)) return Compare(path, key, out rest);
        // One char per UTF-8 byte.
        bool ok = Compare(Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(path)), Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(key)), out rest);
        rest = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(rest));
        return ok;

        static bool Compare(string path, string key, out string rest)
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
        }

        static bool IsSeparator(char c) => c is '[' or ']' or '{' or '}' or '.';
        static int ParseDigit(char c) =>
            c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : 0;
    }

    /// <summary>Every document in the chain, child first.</summary>
    public IEnumerable<GeneralFormatDocument> Chain()
    {
        for (var d = this; d != null; d = d.ParentDocument) yield return d;
    }
}
