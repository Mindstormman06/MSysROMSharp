namespace MSysROMSharp.Param;

/// <summary>A parsed <c>$parent</c> reference.</summary>
/// <param name="ResourcePath">Resource path of the parent document (".bgyml").</param>
/// <param name="SubPath">Text after the first '?', a sub-path into the parent (null if absent).</param>
public readonly record struct ParentReference(string ResourcePath, string? SubPath);

/// <summary>
/// Path rules of the general-format (pp / bgyml) loader.
///
/// <c>engine::resource::GeneralFormatLoadUnit::prepareImpl_</c> (0x710249c074): strip one leading
/// '/' or '?', or a leading "Work/", then replace the last extension with "bgyml". The name must
/// have a second '.' before it ("Name.type__Name.gyml"); otherwise the engine loads nothing.
///
/// <c>pp::ParentResolver::loadParent</c> (0x7100894e98): split at the first '?', keep at most 255 characters
/// of the file part, resolve a leading '.' relative to the child document's directory (". " is skipped,
/// ".." pops a directory), otherwise apply the same prefix strip.
/// </summary>
public static class GeneralFormatPath
{
    public const int MaxParentPathLength = 255;

    /// <summary>Strips the leading "Work/", '/' or '?' the way the engine does (at most one).</summary>
    public static string StripPrefix(string path)
    {
        if (path.StartsWith("Work/", StringComparison.Ordinal)) return path[5..];
        if (path.Length > 0 && (path[0] == '/' || path[0] == '?')) return path[1..];
        return path;
    }

    /// <summary>
    /// "Work/Scene/FormalScene.engine__scene__SceneParam.gyml" →
    /// "Scene/FormalScene.engine__scene__SceneParam.bgyml". Returns null when the engine would refuse
    /// it (no extension, or no second '.' in front of the extension).
    /// </summary>
    public static string? ToResourcePath(string workPath)
    {
        string p = StripPrefix(workPath);
        int lastDot = p.LastIndexOf('.');
        if (lastDot <= 0) return null;
        int typeDot = p.LastIndexOf('.', lastDot - 1);
        if (typeDot < 0) return null;
        return p[..(lastDot + 1)] + "bgyml";
    }

    /// <summary>
    /// The "type" part of a general-format name, e.g. "engine__scene__SceneParam" (pp class name with
    /// "::" written as "__"). Null when the name has no type component.
    /// </summary>
    public static string? GetTypeName(string path)
    {
        int lastDot = path.LastIndexOf('.');
        if (lastDot <= 0) return null;
        int typeDot = path.LastIndexOf('.', lastDot - 1);
        if (typeDot < 0) return null;
        return path[(typeDot + 1)..lastDot];
    }

    /// <summary>
    /// Resolves a <c>$parent</c> value. <paramref name="childResourcePath"/> is the resource path of the
    /// document that holds the reference (used for '.'-relative parents).
    /// </summary>
    public static ParentReference? ResolveParent(string parentValue, string childResourcePath)
    {
        if (string.IsNullOrEmpty(parentValue)) return null;
        string v = parentValue;
        string? sub = null;
        int q = v.IndexOf('?');
        if (q >= 0)
        {
            sub = v[(q + 1)..];
            v = v[..q];
        }
        if (v.Length > MaxParentPathLength) v = v[..MaxParentPathLength];

        string path;
        if (v.StartsWith('.'))
        {
            int slash = childResourcePath.LastIndexOf('/');
            var dir = slash < 0 ? new List<string>() : childResourcePath[..slash].Split('/').ToList();
            foreach (var tok in v.Split('/'))
            {
                if (tok.Length == 0 || tok == ".") continue;
                if (tok == "..") { if (dir.Count > 0) dir.RemoveAt(dir.Count - 1); continue; }
                dir.Add(tok);
            }
            path = string.Join('/', dir);
        }
        else
        {
            path = StripPrefix(v);
        }

        string? res = ToResourcePath(path);
        return res == null ? null : new ParentReference(res, string.IsNullOrEmpty(sub) ? null : sub);
    }
}
