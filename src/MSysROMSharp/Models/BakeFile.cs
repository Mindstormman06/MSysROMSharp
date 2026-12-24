using System.Numerics;
using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.Hashing;
using MSysROMSharp.Textures;

namespace MSysROMSharp.Models;

/// <summary>Where the baked light of a material is.</summary>
/// <param name="Name">The name of the material.</param>
/// <param name="OriginalIndex">Its number in the model.</param>
/// <param name="TextureIndex">Which of the textures has it.</param>
/// <param name="Scale">The second set of texture coordinates is multiplied with this,</param>
/// <param name="Offset">and then this is added.</param>
public sealed record BakeMaterial(string Name, int OriginalIndex, int TextureIndex, Vector2 Scale, Vector2 Offset);

/// <summary>The baked light of a model, or of one model of an actor in a scene.</summary>
/// <param name="Guid">
/// In a scene the instance hash of the actor in decimal, "_", and the number of the model in its model file. In "Bake/Model" the name of the model.
/// </param>
/// <param name="ModelName">The name of the model.</param>
/// <param name="OriginalMaterialCount">How many materials the model has.</param>
/// <param name="FirstMaterial">How many materials the models in front of it have: where it begins in the table for the shaders.</param>
/// <param name="Materials">Those with baked light.</param>
public sealed record BakeModel(string Guid, string ModelName, int OriginalMaterialCount, int FirstMaterial, IReadOnlyList<BakeMaterial> Materials)
{
    /// <summary>
    /// What the shaders get, one for each material of the model: X and Y the scale, Z and W the offset. Materials without baked light have (1, 1, 0, 0) (0x71010c15ec).
    /// Null if the materials are not in the order of the model; the game doesn't take the file then.
    /// </summary>
    public IReadOnlyList<Vector4>? GetTexcoordTable()
    {
        if (OriginalMaterialCount > 0 && Materials.Count == 0) return null; var table = new List<Vector4>(); int used = 0;
        for (int i = 0; i < OriginalMaterialCount; i++) table.Add(used < Materials.Count && Materials[used] is var m && i == m.OriginalIndex ? Next(m) : new(1, 1, 0, 0));
        return used == Materials.Count ? table : null;
        Vector4 Next(BakeMaterial m) { used++; return new(m.Scale, m.Offset.X, m.Offset.Y); }
    }
}

/// <summary>One set of baked light.</summary>
public sealed class BakeElement
{
    private readonly Dictionary<ulong, int> _byGuid = [];

    // 0x71010c16b8
    internal BakeElement(ByamlIter it, string name)
    {
        ResourceLoadException Broken(string why) => new($"{name}: {why}");
        if (!it.TryGetS32ByKey("DataType", out int type) || type is < 0 or > 4) throw Broken("DataType"); DataType = type; if (type == 0) return;
        if (!it.TryGetS32ByKey("BindingSpace", out int space) || space is < 0 or > 7) throw Broken("BindingSpace"); BindingSpace = space;
        if (!it.TryGetIterByKey("TextureNames", out var names)) throw Broken("TextureNames");
        if (names.IsContainerNode && names.Size != 0)
        {
            if (names.Size > 2) throw Broken("more than two textures"); var l = new List<string>(); for (int i = 0; i < names.Size; i++) l.Add(names.TryGetStringByIndex(i, out var s) ? s : throw Broken("TextureNames")); TextureNames = l;
        }
        if (!it.TryGetIterByKey("ModelElements", out var models)) throw Broken("ModelElements"); if (!models.IsContainerNode || models.Size == 0) return; if (models.Size > 0xffffe) throw Broken("too many models");
        var all = new BakeModel[models.Size]; int first = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (!models.TryGetIterByIndex(i, out var m) || !m.TryGetStringByKey("ModelName", out var model) || !m.TryGetStringByKey("Guid", out var guid) || !m.TryGetS32ByKey("OriginalMaterialCount", out int count) || !m.TryGetIterByKey("MaterialElements", out var list)) throw Broken($"model {i}");
            var materials = new BakeMaterial[list.IsContainerNode ? list.Size : 0];
            for (int j = 0; j < materials.Length; j++)
            {
                if (!list.TryGetIterByIndex(j, out var e) || !e.TryGetStringByKey("MaterialName", out var material) || !e.TryGetS32ByKey("TextureIndex", out int texture) || !Pair(e, "TexcoordScale", out var scale) || !Pair(e, "TexcoordOffset", out var offset) || !e.TryGetS32ByKey("OriginalMaterialIndex", out int original)) throw Broken($"material {j} of model {i}");
                materials[j] = new(material, original, texture, scale, offset);
            }
            all[i] = new(guid, model, count, first, materials); first = unchecked(first + count); if (Murmur64.Hash(guid, 0) is not 0 and var key) _byGuid.TryAdd(key, i);
        }
        if (first > 0xffffe) throw Broken("too many materials"); Models = all; OriginalMaterialCount = first;
        static bool Pair(ByamlIter e, string key, out Vector2 v) { v = default; return e.TryGetIterByKey(key, out var p) && p.IsContainerNode && p.Size == 2 && p.TryGetFloatByKey("X", out v.X) && p.TryGetFloatByKey("Y", out v.Y) && !(v.X < 0) && !(v.Y < 0); }
    }
    /// <summary>1 in all files. 0 to 4 are possible; with 0 there is nothing else.</summary>
    public int DataType { get; }
    /// <summary>0 in all files, and up to 7.</summary>
    public int BindingSpace { get; }
    /// <summary>Up to two. With <see cref="BakeFile.HasExternalTextures"/> each is the name of a file, "TexToGo/NAME.txtg".</summary>
    public IReadOnlyList<string> TextureNames { get; } = [];
    public IReadOnlyList<BakeModel> Models { get; } = [];
    /// <summary>The materials of all models together: the length of the table for the shaders.</summary>
    public int OriginalMaterialCount { get; }

    /// <summary>The first model with this <see cref="BakeModel.Guid"/>, or null.</summary>
    public BakeModel? Find(string guid) => _byGuid.TryGetValue(Murmur64.Hash(guid, 0), out int i) ? Models[i] : null;
    /// <summary>The light of a model of an actor in a scene, or null.</summary>
    /// <param name="instance">The instance hash of the actor.</param>
    /// <param name="modelIndex">The number of the model in its model file.</param>
    public BakeModel? Find(ulong instance, int modelIndex = 0) => Find($"{instance}_{modelIndex}");
}

