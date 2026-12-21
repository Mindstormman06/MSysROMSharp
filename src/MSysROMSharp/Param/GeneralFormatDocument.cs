using MSysROMSharp.Byml;

namespace MSysROMSharp.Param;

/// <summary>
/// A general-format (.bgyml) parameter document with its <c>$parent</c> chain resolved.
///
/// Engine flow: pp::GeneralFormatMgr::loadDocumentImpl_ (0x71008942d8) creates the document, then
/// pp::TypedParam::resolveParent loads the parent through pp::ParentResolver::loadParent
/// (0x71008955a0). The child does not copy the parent's values. Each generated getter checks the
/// presence bit of its field on the child, and if it is clear, walks the parent handle
/// (TypedParam +0x10/+0x18) to the nearest document that has the field (e.g.
/// GlobalResidentEvent::getInvStartGameData 0x7100cb29c8, ResidentActorMgrParam::getResidentActors
/// 0x710101516c). So, per schema field:
/// <list type="bullet">
///   <item>scalars, strings and arrays come whole from the nearest document that sets them;</item>
///   <item>nested structs are their own TypedParams, so their fields resolve one by one.</item>
/// </list>
/// <see cref="Merged"/> is that resolution done eagerly over the BYML tree: dictionaries merge per
/// key, recursively, and every other node is taken whole from the child.
/// </summary>
public sealed class GeneralFormatDocument
{
    public const string ParentKey = "$parent";

    /// <summary>Resource path this document was loaded from.</summary>
    public string ResourcePath { get; }
    /// <summary>The file itself, before inheritance.</summary>
    public ByamlDocument Raw { get; }
    /// <summary>Raw <c>$parent</c> string, if present.</summary>
    public string? ParentValue { get; }
    public ParentReference? Parent { get; }
    /// <summary>The resolved parent (already merged with its own parents), or null.</summary>
    public GeneralFormatDocument? ParentDocument { get; }
    /// <summary>Merged view: the parent chain's data with this document's values applied on top.</summary>
    public ByamlNode Merged { get; }

    /// <summary>Type component of the file name (e.g. "game__actor__ActorParam").</summary>
    public string? TypeName => GeneralFormatPath.GetTypeName(ResourcePath);

    internal GeneralFormatDocument(string resourcePath, ByamlDocument raw, GeneralFormatDocument? parentDoc, string? parentValue, ParentReference? parent)
    {
        ResourcePath = resourcePath;
        Raw = raw;
        ParentValue = parentValue;
        Parent = parent;
        ParentDocument = parentDoc;

        var own = raw.ToNode();
        if (own.Value is ByamlDictionary d) d.Remove(ParentKey);

        if (parentDoc == null)
        {
            Merged = own;
        }
        else
        {
            var baseNode = parentDoc.Merged;
            if (parent?.SubPath is { Length: > 0 } sub)
                baseNode = SelectSubPath(baseNode, sub) ?? throw new ResourceLoadException($"$parent sub-path '{sub}' not found in '{parentDoc.ResourcePath}'");
            var merged = baseNode.Clone();
            ApplyOverride(merged, own);
            Merged = merged;
        }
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
    /// The '?' sub-path of a <c>$parent</c> reference. loadParent passes it to the root TypedParam's
    /// visitor (vtable 0x71045d0a38), which tests each child's key with <see cref="CompareKeys"/> and
    /// descends with the rest until it is empty. This follows dictionary keys. Array elements are
    /// matched by the array type's own key function, which has not been decoded yet, so a sub-path
    /// that reaches an array throws instead of guessing.
    /// </summary>
    public static ByamlNode? SelectSubPath(ByamlNode node, string subPath)
    {
        ByamlNode cur = node;
        string path = subPath;
        while (path.Length != 0)
        {
            if (cur.IsArray)
                throw new NotSupportedException($"$parent sub-path '{subPath}' indexes into an array; pp's array element key matching is not implemented");
            if (cur.Value is not ByamlDictionary dict) return null;
            ByamlNode? next = null;
            string rest = "";
            foreach (var (k, v) in dict)
                if (CompareKeys(path, k, out rest)) { next = v; break; }
            if (next == null) return null;
            cur = next;
            path = rest;
        }
        return cur;
    }

    /// <summary>Applies <paramref name="child"/> onto <paramref name="target"/> in place (rules in the class summary).</summary>
    public static void ApplyOverride(ByamlNode target, ByamlNode child)
    {
        if (target.Value is ByamlDictionary td && child.Value is ByamlDictionary cd)
        {
            foreach (var (k, v) in cd)
            {
                if (td.TryGetValue(k, out var existing) && existing.Value is ByamlDictionary && v.Value is ByamlDictionary)
                    ApplyOverride(existing, v);
                else
                    td[k] = v.Clone();
            }
            return;
        }
        target.Type = child.Type;
        target.Value = child.Clone().Value;
    }

    /// <summary>Every document in the chain, child first.</summary>
    public IEnumerable<GeneralFormatDocument> Chain()
    {
        for (var d = this; d != null; d = d.ParentDocument) yield return d;
    }
}
