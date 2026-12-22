namespace MSysROMSharp.Models;

/// <summary>A file inside of a model file.</summary>
public sealed record EmbeddedFile(string Name, ReadOnlyMemory<byte> Data);

public enum ModelUserDataType { Int, Float, String, Byte }

/// <summary>A named value that goes with a model, a material or an animation. Value: int[], float[], string[] or byte[], by the type (nn::gfx::UserData::GetDataSize 0x7100fa2f68).</summary>
public sealed record ModelUserData(string Name, ModelUserDataType Type, Array Value)
{
    internal static List<ModelUserData> List(ModelBinary f, int at, int count) => f.List(f.At(at), count, 0x40, o =>
    {
        int p = f.At(o + 8), n = f.I(o + 0x10);
        return new ModelUserData(f.Text(o), (ModelUserDataType)f.B(o + 0x14), f.B(o + 0x14) switch
        {
            0 => f.List(p, n, 4, f.I).ToArray(), 1 => f.List(p, n, 4, f.F).ToArray(), 2 => f.List(p, n, 8, f.Text).ToArray(), 3 => f.List(p, n, 1, f.B).ToArray(),
            var t => throw new ResourceLoadException($"User data of type {t}"),
        });
    });
}

/// <summary>
/// A model file (.bfres): models, their animations, and cameras, as the exe's NintendoWare G3d2 15.3.1 and engine::resource::ModelResource
/// (0x710075ba6c, 0x7100d97b5c) read them. The game looks at neither the magic nor the version.
/// </summary>
public sealed class ModelFile
{
    /// <summary>The file with the names of shader options and the like that model files share.</summary>
    public const string ExternalStringPath = "Shader/ExternalBinaryString.bfres";

    public string Name { get; }
    public IReadOnlyList<Model> Models { get; }
    public IReadOnlyList<SkeletalAnimation> SkeletalAnimations { get; }
    public IReadOnlyList<MaterialAnimation> MaterialAnimations { get; }
    public IReadOnlyList<BoneVisibilityAnimation> BoneVisibilityAnimations { get; }
    public IReadOnlyList<SceneAnimation> SceneAnimations { get; }
    /// <summary>How many shape animations it has. No file of the game has one, and they are not read.</summary>
    public int ShapeAnimationCount { get; }
    public IReadOnlyList<EmbeddedFile> EmbeddedFiles { get; }

    /// <summary>Whether names in this file are only hashes, so that it needs <see cref="ExternalStringPath"/>.</summary>
    public static bool NeedsExternalStrings(ReadOnlySpan<byte> data) => data.Length > 0xee && (data[0xee] & 2) != 0;

    /// <param name="data">The file as it is loaded, for a model with the buffers that belong to it.</param>
    /// <param name="externalStrings">The content of <see cref="ExternalStringPath"/>. Not needed if <see cref="NeedsExternalStrings"/> says so.</param>
    /// <exception cref="ResourceLoadException">The file is broken, or the external strings are missing.</exception>
    public ModelFile(ReadOnlyMemory<byte> data, ReadOnlyMemory<byte> externalStrings = default)
    {
        bool external = NeedsExternalStrings(data.Span);
        if (external && externalStrings.IsEmpty) throw new ResourceLoadException($"This model file needs {ExternalStringPath}");
        var f = new ModelBinary(data, external ? new ModelBinary(externalStrings, null) : null);
        try
        {
            Name = f.Text(0x20);
            // agl::g3d::ResFile::Setup 0x710075cef0: where the buffers start is noted behind the file, or, without that (nn::g3d2::ResFile::Setup
            // 0x710075d3e4), what the file says, for buffers that belong to its memory pool
            var buffers = (f.B(0xee) & 8) != 0 ? new BufferBase(f.I(checked(f.I(0x1c) + 7) & ~7), false) : f.At(0xa8) != 0 && f.At(0xb0) != 0 ? new(f.At(f.At(0xb0) + 8), true) : new(-1, false);
            _models = f.Names(0x30);
            Models = f.List(f.At(0x28), f.U16(0xdc), 0x78, o => new Model(f, o, buffers));
            SkeletalAnimations = f.List(f.At(0x58), f.U16(0xe2), 0x50, o => new SkeletalAnimation(f, o));
            MaterialAnimations = f.List(f.At(0x68), f.U16(0xe4), 0x70, o => new MaterialAnimation(f, o));
            BoneVisibilityAnimations = f.List(f.At(0x78), f.U16(0xe6), 0x60, o => new BoneVisibilityAnimation(f, o));
            ShapeAnimationCount = f.U16(0xe8);
            SceneAnimations = f.List(f.At(0x98), f.U16(0xea), 0x60, o => new SceneAnimation(f, o));
            _files = f.Names(0xc0);
            EmbeddedFiles = f.List(f.At(0xb8), f.U16(0xec), 0x10, o => data.Slice(f.At(o), f.I(o + 8))).Select((d, i) => new EmbeddedFile(_files[i], d)).ToList();
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { throw new ResourceLoadException("Broken model file: something in it lies outside of it", e); }
    }
    private readonly NameTable _files, _models;

    /// <summary>nn::g3d2::ResFile::GetResModel (0x7100deccd0)</summary>
    public Model? FindModel(string name) => _models.IndexOf(name) is >= 0 and var i ? Models[i] : null;

    /// <summary>nn::g3d2::ResFile::FindUserDataByKey (0x7100d98474)</summary>
    public EmbeddedFile? FindEmbeddedFile(string name) => _files.IndexOf(name) is >= 0 and var i ? EmbeddedFiles[i] : null;

    /// <summary>The events of its animations, which the game loads along with it. Null if it does not. The file can be missing.</summary>
    public string? AnimationEventPath => SkeletalAnimations.Count != 0 && FindEmbeddedFile("LoadAnimEventSet.flag") != null ? $"AnimationEvent/Animation/{Name}.baev" : null;

    /// <summary>The animations of the model, which the game loads along with it. Null if it does not. The file can be missing.</summary>
    public string? AttachedAnimationPath
    {
        get
        {
            if (Models.Count == 0 || FindEmbeddedFile("LoadAttachAnim.flag") == null) return null;
            string name = Name.LastIndexOf('.') is >= 0 and var dot ? Name[..dot] : Name;
            return $"Model/{(name.Length > 0x7f ? name[..0x7f] : name)}.anim.bfres";
        }
    }

    public override string ToString() => $"{Name}: {Models.Count} models, {SkeletalAnimations.Count} skeletal, {MaterialAnimations.Count} material, {BoneVisibilityAnimations.Count} visibility and {SceneAnimations.Count} scene animations";
}
