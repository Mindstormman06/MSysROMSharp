using System.Numerics;
using MSysROMSharp.Models;
using MSysROMSharp.Shaders;

namespace MSysROMSharp.Effects;

/// <summary>A shape that particles have or start from (nn::vfx2::Primitive, blocks "PRIM" and "TRIM"; Primitive::Initialize 0x710001feac).</summary>
public sealed class ParticlePrimitive
{
    internal ParticlePrimitive(EffectBlock b)
    {
        var f = b.File; long d = b.DataAt; Id = f.U64(d); VertexCount = f.I32(d + 8); if (VertexCount < 0) throw new ResourceLoadException("a shape of an effect file has a wrong size");
        IReadOnlyList<Vector4>? Read(int at)
        {
            uint o = f.U32(d + at); if (o == 0) return null;
            f.Slice(d + o, 16L * VertexCount); var v = new Vector4[VertexCount];
            for (int i = 0; i < v.Length; i++) v[i] = new(f.Vector3(d + o + 16 * i), f.F32(d + o + 16 * i + 12));
            return v;
        }
        Positions = Read(0x3c); Normals = Read(0x40); Tangents = Read(0x44); Colors = Read(0x48); TextureCoordinates = Read(0x4c);
        // unlike the others, the game takes the indices from their place even if that is 0
        long at = d + f.U32(d + 0x50); f.Slice(at, 4L * f.I32(d + 0x38)); var n = new uint[f.I32(d + 0x38)]; for (int i = 0; i < n.Length; i++) n[i] = f.U32(at + 4 * i);
        Indices = n;
    }
    public ulong Id { get; }
    public int VertexCount { get; }
    /// <summary>Null, as for the others: the shape has none.</summary>
    public IReadOnlyList<Vector4>? Positions { get; }
    public IReadOnlyList<Vector4>? Normals { get; }
    public IReadOnlyList<Vector4>? Tangents { get; }
    public IReadOnlyList<Vector4>? Colors { get; }
    /// <summary>Two pairs.</summary>
    public IReadOnlyList<Vector4>? TextureCoordinates { get; }
    /// <summary>Triangles.</summary>
    public IReadOnlyList<uint> Indices { get; }
    public override string ToString() => $"{Id:x}: {VertexCount} vertices, {Indices.Count} indices";
}

/// <summary>A model that particles can have as their shape (nn::vfx2::G3dPrimitive, blocks "G3PR" and "G3NT"). The game draws its first shape.</summary>
/// <remarks><c>Texture0</c> and <c>Texture1</c>: which of the model's attributes are the texture coordinates if it has no "_u0" and "_u1".</remarks>
public sealed record ParticleModel(ulong Id, Model Model, byte Texture0, byte Texture1);

/// <summary>Several emitters that run together: what the game calls an effect (nn::vfx2::EmitterSetResource, block "ESET").</summary>
public sealed class EmitterSet
{
    internal EmitterSet(EffectBlock b, ParticleFile file, string? path)
    {
        Name = b.File.Text(b.DataAt + 0x10); Path = path; RawData = b.File.Slice(b.DataAt, 0x74);
        var parents = new List<Emitter>(); var all = new List<Emitter>();
        foreach (var e in b.List(8))
        {
            if (e.Kind != EffectBlock.Name("EMTR")) continue;
            var parent = new Emitter(e, file, null); parents.Add(parent); all.Add(parent);
            // here the game does not look at the kind
            var children = e.List(8).Select(c => new Emitter(c, file, parent)).ToArray(); all.AddRange(children); parent.Children = children;
        }
        // the game makes room for as many as the file says, and would write behind it or run into empty ones
        if (all.Count != b.File.U16(b.DataAt + 0x70)) throw new ResourceLoadException($"the effect '{Name}' does not have as many emitters as it says");
        Emitters = parents; AllEmitters = all; IsEndless = parents.Any(e => !e.IsOneTimeInFile); NeedsFade = IsEndless || all.Any(e => e.EndsWithFadeInFile);
    }
    public string Name { get; }
    /// <summary>Where the effect was made, if the file tells ("ESFT").</summary>
    public string? Path { get; }
    public ReadOnlyMemory<byte> RawData { get; }
    /// <summary>The emitters that run by themselves, in the order of the file.</summary>
    public IReadOnlyList<Emitter> Emitters { get; }
    /// <summary>All emitters, each one with its children behind it, as the game numbers them.</summary>
    public IReadOnlyList<Emitter> AllEmitters { get; }
    /// <summary>One of its emitters does not end by itself.</summary>
    public bool IsEndless { get; }
    /// <summary>Someone has to end the effect (nn::vfx2::Resource::IsNeedFade 0x7100d0d440).</summary>
    public bool NeedsFade { get; }
    /// <summary>nn::vfx2::Resource::IsExistChildEmitter (0x710001f494)</summary>
    public bool HasChildren => Emitters.Any(e => e.Children.Count > 0);
    public override string ToString() => $"{Name}: {AllEmitters.Count} emitters";
}

