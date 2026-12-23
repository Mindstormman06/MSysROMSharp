using System.Text;
using MSysROMSharp.Actor;

namespace MSysROMSharp.Banc;

/// <summary>How the game gets from the name of a map to its files.</summary>
public static class BancPath
{
    /// <summary>
    /// engine::banc::BancLoadModule::LoadBancEntityAsync (0x7100b229d0): "Work/Banc/Scene/….json" is "Banc/….byml". Any other path stands for
    /// its file name alone, without the last 5 bytes: "Banc/&lt;name&gt;.byml".
    /// </summary>
    public static string ToResource(string path)
    {
        if (path.StartsWith("Work/Banc/Scene/", StringComparison.Ordinal) && path.EndsWith(".json", StringComparison.Ordinal)) return RuntimePath.Cut(RuntimePath.Format(path), 255);
        var name = Encoding.UTF8.GetBytes(RuntimePath.FileName(path)).AsSpan(); if (name.Length > 127) name = name[..127];
        return $"Banc/{Encoding.UTF8.GetString(name[..Math.Max(name.Length - 5, 0)])}.byml";
    }

    /// <summary>0x7100b1e808: puts "_Static", "_Dynamic" in front of the first '.' of the file name.</summary>
    public static string WithSuffix(string path, string suffix)
    {
        int dot = path.IndexOf('.', path.LastIndexOf('/') + 1);
        return RuntimePath.Cut(dot < 0 ? path : path[..dot] + suffix + path[dot..], 255);
    }

    public static string Static(string path) => WithSuffix(path, "_Static");
    public static string Dynamic(string path) => WithSuffix(path, "_Dynamic");
}
