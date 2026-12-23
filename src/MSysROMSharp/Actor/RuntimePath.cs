using System.Text;

namespace MSysROMSharp.Actor;

/// <summary>
/// <c>engine::util::FormatRuntimePath</c> (0x7100810a6c): turns the path a parameter names (the source file, "Work/….gyml")
/// into the path of the file in the romfs.
/// </summary>
public static class RuntimePath
{
    /// <summary>
    /// <list type="bullet">
    ///   <item>"?…": the rest, unchanged. The romfs stores most paths this way, already converted.</item>
    ///   <item>Otherwise a leading "Work/" or "/Work/" goes, and the extension decides: gyml and phlik get a "b" in front
    ///   (".bgyml"); "….ain" becomes "AI/&lt;file name&gt;.ainb", or "Logic/&lt;file name&gt;.ainb" for a path that starts
    ///   with "Logic" and ends with "logic.root.ain" or "logic.module.ain"; "….as" becomes "AS/&lt;file name&gt;.asb";
    ///   "Banc/Scene/….json" becomes "Banc/….byml"; any other extension gets a "b" at the end.</item>
    ///   <item>A path without an extension stays as it is.</item>
    /// </list>
    /// <paramref name="maxLength"/>: the size of the caller's buffer without the final 0, in bytes. The rest is cut off.
    /// </summary>
    public static string Format(string path, int maxLength = 255) => Cut(Convert(path), maxLength);

    private static string Convert(string path)
    {
        if (path.StartsWith('?')) return path[1..];
        string p = path.StartsWith("/Work/", StringComparison.Ordinal) ? path[6..] : path.StartsWith("Work/", StringComparison.Ordinal) ? path[5..] : path;
        int dot = p.LastIndexOf('.');
        if (dot < 0 || dot == p.Length - 1) return p;
        string stem = p[..dot], ext = p[(dot + 1)..];
        switch (ext)
        {
            case "gyml" or "phlik": return $"{stem}.b{ext}";
            case "ain":
                bool logic = p.StartsWith("Logic", StringComparison.Ordinal) && (p.EndsWith("logic.root.ain", StringComparison.Ordinal) || p.EndsWith("logic.module.ain", StringComparison.Ordinal));
                return $"{(logic ? "Logic" : "AI")}/{FileName(stem)}.ainb";
            case "as": return $"AS/{FileName(stem)}.asb";
            case "json" when p.StartsWith("Banc/Scene/", StringComparison.Ordinal): return $"Banc/{stem[11..]}.byml";
            default: return p + "b";
        }
    }

    /// <summary>
    /// <c>game::resource::FixResourcePath</c> (0x71008104e0), which the game puts in front of <see cref="Format"/>: a path that starts with "Cave/Data/" (or that after "/" or "Work/", not both) is that of a cave,
    /// "Cave/cave017/&lt;the folders that follow&gt;/C.crbin". Everything else goes to <see cref="Format"/>.
    /// </summary>
    public static string Fix(string path, int maxLength = 255)
    {
        string p = path.StartsWith('/') ? path[1..] : path.StartsWith("Work/", StringComparison.Ordinal) ? path[5..] : path;
        if (!p.StartsWith("Cave/Data/", StringComparison.Ordinal)) return Format(path, maxLength);
        p = p[10..]; int end = p.LastIndexOf('/'); return Cut($"Cave/cave017/{(end < 0 ? p : p[..end])}/C.crbin", maxLength);
    }

    /// <summary>The file of a cave, from the path that its actor has (game::cave::CaveModule::createCave, 0x7100fd2bb8, and the loader after it). Empty: it has none.</summary>
    public static string Cave(string path) => Fix(Cut(path, 255).Replace("MinusField_", "MinusField/", StringComparison.Ordinal));

    /// <summary>
    /// The file that a name of the AI system stands for (engine::ai::AIControllerSet::initialize, 0x71007a3dc0): "AI/", the file name
    /// without folders and what follows the last dot, ".ainb". See <see cref="FileSystem.ResourceSystem.GetAIFilePath"/> for what comes after.
    /// </summary>
    public static string AI(string name) => Module(Cut(Stem(Cut(name, 255)) + ".ainb", 255), "");
    /// <summary>The file of a module that an AI file names (with its extension), by its category ("": the default, AI).</summary>
    public static string Module(string name, string category) => Cut($"{Cut(category.Length == 0 ? "AI" : category, 127)}/{name}", 127);

    /// <summary>
    /// phive::FormatResourcePath (0x71007989c0). The name has to start with "Work/", which goes. ".phsh" and ".tmb" become
    /// ".Nin_NX_NVN.bphsh", ".phcl" ".bphcl", ".phhb" ".bphhb". Upper and lower case are the same to it. Null for any other name.
    /// </summary>
    public static string? Physics(string name)
    {
        if (!Starts(name, "work/")) return null;
        string p = Cut(name[5..], 255);
        if (Ends(name, ".phsh")) return Cut(Without(p, 5) + ".Nin_NX_NVN.bphsh", 255);
        if (Ends(name, ".tmb")) return Cut(Without(p, 4) + ".Nin_NX_NVN.bphsh", 255);
        if (Ends(name, ".phcl")) return Cut(Without(p, 5) + ".bphcl", 255);
        if (Ends(name, ".phhb")) return Cut(Without(p, 5) + ".bphhb", 255);
        return null;

        static bool Starts(string s, string with) => s.Length >= with.Length && Same(s.AsSpan(0, with.Length), with);
        static bool Ends(string s, string with) => s.Length >= with.Length && Same(s.AsSpan(s.Length - with.Length), with);
        static bool Same(ReadOnlySpan<char> a, string b) { for (int i = 0; i < b.Length; i++) if ((a[i] is >= 'A' and <= 'Z' ? (char)(a[i] + 32) : a[i]) != b[i]) return false; return true; }
        static string Without(string s, int n) => s.Length > n ? s[..^n] : "";
    }

    /// <summary>
    /// The entry of the save data that a parameter names (0x71007dab98). "Work/…?…": what follows the last "?". Another name that starts with
    /// "Work/": without its first 21 and last 15 bytes, which is nothing for one of 36 or less. Any other name: as it is.
    /// </summary>
    public static string GameData(string name)
    {
        if (!name.StartsWith("Work/", StringComparison.Ordinal)) return name;
        if (name.LastIndexOf('?') is var i and >= 0) return name[(i + 1)..];
        var b = Encoding.UTF8.GetBytes(name);
        return b.Length < 0x25 ? "" : Encoding.UTF8.GetString(b, 0x15, b.Length - 0x24);
    }

    internal static string Stem(string path) { string s = FileName(path); int dot = s.LastIndexOf('.'); return dot < 0 ? s : s[..dot]; }

    internal static string FileName(string s) => s[(s.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>sead::Path::getBaseFileName (0x71007af0b4): the file name up to its first '.'.</summary>
    internal static string BaseName(string path) { string s = FileName(path); int dot = s.IndexOf('.'); return dot < 0 ? s : s[..dot]; }

    /// <summary>What a string buffer of the game keeps of a longer string.</summary>
    internal static string Cut(string s, int maxLength) =>
        s.Length * 3 <= maxLength || Encoding.UTF8.GetByteCount(s) <= maxLength ? s : Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(s).AsSpan(0, maxLength));
}
