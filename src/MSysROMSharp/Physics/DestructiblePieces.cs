using MSysROMSharp.IO;

namespace MSysROMSharp.Physics;

/// <summary>A walkway that opens once pieces are gone.</summary>
/// <param name="Body">Which navigation mesh body of the actor.</param>
/// <param name="PieceCount">How many pieces have to go first.</param>
public readonly record struct DestructibleNavMesh(uint Body, uint PieceCount);

/// <summary>A piece of an object that breaks up.</summary>
/// <param name="Neighbours">The pieces that it touches.</param>
/// <param name="IsFixed">It holds on its own. Pieces that no fixed one is joined to any more fall down.</param>
/// <param name="NavMeshBodies">The navigation mesh bodies that wait for this piece to go.</param>
public sealed record DestructiblePiece(IReadOnlyList<uint> Neighbours, bool IsFixed, IReadOnlyList<uint> NavMeshBodies);

/// <summary>
/// "Game/DestructiblePiece/NAME.dpi": how the pieces of an object that breaks up hold together (game::component::Destructible::loadDestructiblePieceInfo 0x71012819e8).
/// The game only uses it if it has as many pieces as the shape of the object.
/// </summary>
public sealed class DestructiblePieceFile
{
    public DestructiblePieceFile(ReadOnlyMemory<byte> data)
    {
        var d = new FileData(data, "destructible piece file"); long at = 4; uint count = d.U32(0); if (count > d.Length / 4) throw d.Broken();
        var pieces = new DestructiblePiece[count];
        for (int i = 0; i < pieces.Length; i++) { var near = List(); bool isFixed = d.U32(at) == 1; at += 4; pieces[i] = new(near, isFixed, List()); }
        Pieces = pieces; uint bodies = at < d.Length ? d.U32(at) : 0; at += 4; if (bodies > d.Length / 8) throw d.Broken();
        var list = new DestructibleNavMesh[bodies]; for (int i = 0; i < list.Length; i++, at += 8) list[i] = new(d.U32(at), d.U32(at + 4)); NavMeshes = list;

        uint[] List() { uint n = d.U32(at); at += 4; if (n > d.Length / 4) throw d.Broken(); var l = new uint[n]; for (int i = 0; i < l.Length; i++, at += 4) l[i] = d.U32(at); return l; }
    }
    public IReadOnlyList<DestructiblePiece> Pieces { get; }
    /// <summary>Only used for an actor whose navigation mesh is cut while the game runs.</summary>
    public IReadOnlyList<DestructibleNavMesh> NavMeshes { get; }
}
