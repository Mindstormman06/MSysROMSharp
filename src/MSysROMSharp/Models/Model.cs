using System.Numerics;

namespace MSysROMSharp.Models;

/// <summary>A model (nn::g3d2::ResModel).</summary>
public sealed class Model
{
    public string Name { get; }
    public Skeleton Skeleton { get; }
    public IReadOnlyList<VertexData> Vertices { get; }
    public IReadOnlyList<Shape> Shapes { get; }
    public IReadOnlyList<Material> Materials { get; }
    public IReadOnlyList<ModelUserData> UserData { get; }
    private readonly NameTable _shapes, _materials;

    internal Model(ModelBinary f, int o, BufferBase buffers)
    {
        Name = f.Text(o + 8);
        Skeleton = new(f, f.At(o + 0x18));
        int vertices = f.At(o + 0x20);
        Vertices = f.List(vertices, f.U16(o + 0x68), 0x58, v => new VertexData(f, v, buffers));
        // a shape with flag 8 has the meshes of another one, and nn::g3d2::ResModel::Setup leaves them to that one
        var ready = f.List(f.At(o + 0x28), f.U16(o + 0x6a), 0x60, s => (f.U(s + 4) & 8) == 0 ? f.List(f.At(s + 0x18), f.B(s + 0x5b), 0x38, m => m) : []).SelectMany(m => m).ToHashSet();
        Shapes = f.List(f.At(o + 0x28), f.U16(o + 0x6a), 0x60, s => new Shape(f, s, vertices, buffers, ready));
        _shapes = f.Names(o + 0x30);
        var reflections = new Dictionary<int, ShaderReflection>();
        Materials = f.List(f.At(o + 0x38), f.U16(o + 0x6c), 0xb0, m => new Material(f, m, r => reflections.TryGetValue(r, out var x) ? x : reflections[r] = new(f, r)));
        _materials = f.Names(o + 0x40);
        UserData = ModelUserData.List(f, o + 0x50, f.U16(o + 0x70));
    }

    public Shape? FindShape(string name) => _shapes.IndexOf(name) is >= 0 and var i ? Shapes[i] : null;
    public Material? FindMaterial(string name) => _materials.IndexOf(name) is >= 0 and var i ? Materials[i] : null;
    public override string ToString() => $"{Name}: {Skeleton.Bones.Count} bones, {Shapes.Count} shapes, {Materials.Count} materials";
}

/// <summary>The bones of a model (nn::g3d2::ResSkeleton).</summary>
public sealed class Skeleton
{
    public uint Flags { get; }
    /// <summary>Whether <see cref="Bone.Rotation"/> has angles about x, y and z. Otherwise it is a quaternion.</summary>
    public bool HasEulerRotations => (Flags >> 8 & 0x70) != 0;
    public IReadOnlyList<Bone> Bones { get; }
    /// <summary>
    /// The bone of each matrix that vertices can name: first the <see cref="InverseModelMatrices"/>.Count smooth ones, then the rigid ones.
    /// </summary>
    public IReadOnlyList<short> MatrixToBone { get; }
    /// <summary>For each smooth matrix: from the model to the bone, as three rows of four.</summary>
    public IReadOnlyList<float[]> InverseModelMatrices { get; }
    private readonly NameTable _bones;

    internal Skeleton(ModelBinary f, int o)
    {
        Flags = f.U(o + 4);
        Bones = f.List(f.At(o + 0x10), f.U16(o + 0x38), 0x58, b => new Bone(f, b));
        _bones = f.Names(o + 8);
        int smooth = f.U16(o + 0x3a);
        MatrixToBone = f.List(f.At(o + 0x18), smooth + f.U16(o + 0x3c), 2, f.S16);
        InverseModelMatrices = f.List(f.At(o + 0x20), smooth, 0x30, m => f.List(m, 12, 4, f.F).ToArray());
    }

    public Bone? FindBone(string name) => _bones.IndexOf(name) is >= 0 and var i ? Bones[i] : null;
}

/// <summary>A bone, with its place relative to its parent (nn::g3d2::ResBone).</summary>
public sealed class Bone
{
    public string Name { get; }
    public int Index { get; }
    /// <summary>-1: none.</summary>
    public int ParentIndex { get; }
    /// <summary>Its place in <see cref="Skeleton.MatrixToBone"/> as a smooth and as a rigid matrix. -1: none.</summary>
    public int SmoothMatrixIndex { get; }
    public int RigidMatrixIndex { get; }
    public uint Flags { get; }
    public bool IsVisible => (Flags & 1) != 0;
    public Vector3 Scale { get; }
    /// <summary>See <see cref="Skeleton.HasEulerRotations"/>.</summary>
    public Vector4 Rotation { get; }
    public Vector3 Translation { get; }

    internal Bone(ModelBinary f, int o)
    {
        Name = f.Text(o); Index = f.U16(o + 0x20); ParentIndex = f.S16(o + 0x22);
        SmoothMatrixIndex = f.S16(o + 0x24); RigidMatrixIndex = f.S16(o + 0x26); Flags = f.U(o + 0x2c);
        Scale = f.V3(o + 0x30); Rotation = new(f.V3(o + 0x3c), f.F(o + 0x48)); Translation = f.V3(o + 0x4c);
    }
    public override string ToString() => Name;
}

