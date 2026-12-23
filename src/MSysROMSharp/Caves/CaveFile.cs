using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MSysROMSharp.Banc;

namespace MSysROMSharp.Caves;

/// <summary>How the pages of a cave are packed.</summary>
public enum CavePacking
{
    /// <summary>The cave has no files for its pages. The game would read a third kind of mesh behind the header here, but it has no such caves.</summary>
    Embedded = 0,
    None = 2,
    Zstd = 3,
    /// <summary>nn::mc, as in .mc (only for <see cref="CaveChunks"/>).</summary>
    MeshCodec = 5
}

/// <summary>A cell of the octree of a cave: its place, counted in cells of its level. A level has cells of half the size of the one before.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CaveNode(ushort X, ushort Y, ushort Z, ushort Level);

/// <summary>From <paramref name="Begin"/> up to and without <paramref name="End"/>. Empty if it isn't less.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CaveRange(int Begin, int End)
{
    public int Count => Math.Max(0, End - Begin);
}

/// <summary>Pages, by their place in the list of pages: from <paramref name="Begin"/> up to and without <paramref name="End"/>.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CavePageRange(ushort Begin, ushort End);

[StructLayout(LayoutKind.Sequential)]
public readonly record struct CaveBox(Vector3 Min, Vector3 Max);

/// <summary>A page of a mesh: a file of its own that is loaded when its nodes come near. <paramref name="Index"/>: the number in the name of the file.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CavePageInfo(int Size, int Index);

/// <summary>
/// A cave (.crbin, "cave017"): the tree of its cells and where their meshes are. The meshes are in pages, each a file of its own. Read as game::cave::ResourceHandle::setResource (0x7101376ab4)
/// and the check after it (0x7101376c70) do. Everything is a view of the file, as in the game.
/// </summary>
public sealed class CaveFile
{
    internal const int HeaderSize = 0x1dc;
    public string Path { get; }
    public ReadOnlyMemory<byte> Data { get; }
    public CavePacking Packing => (CavePacking)Int(0xc);
    /// <summary>What the folder of the pages is named after, along with the path.</summary>
    public uint Hash => (uint)Int(0x10);
    /// <summary>The matrix the cave was made with. A cave that stands there needs no other (0x71008f95fc).</summary>
    public Matrix34 Transform => MemoryMarshal.Read<Matrix34>(Data.Span[0x14..]);
    /// <summary>The usual mesh of a cave; null if there is none.</summary>
    public CaveChunks? Chunks { get; }
    /// <summary>The mesh of the Depths, of patches with textures; null if there is none.</summary>
    public CaveQuads? Quads { get; }
    /// <summary>The folder of the pages (0x71012160dc).</summary>
    public string PageFolder => $"{Path}.{Hash:x8}";

    /// <param name="path">The path of the file in the romfs. The paths of its pages come from it.</param>
    /// <param name="data">What is in it.</param>
    public CaveFile(string path, ReadOnlyMemory<byte> data)
    {
        Path = path; Data = data; var d = data.Span;
        if (d.Length < HeaderSize || !d[..8].SequenceEqual("cave017\0"u8) || Int(8) > d.Length) throw new ResourceLoadException("Not a cave (cave017), or cut off");
        if (Int(8) <= 0) throw new ResourceLoadException("Broken cave: it has no size");
        if (!Check()) throw new ResourceLoadException("Broken cave: a page, or something in a page, is not there");
        if (Int(0x6c) != 0) Chunks = new(this);
        if (Int(0xf8) > 0) Quads = new(this);
    }

    internal int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(Data.Span[at..]);
    internal float Float(int at) => BinaryPrimitives.ReadSingleLittleEndian(Data.Span[at..]);
    internal Vector3 Vector(int at) => new(Float(at), Float(at + 4), Float(at + 8));
    /// <summary>A list: the header has where it begins and how many it has.</summary>
    internal ReadOnlySpan<T> List<T>(int at) where T : unmanaged => List<T>(at, Int(at + 4));
    internal ReadOnlySpan<T> List<T>(int at, int count) where T : unmanaged
    {
        if (count <= 0) return default;
        long begin = (uint)Int(at), size = (long)count * Unsafe.SizeOf<T>();
        if (begin + size > Data.Length) throw new ResourceLoadException($"Broken cave: the list at 0x{at:x} ends outside of the file");
        return MemoryMarshal.Cast<byte, T>(Data.Span.Slice((int)begin, (int)size));
    }

    /// <summary>
    /// 0x7101376c70. Pages have one of two sizes, and no number below the highest may be missing. The rest of it is about a third kind of mesh, which no cave of the game has: all that it names has to
    /// be there.
    /// </summary>
    private bool Check()
    {
        bool ok = true; var pages = List<CavePageInfo>(0x5c); Span<uint> seen = stackalloc uint[16], most = stackalloc uint[2]; seen.Clear(); most.Clear();
        foreach (var p in pages)
        {
            int kind = p.Size == 0x10000 ? 0 : p.Size == 0x400 ? 1 : -1; uint i = (uint)p.Index; if (kind < 0) { ok = false; continue; }
            most[kind] = Math.Max(most[kind], i); if (i < 0x100) seen[kind * 8 + (int)(i >> 5)] |= 1u << (int)(i & 31);
        }
        for (int k = 0; k < 2; k++) ok &= Complete(seen.Slice(k * 8, 8), most[k]);
        var shapes = List<Shape>(0x4c); uint vertexCount = (uint)Int(0x48), shapeCount = (uint)Int(0x50);
        for (int s = 0; s < shapes.Length; s++)
        {
            var b = MemoryMarshal.AsBytes(shapes.Slice(s, 1)); var h = MemoryMarshal.Cast<byte, ushort>(b); int n = Math.Max(b[0x10], b[0x11]);
            if (n != 0xff && n >= 9) { ok = false; continue; }
            for (int i = 0; n != 0xff && i < n; i++) ok &= h[10 + 2 * i] < pages.Length && h[11 + 2 * i] < (uint)pages[h[10 + 2 * i]].Size;
            for (int i = 0; i < 4; i++) ok &= h[i] < vertexCount && h[4 + i] < shapeCount;
        }
        foreach (var e in List<CaveNode>(0x54)) ok &= e.Y < shapeCount && e.Z < shapeCount && e.Level < shapeCount;
        seen.Clear(); uint top = 0;
        foreach (var p in List<CavePageInfo>(0xa8))
        {
            if (p.Size is not (0x100000 or 0x10000)) { ok = false; continue; }
            uint i = (uint)p.Index; top = Math.Max(top, i); if (i < 0x100) seen[(int)(i >> 5)] |= 1u << (int)(i & 31);
        }
        return ok & Complete(seen[..8], top);

        // the highest itself isn't looked at
        static bool Complete(ReadOnlySpan<uint> seen, uint most)
        {
            if ((int)most <= 0) return true;
            for (int i = 0; i < Math.Min(most, 0x100u); i++) if ((seen[i >> 5] >> (i & 31) & 1) == 0) return false;
            return true;
        }
    }

    /// <summary>Of the mesh that no cave has.</summary>
    [InlineArray(0x50)]
    private struct Shape { private byte _0; }
}
