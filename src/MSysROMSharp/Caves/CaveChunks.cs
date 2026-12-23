using System.Numerics;
using System.Runtime.InteropServices;

namespace MSysROMSharp.Caves;

/// <summary>Which submeshes are of a node.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct CaveChunkDraw
{
    private readonly uint _first;
    /// <summary>A number that the game hands to the shader.</summary>
    public readonly ushort ShaderValue;
    private fixed byte _begin[9];
    private readonly byte _pad;

    /// <summary>The first submesh.</summary>
    public readonly int First => (int)(_first & 0x7fffffff);
    /// <summary>The submeshes of the whole node.</summary>
    public readonly int Count => _begin[0];
    /// <summary>The submeshes of an eighth of the node, counted from <see cref="First"/>: what is drawn in place of the child that is there.</summary>
    /// <param name="octant">1 for the upper half in X, 2 for Y, 4 for Z.</param>
    public readonly (int Begin, int End) GetOctant(int octant)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)octant, 7u);
        return (_begin[octant], _begin[octant + 1]);
    }
}

/// <summary>A piece of mesh in a page.</summary>
/// <param name="FirstIndex">Where its indices begin in the page, in half words.</param>
/// <param name="TriangleCount">How many triangles it has.</param>
/// <param name="KindBits">The upper three bits: <see cref="Kind"/>.</param>
/// <param name="Page">Its place in the list of pages.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CaveSubmesh(int FirstIndex, int TriangleCount, ushort KindBits, ushort Page)
{
    public int IndexCount => TriangleCount * 3;
    /// <summary>Which of the game's settings to draw with it has.</summary>
    public int Kind => KindBits >> 13;
}

/// <summary>Turns the positions of a node's vertices into places: <c>Offset + Scale * p</c>. The other two go the other way.</summary>
public readonly record struct CaveNodeTransform(Vector3 Offset, float Scale, Vector3 InverseOffset, float InverseScale);

/// <summary>A vertex as it is in a page. Only the shader unpacks it: the first four words are one attribute (RGBA32UI) to it, the last three another (RGB32UI).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CaveVertex(uint A0, uint A1, uint A2, uint A3, uint B0, uint B1, uint B2);

/// <summary>The usual mesh of a cave (game::cave::ChunkedMeshMgr): an octree, each node of which has a mesh of its part of the cave, finer from level to level.</summary>
public sealed class CaveChunks
{
    private readonly CaveFile _f;
    internal CaveChunks(CaveFile f) => _f = f;

    public ReadOnlySpan<CaveNode> Nodes => _f.List<CaveNode>(0x68);
    /// <summary>For each node its children, as nodes.</summary>
    public ReadOnlySpan<CaveRange> Children => _f.List<CaveRange>(0x70);
    /// <summary>For each node the pages that its children need.</summary>
    public ReadOnlySpan<CavePageRange> ChildPages => _f.List<CavePageRange>(0x78);
    /// <summary>For each node what its mesh fills.</summary>
    public ReadOnlySpan<CaveBox> Boxes => _f.List<CaveBox>(0x80);
    public ReadOnlySpan<CaveChunkDraw> Draws => _f.List<CaveChunkDraw>(0x88);
    /// <summary>For each node which of the 27 cells around and with it are nodes of the same level, too: bit x + 3 * y + 9 * z, each from 0 to 2.</summary>
    public ReadOnlySpan<uint> Neighbors => _f.List<uint>(0x90);
    public ReadOnlySpan<CaveSubmesh> Submeshes => _f.List<CaveSubmesh>(0x98);
    /// <summary>What the game hands to the shader as cave_MaterialPaletteUBO: 0x20 bytes for each palette.</summary>
    public ReadOnlySpan<byte> MaterialPalettes => _f.List<byte>(0xa0, checked(Math.Max(0, _f.Int(0xa4)) * 0x20));
    public ReadOnlySpan<CavePageInfo> Pages => _f.List<CavePageInfo>(0xa8);

    /// <summary>The first nodes have no parents.</summary>
    public int RootCount => _f.Int(0xb0);
    /// <summary>The pages that are always loaded.</summary>
    public CavePageRange RootPages => MemoryMarshal.Read<CavePageRange>(_f.Data.Span[0xb4..]);
    public Vector3 Origin => _f.Vector(0xb8);
    /// <summary>The size of a cell of the finest level.</summary>
    public float UnitSize => _f.Float(0xc4);
    public int MaxLevel => _f.Int(0xc8);
    public CaveBox Bounds => MemoryMarshal.Read<CaveBox>(_f.Data.Span[0xcc..]);

    public ReadOnlySpan<CaveSubmesh> GetSubmeshes(int node)
    {
        var d = Draws[node];
        return Part(d.First, d.Count);
    }

    /// <summary>What is drawn of a node in place of the child in an eighth of it (<see cref="CaveChunkDraw.GetOctant"/>).</summary>
    public ReadOnlySpan<CaveSubmesh> GetSubmeshes(int node, int octant)
    {
        var d = Draws[node]; var (a, b) = d.GetOctant(octant);
        return Part(d.First + a, b - a);
    }

    private ReadOnlySpan<CaveSubmesh> Part(int first, int count)
    {
        if (count <= 0) return default;
        var all = Submeshes;
        return first + (long)count <= all.Length ? all.Slice(first, count) : throw new ResourceLoadException("Broken cave: a node has submeshes that are not there");
    }

    /// <summary>The eighth of its parent that a node fills.</summary>
    public static int GetOctant(CaveNode node) => node.X & 1 | (node.Y & 1) << 1 | (node.Z & 1) << 2;

    /// <summary>As in ChunkedMeshMgr::updateDynamicData (0x71008f9934).</summary>
    public CaveNodeTransform GetTransform(CaveNode n)
    {
        GameFloat size = (GameFloat)UnitSize * (1 << (MaxLevel - n.Level & 31)), half = size * 0.49993896484375f, scale = (size + size) * (1 / 8192f), back = (GameFloat)2f / (scale * 8192f);
        var o = Origin; GameFloat x = o.X - half + scale * (n.X << 12), y = o.Y - half + scale * (n.Y << 12), z = o.Z - half + scale * (n.Z << 12);
        return new(new(x, y, z), scale, new(-0.5f - x * back, -0.5f - y * back, -0.5f - z * back), back);
    }

    /// <summary>The vertices of a page. They come first in it, up to where the indices are.</summary>
    public static ReadOnlySpan<CaveVertex> GetVertices(CavePage page) => MemoryMarshal.Cast<byte, CaveVertex>(page.Data.Span);

    /// <summary>The indices of a submesh, of the vertices of its page.</summary>
    public static ReadOnlySpan<ushort> GetIndices(CavePage page, CaveSubmesh mesh)
    {
        var all = MemoryMarshal.Cast<byte, ushort>(page.Data.Span);
        if (mesh.FirstIndex < 0 || mesh.TriangleCount < 0 || mesh.FirstIndex + 3L * mesh.TriangleCount > all.Length) throw new ResourceLoadException("Broken cave: a submesh ends outside of its page");
        return all.Slice(mesh.FirstIndex, mesh.IndexCount);
    }
}
