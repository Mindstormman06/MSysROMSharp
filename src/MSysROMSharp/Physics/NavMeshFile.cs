using MSysROMSharp.Banc;

namespace MSysROMSharp.Physics;

/// <summary>Where characters can walk (.bphnm), as phive::NavMeshResource::doCreate_ (0x71024a72ec) loads it.</summary>
public sealed class NavMeshFile
{
    /// <summary>Null if the game loads nothing.</summary>
    public HavokFile? Havok { get; }
    /// <summary>The faces and edges: a hkaiNavMesh. The game makes no nav mesh of a file without it, a <see cref="ClusterGraph"/>, or a <see cref="Transform"/>.</summary>
    public HavokValue? NavMesh { get; }
    /// <summary>The rough graph over the faces: a hkaiClusterGraph.</summary>
    public HavokValue? ClusterGraph { get; }
    /// <summary>The number of the section, by which the nav meshes of neighbours name each other.</summary>
    public uint? SectionUid { get; }
    /// <summary>Where the nav mesh is in the world.</summary>
    public Matrix34? Transform { get; }
    /// <summary>
    /// Hashes of objects of the map. phive::NavMesh::initialize (0x710107d470) makes a switch for each, by its number in this list,
    /// unless there are more than 0xffff.
    /// </summary>
    public IReadOnlyList<ulong> ActorHashes { get; } = [];
    /// <summary>Why nothing was loaded.</summary>
    public string? Error { get; }

    /// <exception cref="ResourceLoadException">The file ends early.</exception>
    public NavMeshFile(ReadOnlyMemory<byte> data)
    {
        var h = new PhiveHeader(data);
        if (!h.IsVersion1 || !h.IsLittleEndian) { Error = "This is no nav mesh file"; return; }
        Havok = HavokFile.TryLoad(h.Havok(h.U32(0xc), h.U32(0x18)), out string? error);
        if (Havok?.RootAs("hkRootLevelContainer") == null) { Error = error ?? $"{Havok?.Root?.Type.ToString() ?? "Nothing"} is no hkRootLevelContainer"; return; }
        NavMesh = Havok.Variant("hkaiNavMesh"); ClusterGraph = Havok.Variant("hkaiClusterGraph");
        uint at = h.U32(0x10), size = h.U32(0x20);
        if (unchecked(h.U32(0x1c) + at) <= data.Length) { SectionUid = h.U32(checked((int)at)); Transform = h.Table<Matrix34>(at + 4, 1)[0]; }
        if (size > 7) ActorHashes = h.Table<ulong>(h.U32(0x14), (int)(size >> 3));
    }
}