/// <summary>
/// ".bkres": where the baked light of a scene or a model is in its textures (engine::resource::BakeResource 0x71010c0dd0). An archive with "bkdat.byaml".
/// </summary>
public sealed class BakeFile
{
    /// <summary>A square of the main field in metres.</summary>
    public const int SquareSize = 125;

    /// <param name="archive">The file.</param>
    public BakeFile(SarcArchive archive)
    {
        const string name = "bkdat.byaml"; if (!archive.TryGetFile(name, out var data)) throw new ResourceLoadException($"there is no {name}");
        try { (Version, HasExternalTextures, Elements) = Read(new ByamlDocument(data).Root, name); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidDataException) { throw new ResourceLoadException($"{name} goes on outside of the file"); }
        if (HasExternalTextures || !Elements.Any(e => e.TextureNames.Count > 0)) return;
        if (!archive.TryGetFile("textures.bntx", out var textures)) throw new ResourceLoadException("there is no textures.bntx"); Textures = new(textures);
    }
    private static (int, bool, IReadOnlyList<BakeElement>) Read(ByamlIter it, string name)
    {
        IReadOnlyList<BakeElement> all; bool external = false;
        if (!it.TryGetS32ByKey("Version", out int version) || version is < 4 or > 7) throw new ResourceLoadException($"{name}: Version");
        if (version < 5) all = [new(it, name)];
        else
        {
            if (version > 6) external = it.TryGetBoolByKey("ExternalTexture", out bool e) ? e : throw new ResourceLoadException($"{name}: ExternalTexture");
            if (!it.TryGetIterByKey("DataElements", out var list)) throw new ResourceLoadException($"{name}: DataElements"); var l = new List<BakeElement>();
            if (list.IsContainerNode) { if (list.Size > 2) throw new ResourceLoadException($"{name}: more than two DataElements"); for (int i = 0; i < list.Size; i++) l.Add(new(list.TryGetIterByIndex(i, out var x) ? x : throw new ResourceLoadException($"{name}: DataElements"), name)); }
            all = l;
        }
        if (all.Any(e => e.Models.Any(m => m.GetTexcoordTable() == null))) throw new ResourceLoadException($"{name}: the materials are not in the order of the models"); return (version, external, all);
    }
    /// <summary>4 to 7; 7 in all files.</summary>
    public int Version { get; }
    /// <summary>The textures are files of their own: true in all files.</summary>
    public bool HasExternalTextures { get; }
    /// <summary>The textures if they are in the file itself.</summary>
    public TextureArchive? Textures { get; }
    public IReadOnlyList<BakeElement> Elements { get; }

    /// <summary>The file of a scene that is in one piece, such as a shrine.</summary>
    public static string GetScenePath(string scene) => $"Bake/Scene/{scene}.bkres";
    /// <summary>The file of a square of a large scene (game::scene::component::BakeLoadMgr::update 0x71008b6194).</summary>
    /// <param name="scene">The scene, "MainField".</param>
    /// <param name="layer">
    /// "U" under and "G" above the height at which the scene is split, or "U1" and "G1", the upper ones of these where SceneLayerConfig has a further height for the square, or a name in its list of extra ones.
    /// </param>
    /// <param name="x">The square from west to east.</param>
    /// <param name="z">The square from north to south.</param>
    public static string GetScenePath(string scene, string layer, int x, int z) => $"Bake/Scene/{scene}_{layer}_{x}_{z}.bkres";
    /// <summary>The file with the light that a model has wherever it is.</summary>
    /// <param name="model">The name of its model file without folder and ending: the name of the project and of the model with a dot.</param>
    public static string GetModelPath(string model) => $"Bake/Model/{model}.bkres";
}
