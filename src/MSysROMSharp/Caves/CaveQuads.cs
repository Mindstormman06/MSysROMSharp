using System.Runtime.InteropServices;

namespace MSysROMSharp.Caves;

/// <summary>Patches of a node that are drawn at once.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CaveQuad(ushort PageBits, ushort VertexBits, ushort PatchCount)
{
    /// <summary>The place of its page in the list of pages.</summary>
    public int Page => PageBits & 0x1fff;
    /// <summary>Which of the game's settings to draw with it has.</summary>
    public int Kind => PageBits >> 13;
    /// <summary>What is added to the indices.</summary>
    public int FirstVertex => VertexBits << 10;
}

/// <summary>Where a node is, and how fine: more than one level of nodes shares a cell and its pages (game::cave::SetupQuadStreams, 0x7100900120).</summary>
/// <param name="X">The cell that the vertices are counted in.</param>
/// <param name="Y">Its place in Y.</param>
/// <param name="Z">Its place in Z.</param>
/// <param name="Coarser">How many levels of cells there are below that of the cell.</param>
/// <param name="Detail">How many times the patches are divided: 0 for two triangles a patch, 1 for eight, 2 for 32.</param>
/// <param name="Finer">How many more times they could be.</param>
/// <param name="Scale">The size of a step of a vertex.</param>
public readonly record struct CaveQuadCell(int X, int Y, int Z, int Coarser, int Detail, int Finer, float Scale);

/// <summary>What a page has: where its parts begin.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct CaveQuadPageLayout
{
    /// <summary>The size of a page that is laid out this way.</summary>
    public readonly int Size;
    public readonly int Value1, Value2;
    public readonly int TextureWidth, TextureHeight;
    private fixed int _streams[3];
    private readonly int _last;
    private fixed int _indices[3];
    /// <summary>Where the texture of the normals (cave_qm_normals) is.</summary>
    public readonly int NormalTexture;
    /// <summary>Where the texture of the material weights and the ambient occlusion (cave_qm_material_weights_ao) is.</summary>
    public readonly int MaterialTexture;

    /// <summary>Where one of the three streams of vertices begins.</summary>
    public readonly int GetStream(int i) { ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)i, 2u); return _streams[i]; }
    /// <summary>Where the indices for a <see cref="CaveQuadCell.Detail"/> begin; below 0 if the page has none.</summary>
    internal readonly int GetIndices(int detail, int levels) => detail == levels - 1 ? _last : detail is >= 0 and < 3 ? _indices[detail] : -1;
}

/// <summary>
/// The mesh of the Depths (game::cave::QuadMeshMgr): an octree of patches. Unlike those of <see cref="CaveChunks"/>, its pages have textures for the normals and the materials.
/// </summary>
public sealed class CaveQuads
{
    private readonly CaveFile _f;
    internal CaveQuads(CaveFile f) => _f = f;

    /// <summary>How many levels of nodes have cells of their own.</summary>
    public int CellLevels => _f.Int(0xe4);
    /// <summary>How finely patches can be divided.</summary>
    public int DetailLevels => _f.Int(0xe8);
    /// <summary>The first nodes have no parents.</summary>
    public int RootCount => _f.Int(0xec);
    /// <summary>The pages that are always loaded.</summary>
    public CavePageRange RootPages => MemoryMarshal.Read<CavePageRange>(_f.Data.Span[0xf0..]);

    public ReadOnlySpan<CaveNode> Nodes => _f.List<CaveNode>(0xf4);
    /// <summary>For each node its children, as nodes.</summary>
    public ReadOnlySpan<CaveRange> Children => _f.List<CaveRange>(0xfc);
    /// <summary>For each node its place in a table that the game keeps for each cave it draws. What is there goes to the shader.</summary>
    public ReadOnlySpan<byte> ShaderIndices => _f.List<byte>(0x10c);
    /// <summary>For each node the pages of its own patches.</summary>
    public ReadOnlySpan<CavePageRange> NodePages => _f.List<CavePageRange>(0x114);
    /// <summary>For each node the pages that its children need.</summary>
    public ReadOnlySpan<CavePageRange> ChildPages => _f.List<CavePageRange>(0x11c);
    /// <summary>For each node what its patches fill.</summary>
    public ReadOnlySpan<CaveBox> Boxes => _f.List<CaveBox>(0x124);
    public ReadOnlySpan<CaveQuad> Quads => _f.List<CaveQuad>(0x12c);
    public ReadOnlySpan<CavePageInfo> Pages => _f.List<CavePageInfo>(0x134);
    /// <summary>The first cell of the first level.</summary>
    public CaveBox FirstCell => MemoryMarshal.Read<CaveBox>(_f.Data.Span[0x13c..]);
    public CaveBox Bounds => MemoryMarshal.Read<CaveBox>(_f.Data.Span[0x154..]);

    /// <summary>The patches of a node.</summary>
    public ReadOnlySpan<CaveQuad> GetQuads(int node)
    {
        var r = _f.List<CaveRange>(0x104)[node]; int first = r.Begin & 0xfffffff; if (first >= r.End) return default;
        var all = Quads; return r.End <= all.Length ? all[first..r.End] : throw new ResourceLoadException("Broken cave: a node has patches that are not there");
    }

    public CaveQuadCell GetCell(CaveNode n)
    {
        int cells = CellLevels, level = n.Level, top = level >= cells ? cells - 1 : level, detail = level - top, shift = level >= cells ? level - cells + 1 : 0, steps = DetailLevels + (cells - 1) - 1;
        GameFloat size = ((GameFloat)_f.Float(0x148) - _f.Float(0x13c)) / (GameFloat)(1 << (steps & 31)) * (1 << (steps - (level - shift & 0xffff) & 31));
        return new(n.X >> (shift & 31), n.Y >> (shift & 31), n.Z >> (shift & 31), cells - 1 - top, detail, DetailLevels - 1 - detail, size * (1 / 262144f));
    }

    /// <summary>How many indices patches have. The indices are the same for all.</summary>
    public static int GetIndexCount(CaveQuad quad, int detail) => (6 << (detail & 31) << (detail & 31)) * quad.PatchCount;

    /// <summary>How the pages of a size are laid out, or null.</summary>
    public CaveQuadPageLayout? GetPageLayout(int size)
    {
        var both = MemoryMarshal.Cast<byte, CaveQuadPageLayout>(_f.Data.Span.Slice(0x16c, 0x70));
        foreach (var l in both) if (l.Size == size) return l;
        return null;
    }

    /// <summary>Where the indices for a <see cref="CaveQuadCell.Detail"/> begin in a page; below 0 if it has none.</summary>
    public int GetIndexOffset(CaveQuadPageLayout layout, int detail) => layout.GetIndices(detail, DetailLevels);
}