/// <summary>Numbers for each shader of a file, all of one size: a key that tells which shader it is.</summary>
public sealed class ShaderKeys
{
    internal ShaderKeys(EffectData f, long at)
    {
        int count = f.I32(at), size = f.I32(at + 4); if (count < 0 || size < 0 || count > 0x100000) throw new ResourceLoadException("an effect file has a wrong list of shaders");
        KeySize = size; var data = f.Slice(at + 8, (long)count * size); Keys = [.. Enumerable.Range(0, count).Select(i => data.Slice(i * size, size))];
    }
    public int KeySize { get; }
    public IReadOnlyList<ReadOnlyMemory<byte>> Keys { get; }
    /// <summary>The place of a key. -1: it is not there.</summary>
    public int Find(ReadOnlySpan<byte> key)
    {
        if (key.Length == KeySize) for (int i = 0; i < Keys.Count; i++) if (Keys[i].Span.SequenceEqual(key)) return i;
        return -1;
    }
}

/// <summary>The shaders of a particle file, or its compute shaders (block "GRSN").</summary>
public sealed class ParticleShaders
{
    internal ParticleShaders(EffectBlock[] blocks, string file, string own, string shared)
    {
        EffectBlock? Find(string name) => blocks.Where(b => b.Kind == EffectBlock.Name(name)).Select(b => (EffectBlock?)b).FirstOrDefault();
        if (Find(file) is { } f) File = f.File.Slice(f.DataAt, f.Size);   // here the size is without the header
        if (Find(own) is { } o) OwnKeys = new(o.File, o.DataAt);
        if (Find(shared) is { } s) SharedKeys = new(s.File, s.DataAt);
    }
    /// <summary>The compiled shaders (.bnsh). Empty: the file has none.</summary>
    public ReadOnlyMemory<byte> File { get; }
    /// <summary>The compiled shaders, read. Null: the file has none.</summary>
    public ShaderFile? Programs { get { lock (this) return File.IsEmpty ? null : _programs ??= new(File); } }
    private ShaderFile? _programs;
    /// <summary>The keys of the shaders in <see cref="File"/>. Only the file of the resident effects has them.</summary>
    public ShaderKeys? OwnKeys { get; }
    /// <summary>The keys of shaders that the emitters take from the file of the resident effects.</summary>
    public ShaderKeys? SharedKeys { get; }

    /// <summary>
    /// Which shader an emitter gets: its place in <see cref="File"/> of this file, or of the <paramref name="resident"/> one
    /// (engine::effect::EffectModule::findShader 0x71011320a0). Null: there is none. For shaders with a key that nobody has the game takes one that shows nothing.
    /// </summary>
    public (ParticleShaders From, int Index)? Find(EmitterShader shader, ParticleShaders? resident)
    {
        if (shader.IsInFile) return File.IsEmpty ? null : (this, shader.Index);
        if (SharedKeys is not { } keys || shader.Index < 0 || shader.Index >= keys.Keys.Count) return null;
        return resident?.OwnKeys?.Find(keys.Keys[shader.Index].Span) is >= 0 and var i ? (resident, i) : null;
    }
}

/// <summary>
/// The particles of an effect file ("VFXB", nn::vfx2::Resource::Trace 0x710001cccc): effects made of emitters, and the shapes, models and shaders that these need.
/// The textures are elsewhere, see <see cref="EffectFile"/>.
/// </summary>
public sealed class ParticleFile
{
    private readonly Dictionary<ulong, ParticlePrimitive> _primitives = [], _trimming = [];
    private readonly Dictionary<ulong, ParticleModel> _models = [];

