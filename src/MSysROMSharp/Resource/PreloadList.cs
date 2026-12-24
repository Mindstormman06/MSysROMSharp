using MSysROMSharp.IO;

namespace MSysROMSharp.Resource;

/// <summary>
/// "Preload/Resources_DeepHole_0.bstar", "Preload/PreActors_HotSpot_12.bstar" ("STAR"): what is loaded ahead of time for a deep hole, a cave without a roof or a busy place
/// (game::resource::PreloadResource::initialize_ 0x710194170c).
/// </summary>
public sealed class PreloadList
{
    public PreloadList(ReadOnlyMemory<byte> data)
    {
        var d = new FileData(data, "preload list"); Version = d.U32(4); int count = d.I32(8); if (count <= 0) throw d.Broken("it is empty");       // the exe refuses that too
        var names = new List<string>(); int at = 0xc;
        while (names.Count < count && at < d.Length) { int n = data.Span[at..].IndexOf((byte)0); if (n < 0) throw d.Broken(); names.Add(d.Text(at)); at += n + 1; }
        Names = names;
    }
    /// <summary>1. The game looks neither at it nor at the letters "STAR" in front of it.</summary>
    public uint Version { get; }
    /// <summary>Paths of files for "Resources_", names of effect files for "EsetbResources_", names of actors for "PreActors_".</summary>
    public IReadOnlyList<string> Names { get; }
}
