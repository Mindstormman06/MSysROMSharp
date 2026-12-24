using MSysROMSharp.Byml;

namespace MSysROMSharp.Effects;

/// <summary>A texture of an effect file: the emitters name it by its id.</summary>
public readonly record struct EffectTexture(ulong? Id, string? Name);

/// <summary>An effect file (Effect/NAME.Nin_NX_NVN.esetb.byml, shaft::effect::EsetbResource): particles and the names of what is not in them.</summary>
public sealed class EffectFile
{
    public EffectFile(ByamlDocument document)
    {
        var root = new ByamlIter(document);
        // EsetbResource::initialize (0x7100eab678)
        if (!root.TryGetDataByKey("PtclBin", out var bin) || !root.TryGetBinary(bin, out var data, out _)) throw new ResourceLoadException("the effect file has no particles (PtclBin)");
        Particles = new(data);
        EmitterSetNames = Names(root, "Esets"); ModelPaths = Names(root, "EffectModels");
        var textures = new List<EffectTexture>();
        if (root.TryGetIterByKey("Textures", out var list)) for (int i = 0; i < list.Size; i++)
        {
            var t = list[i]; ulong? id = null;
            if (t.TryGetDataByKey("guid", out var g)) id = (byte)g.Type switch
            {
                0xd1 when (int)g.Value >= 0 => g.Value, 0xd3 => g.Value,
                0xd4 or 0xd5 when t.TryGetU64(g, out ulong big) => big, _ => null,
            };
            textures.Add(new(id, t.TryGetDataByKey("name", out var n) && t.TryGetString(n, out string name) ? name : null));
        }
        Textures = textures;
    }
    private static IReadOnlyList<string> Names(ByamlIter root, string key)
    {
        var names = new List<string>(); if (!root.TryGetIterByKey(key, out var list)) return names;
        for (int i = 0; i < list.Size; i++) if (list.TryGetDataByIndex(i, out var d) && list.TryGetString(d, out string s)) names.Add(s);
        return names;
    }

    public ParticleFile Particles { get; }
    /// <summary>The names of the effects.</summary>
    public IReadOnlyList<string> EmitterSetNames { get; }
    /// <summary>Models that the effects use in another way than as particles.</summary>
    public IReadOnlyList<string> ModelPaths { get; }
    /// <summary>The game loads all of these with the file, see <see cref="FileSystem.ResourceSystem.LoadTexture"/>.</summary>
    public IReadOnlyList<EffectTexture> Textures { get; }

    /// <summary>The name of a texture (shaft::effect::EsetbResource::getTextureNameByGuid 0x71009d32e0). Null: the file has none with the id.</summary>
    public string? GetTextureName(ulong id)
    {
        if (id != uint.MaxValue && id != ulong.MaxValue) foreach (var t in Textures) if (t.Id == id && t.Name != null) return t.Name;
        return null;
    }
}

/// <summary>The list of all effect files (Effect/EffectFileInfo.Product.110.Nin_NX_NVN.byml; EffectMgr::initialize 0x7100df3b0c, EffectModule::preloadPrepare_ 0x710247a924).</summary>
public sealed class EffectFileList
{
    private readonly ByamlIter _files;
    public EffectFileList(ByamlDocument document)
    {
        var root = new ByamlIter(document); root.TryGetIterByKey("BinaryDict", out _files);
        FileNames = Texts(root, "EsetbList"); ResidentFileNames = Texts(root, "StaticEsetb"); ResidentTextures = Texts(root, "StaticTexture");
    }
    private static IReadOnlyList<string> Texts(ByamlIter root, string key)
    {
        if (!root.TryGetIterByKey(key, out var list)) return [];
        return [.. Enumerable.Range(0, list.Size).Select(i => list.TryGetDataByIndex(i, out var d) && list.TryGetString(d, out string s) ? s : "")];
    }
    /// <summary>The names that the rest of the game knows the files by.</summary>
    public IEnumerable<string> Names { get { for (int i = 0; i < _files.Size; i++) if (_files.TryGetDictItemAndKeyByIndex(i, out _, out string key)) yield return key; } }
    /// <summary>The own names of all files, for <see cref="GetFilePath"/>.</summary>
    public IReadOnlyList<string> FileNames { get; }
    /// <summary>The files that the game loads at boot and keeps, by their own names. The last one has the shaders that others share (<see cref="ParticleShaders.Find"/>).</summary>
    public IReadOnlyList<string> ResidentFileNames { get; }
    public IReadOnlyList<string> ResidentTextures { get; }
    /// <summary>The file for a name: "Effect/NAME.Nin_NX_NVN.esetb.byml", where the name can get a version. Null: there is none.</summary>
    public string? GetPath(string name) => _files.IsValid && _files.TryGetDataByKey(name, out var d) && _files.TryGetString(d, out string s) ? GetFilePath(s) : null;
    /// <summary>The path of a file by its own name, as <see cref="ResidentFileNames"/> has it.</summary>
    public static string GetFilePath(string file) => $"Effect/{file}.Nin_NX_NVN.esetb.byml";
}