    public ParticleFile(ReadOnlyMemory<byte> data)
    {
        var f = new EffectData(data);
        // nn::vfx2::Resource::Verify (0x710001c660)
        if (f.Length < 0x20 || f.U64(0) != 0x2020202042584656) throw new ResourceLoadException("not a particle file (VFXB)");
        if (f.U8(9) != 4 || f.U16(0xa) != 0x33) throw new ResourceLoadException($"the particle file has version {f.U8(9)}.{f.U16(0xa)}, the game wants 4.51");
        Name = f.U32(0x10) is > 0 and var name ? f.Text(name) : "";

        EffectBlock? sets = null, paths = null; EffectBlock[]? shaders = null;
        if (f.U16(0x16) is > 0 and var first) foreach (var b in EffectBlock.From(new(f, first)))
        {
            if (b.Kind == EffectBlock.Name("PRMA")) Primitives = Shapes(b, "PRIM", _primitives);
            else if (b.Kind == EffectBlock.Name("TRMA")) TrimmingPrimitives = Shapes(b, "TRIM", _trimming);
            else if (b.Kind == EffectBlock.Name("G3PR")) ReadModels(b);
            else if (b.Kind == EffectBlock.Name("GRSN")) shaders = shaders == null ? [.. b.List(8)] : throw new ResourceLoadException("the particle file has a second list of shaders");
            else if (b.Kind == EffectBlock.Name("ESTA")) sets = b;
            else if (b.Kind == EffectBlock.Name("ESFT")) paths = b;
            // "GRTF", textures in the file itself: the game goes past it (EntryResource2 0x710002860c starts the file that way), and no file has it
        }
        shaders ??= []; Shaders = new(shaders, "GRSR", "GRRI", "GRRE"); ComputeShaders = new(shaders, "GRSC", "GRCI", "GRCE");
        if (sets == null) throw new ResourceLoadException("the particle file has no emitters");
        var list = new List<EmitterSet>(); long? path = paths?.DataAt;
        foreach (var b in Only(sets.Value, "ESET"))
        {
            list.Add(new(b, this, path is { } p ? f.Text(p + 0x18) : null));
            if (path is { } q) path = f.U32(q + 0x10) is > 0 and var next ? q + next : null;
        }
        EmitterSets = list; if (list.All(s => s.AllEmitters.Count == 0)) throw new ResourceLoadException("the particle file has no emitters");
    }

    /// <summary>The children of a list. The game counts those of the right kind and then takes that many and whatever else is behind the first one.</summary>
    private static EffectBlock[] Only(EffectBlock list, string kind)
    {
        var found = list.List(8).SkipWhile(b => b.Kind != EffectBlock.Name(kind)).ToArray();
        return found.All(b => b.Kind == EffectBlock.Name(kind)) ? found : throw new ResourceLoadException($"the particle file has another block between those of the kind {kind}");
    }
    private static ParticlePrimitive[] Shapes(EffectBlock list, string kind, Dictionary<ulong, ParticlePrimitive> ids)
    {
        ids.Clear(); var all = Only(list, kind).Select(b => new ParticlePrimitive(b)).ToArray();
        foreach (var p in all) ids.TryAdd(p.Id, p);   // the first one of an id counts
        return all;
    }
    private void ReadModels(EffectBlock b)
    {
        if (b.Size <= 0x20) return;
        _models.Clear();
        var file = new ModelFile(b.File.Slice(b.DataAt, b.Size));
        if (file.Models.Count == 0) throw new ResourceLoadException("the particle file has a model file without a model");
        if (b.List(8).Where(c => c.Kind == EffectBlock.Name("G3NT")).Select(c => (EffectBlock?)c).FirstOrDefault() is not { } ids) throw new ResourceLoadException("the particle file does not tell which of its models is which");
        var list = new List<ParticleModel>(); long at = ids.DataAt;
        foreach (var m in file.Models)
        {
            if (at < 0) throw new ResourceLoadException("the particle file does not tell which of its models is which");
            var p = new ParticleModel(b.File.U64(at), m, b.File.U8(at + 0x14), b.File.U8(at + 0x15)); list.Add(p); _models.TryAdd(p.Id, p);
            at = b.File.U32(at + 8) is > 0 and var next ? at + next : -1;
        }
        Models = list; ModelFile = file;
    }

    public string Name { get; }
    public IReadOnlyList<EmitterSet> EmitterSets { get; }
    public IReadOnlyList<ParticlePrimitive> Primitives { get; private set; } = [];
    /// <summary>Shapes that cut off what a texture leaves empty.</summary>
    public IReadOnlyList<ParticlePrimitive> TrimmingPrimitives { get; private set; } = [];
    public IReadOnlyList<ParticleModel> Models { get; private set; } = [];
    public ModelFile? ModelFile { get; private set; }
    public ParticleShaders Shaders { get; }
    public ParticleShaders ComputeShaders { get; }

    /// <summary>The first effect with a name (nn::vfx2::Resource::SearchEmitterSetIdWithFilePath 0x710001f3f0).</summary>
    public EmitterSet? FindEmitterSet(string name) => EmitterSets.FirstOrDefault(s => s.Name == name);
    /// <summary>nn::vfx2::Resource::GetPrimitive (0x710001f174). The game could look on in a second file, but sets none (Resource +0x490).</summary>
    public ParticlePrimitive? FindPrimitive(ulong id) => id == ulong.MaxValue ? null : _primitives.GetValueOrDefault(id);
    /// <summary>nn::vfx2::Resource::GetTrimmingPrimitive (0x710001f1e0)</summary>
    public ParticlePrimitive? FindTrimmingPrimitive(ulong id) => id == ulong.MaxValue ? null : _trimming.GetValueOrDefault(id);
    /// <summary>nn::vfx2::Resource::GetG3dPrimitive (0x710001f3a0)</summary>
    public ParticleModel? FindModel(ulong id) => _models.GetValueOrDefault(id);
}
