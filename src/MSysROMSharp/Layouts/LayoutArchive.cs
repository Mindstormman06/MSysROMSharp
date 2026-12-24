using MSysROMSharp.Archive;
using MSysROMSharp.Shaders;
using MSysROMSharp.Textures;

namespace MSysROMSharp.Layouts;

/// <summary>
/// "UI/LayoutArchive/….blarc": menus with their animations, textures and shaders (eui::ArcResource). The names in it are "blyt/….bflyt", "anim/….bflan", "timg/__Combined.bntx" for all
/// textures and "bgsh/…" for the shaders. The game takes "bgsh/__ArchiveShader.bnsh"; the texts in the same folder ("….glsl") are what some of them were made from.
/// </summary>
public sealed class LayoutArchive(SarcArchive archive)
{
    private readonly Dictionary<string, LayoutFile?> _layouts = []; private readonly Dictionary<string, LayoutAnimationFile?> _animations = [];
    private TextureArchive? _textures; private readonly object _lock = new();
    public SarcArchive Archive { get; } = archive;
    /// <summary>Files that stand in for those of the archive (for the checks).</summary>
    internal IReadOnlyDictionary<string, byte[]>? Changed { get; init; }
    private bool TryGet(string path, out ReadOnlyMemory<byte> file) { if (Changed != null && Changed.TryGetValue(path, out var b)) { file = b; return true; } return Archive.TryGetFile(path, out file); }
    /// <summary>The names of all layouts and animations, if the archive has names.</summary>
    public IEnumerable<string> LayoutNames => Names("blyt/", ".bflyt"); public IEnumerable<string> AnimationNames => Names("anim/", ".bflan");
    /// <summary>All textures. Null if there are none.</summary>
    public TextureArchive? Textures { get { lock (_lock) return _textures ??= Archive.TryGetFile("timg/__Combined.bntx", out var file) ? new(file) : null; } internal init => _textures = value; }
    /// <summary>The shaders of the menus and the table that finds them (eui::MultiArcResourceAccessor::LoadArchiveShader 0x7100f3abb4). Null: the archive does not have both files.</summary>
    public (ShaderFile Programs, ShaderVariationTable Table)? Shaders
    {
        get { lock (_lock) return _shaders ??= Archive.TryGetFile("bgsh/__ArchiveShader.bnsh", out var file) && Archive.TryGetFile("bgsh/__ArchiveShader.bushvt", out var table) ? (new(file), new(table)) : null; }
    }
    private (ShaderFile, ShaderVariationTable)? _shaders;
    public LayoutFile? FindLayout(string name) { lock (_lock) return _layouts.TryGetValue(name, out var l) ? l : _layouts[name] = TryGet($"blyt/{name}.bflyt", out var file) ? new(file) : null; }
    /// <param name="name">"[layout]_[name]"</param>
    public LayoutAnimationFile? FindAnimation(string name) { lock (_lock) return _animations.TryGetValue(name, out var a) ? a : _animations[name] = TryGet($"anim/{name}.bflan", out var file) ? new(file) : null; }
    private IEnumerable<string> Names(string head, string tail) => Archive.Entries.Where(e => e.Name is { } n && n.StartsWith(head) && n.EndsWith(tail)).Select(e => e.Name![head.Length..^tail.Length]);
}
