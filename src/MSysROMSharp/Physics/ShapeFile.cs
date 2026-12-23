using System.Numerics;
using System.Runtime.InteropServices;

namespace MSysROMSharp.Physics;

/// <summary>A material of a shape: numbers of entries in the material and sub-material collections of the physics settings (phive::Config), and a mask of flags (UserShapeTag).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct ShapeMaterial(uint Material, uint SubMaterial, ulong UserShapeTagMask);

/// <summary>Which layers a part of a shape collides with.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct ShapeHitMask(uint Layer, uint SubLayer);

/// <summary>A triangle of a mesh. The tag says which entry of <see cref="ShapeFile.Materials"/> and <see cref="ShapeFile.HitMasks"/> it has.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct ShapeTriangle(Vector3 A, Vector3 B, Vector3 C, ushort Tag);

/// <summary>A collision mesh (.bphsh), as phive::ShapeResource::doCreate_ (0x7100d742b0) loads it.</summary>
public sealed class ShapeFile
{
    /// <summary>By <see cref="ShapeTriangle.Tag"/>. Both lists are of the same length.</summary>
    public IReadOnlyList<ShapeMaterial> Materials { get; } = [];
    public IReadOnlyList<ShapeHitMask> HitMasks { get; } = [];

    /// <summary>The Havok file, also if the game does not take the shape. Null if Havok refuses it.</summary>
    public HavokFile? Havok { get; }
    /// <summary>The shape: a hknpMeshShape, or a hknpCompressedMeshShape. Null if the game is left without one.</summary>
    public HavokValue? Shape { get; }
    /// <summary>Why there is no <see cref="Shape"/>.</summary>
    public string? Error { get; }

    /// <exception cref="ResourceLoadException">The file ends early. The game does not check that.</exception>
    public ShapeFile(ReadOnlyMemory<byte> data)
    {
        // the game looks at nothing in the header but the offsets and sizes
        var h = new PhiveHeader(data);
        int n = (int)Math.Min(h.U32(0x20) >> 4, h.U32(0x24) >> 3);
        if (n != 0) { Materials = h.Table<ShapeMaterial>(h.U32(0x10), n); HitMasks = h.Table<ShapeHitMask>(h.U32(0x14), n); }

        Havok = HavokFile.TryLoad(h.Havok(h.U32(0xc), h.U32(0x18)), out string? error);
        if (Havok == null) { Error = error; return; }
        if (Havok.RootAs("hknpMeshShape") is { } mesh)
        {
            if (mesh["geometrySections"].Count > 0) Shape = mesh; else Error = "The mesh has no sections";
        }
        // 0x7100d74890: the older kind of mesh
        else if (Havok.RootAs("hknpCompressedMeshShape") is { } old)
        {
            if (MemoryMarshal.Read<int>(Havok.Data.Span[(old.Offset + 0x68)..]) > 0) Shape = old; else Error = "The mesh is empty";
        }
        else Error = $"{Havok.Root?.Type.ToString() ?? "Nothing"} is no mesh";
    }

    /// <summary>All triangles of the <see cref="Shape"/>. Empty if there is none.</summary>
    /// <exception cref="NotSupportedException">The shape is of the older kind, hknpCompressedMeshShape. The game has no file with one.</exception>
    public IReadOnlyList<ShapeTriangle> Triangles() =>
        Shape is not { } s ? [] : s.Type.Name == "hknpMeshShape" ? MeshShape.Triangles(s) : throw new NotSupportedException($"Triangles of {s.Type}");
}

/// <summary>Takes a hknpMeshShape apart.</summary>
public static class MeshShape
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private readonly record struct Primitive(byte A, byte B, byte C, byte D);
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private readonly record struct Packed(ushort X, ushort Y, ushort Z);
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private readonly record struct TagEntry(uint Key, ushort Tag, ushort Padding);

    /// <summary>
    /// hknpMeshShape::getGeometry (0x71002a1f60) without a transformation: each primitive is a triangle, or two of them, (a, b, c) and (a, c, d), if its last
    /// two corners are not the same.
    /// </summary>
    public static IReadOnlyList<ShapeTriangle> Triangles(HavokValue mesh)
    {
        if (mesh.Type.Name != "hknpMeshShape") throw new ArgumentException($"{mesh.Type} is no hknpMeshShape");
        var scale = mesh["vertexConversionUtil"]["bitScale16Inv"].Read<Vector3>(); var sections = mesh["geometrySections"];
        var tags = mesh["shapeTagTable"].Span<TagEntry>(); var result = new List<ShapeTriangle>(); int number = 0;
        foreach (var s in sections.Elements)
        {
            var primitives = s["primitives"].Span<Primitive>(); var bytes = s["vertexBuffer"].Span<byte>(); int x = s["sectionOffset"].Read<int>();
            var points = x == 0x7fffffff ? MemoryMarshal.Cast<byte, Vector3>(bytes).ToArray() : Unpack(MemoryMarshal.Cast<byte, Packed>(bytes), MemoryMarshal.Cast<byte, int>(s["sectionOffset"].Bytes), scale);
            for (int i = 0; i < primitives.Length; i++)
            {
                var p = primitives[i]; ushort tag = Tag(tags, (uint)number << 9 | (uint)i << 1);
                result.Add(new(At(points, p.A), At(points, p.B), At(points, p.C), tag));
                if (p.C != p.D) result.Add(new(At(points, p.A), At(points, p.C), At(points, p.D), tag));
            }
            number++;
        }
        return result;
    }

    private static Vector3 At(Vector3[] points, int i) => i < points.Length ? points[i] : throw new ResourceLoadException("A mesh names a point it does not have");

    private static Vector3[] Unpack(ReadOnlySpan<Packed> from, ReadOnlySpan<int> o, Vector3 scale)
    {
        GameFloat x = scale.X, y = scale.Y, z = scale.Z;
        var r = new Vector3[from.Length];
        for (int i = 0; i < r.Length; i++) r[i] = new((o[0] + from[i].X) * x, (o[1] + from[i].Y) * y, (o[2] + from[i].Z) * z);
        return r;
    }

    /// <summary>hknpMeshShape::getShapeTag (0x7100191200). An entry of the table is for all keys from its own up to that of the next; the last one is only an end.</summary>
    private static ushort Tag(ReadOnlySpan<TagEntry> table, uint key)
    {
        if (table.Length == 2) return table[0].Tag;
        for (int low = 0, high = table.Length - 1; low <= high && high < table.Length;)
        {
            int mid = (low + high) / 2; var e = table[mid];
            if (e.Key <= key && mid + 1 < table.Length && key < table[mid + 1].Key) return e.Tag;
            if (key <= e.Key) high = mid - 1; else low = mid + 1;
        }
        throw new ResourceLoadException("A mesh has a part without a tag");
    }
}