/// <summary>A shape: triangles with one material (nn::g3d2::ResShape).</summary>
public sealed class Shape
{
    public string Name { get; }
    /// <summary>Its <see cref="VertexData"/> in <see cref="Model.Vertices"/>.</summary>
    public int VertexIndex { get; }
    public int MaterialIndex { get; }
    public int BoneIndex { get; }
    /// <summary>How many bones move each vertex. 0: the whole shape moves with <see cref="BoneIndex"/>.</summary>
    public int VertexSkinCount { get; }
    public IReadOnlyList<ushort> SkinBoneIndices { get; }
    /// <summary>One for each level of detail.</summary>
    public IReadOnlyList<Mesh> Meshes { get; }
    /// <summary>Center and radius, for each of <see cref="SkinBoneIndices"/>, or one if there are none.</summary>
    public IReadOnlyList<(Vector3 Center, float Radius)> BoundingSpheres { get; }

    internal Shape(ModelBinary f, int o, int vertices, BufferBase buffers, HashSet<int> ready)
    {
        Name = f.Text(o + 8);
        VertexIndex = Math.DivRem(f.At(o + 0x10) - vertices, 0x58, out int rest); if (rest != 0) throw new ResourceLoadException("Broken model file: a shape has vertices of its own");
        MaterialIndex = f.U16(o + 0x52); BoneIndex = f.U16(o + 0x54); VertexSkinCount = f.B(o + 0x5a);
        SkinBoneIndices = f.List(f.At(o + 0x20), f.U16(o + 0x58), 2, f.U16);
        int box = f.At(o + 0x38);
        Meshes = f.List(f.At(o + 0x18), f.B(o + 0x5b), 0x38, m => new Mesh(f, m, ref box, ready.Contains(m) ? buffers.For(f, m + 8) : -1));
        BoundingSpheres = f.List(f.At(o + 0x40), Math.Max(1, SkinBoneIndices.Count), 0x10, s => (f.V3(s), f.F(s + 12)));
    }
    public override string ToString() => Name;
}

/// <summary>A box: its middle, and from there to its sides.</summary>
public readonly record struct Bounding(Vector3 Center, Vector3 Extent)
{
    internal static Bounding Read(ModelBinary f, int o) => new(f.V3(o), f.V3(o + 12));
}

/// <summary>A part of a mesh that can be left out when it is not seen: Count indices from the byte Offset on.</summary>
public readonly record struct SubMesh(int Offset, int Count, Bounding Bounding);

/// <summary>The indices of a shape (nn::g3d2::ResMesh).</summary>
public sealed class Mesh
{
    private readonly ReadOnlyMemory<byte> _indices;

    /// <summary>nn::gfx::PrimitiveTopology. 3, a list of triangles, in all files of the game.</summary>
    public int PrimitiveType { get; }
    /// <summary>1, 2 or 4 bytes.</summary>
    public int IndexSize { get; }
    public int IndexCount { get; }
    /// <summary>What is added to each index.</summary>
    public int FirstVertex { get; }
    public IReadOnlyList<SubMesh> SubMeshes { get; }
    public Bounding Bounding { get; }

    internal Mesh(ModelBinary f, int o, ref int box, int buffers)
    {
        PrimitiveType = f.I(o + 0x24); IndexSize = 1 << f.I(o + 0x28); IndexCount = f.I(o + 0x2c); FirstVertex = f.I(o + 0x30);
        if (f.U(o + 0x28) > 2) throw new ResourceLoadException("Broken model file: an index format that does not exist");
        int b = box; box += 0x18 * (f.U16(o + 0x34) + 1);
        SubMeshes = f.List(f.At(o), f.U16(o + 0x34), 8, s => (s, f.I(s), f.I(s + 4))).Select((s, i) => new SubMesh(s.Item2, s.Item3, Bounding.Read(f, b + 0x18 * i))).ToList();
        Bounding = Bounding.Read(f, box - 0x18);
        if (buffers >= 0) _indices = f.Data.Slice(checked(buffers + f.I(o + 0x20)), f.I(f.At(o + 0x18)));
    }

    /// <summary>The index buffer.</summary>
    public ReadOnlyMemory<byte> Data => _indices;
    /// <summary>The indices, without <see cref="FirstVertex"/>.</summary>
    public uint[] ReadIndices()
    {
        var s = _indices.Span; if (s.Length / IndexSize < IndexCount) throw new ResourceLoadException("Broken model file: a mesh has more indices than its buffer");
        var r = new uint[IndexCount];
        for (int i = 0; i < r.Length; i++) r[i] = IndexSize switch { 1 => s[i], 2 => BitConverter.ToUInt16(s[(i * 2)..]), _ => BitConverter.ToUInt32(s[(i * 4)..]) };
        return r;
    }
}
