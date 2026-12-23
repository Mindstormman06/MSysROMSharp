using System.Buffers.Binary;
using MSysROMSharp.Compression.MeshCodec;

namespace MSysROMSharp.Caves;

/// <summary>A page of a cave (.chunk or .quad), unpacked as game::cave does it, inside of tera::ImageResourceMgr::loadResource (0x7100c235a4).</summary>
public sealed class CavePage
{
    /// <summary>What goes to the graphics chip: vertices, indices, and for .quad textures. What the file leaves open is 0; the game has there what was in memory.</summary>
    public ReadOnlyMemory<byte> Data { get; }
    /// <summary>The hash of the file. The game doesn't look at it.</summary>
    public uint Hash { get; }
    /// <summary>False if the packed data is broken. The game doesn't notice that: <see cref="Data"/> has what came before the broken place.</summary>
    public bool IsComplete { get; }

    private CavePage(byte[] data, uint hash, bool complete) => (Data, Hash, IsComplete) = (data, hash, complete);

    /// <summary>A page of <see cref="CaveFile.Chunks"/>: "<see cref="CaveFile.PageFolder"/>/000000.chunk".</summary>
    public static string GetChunkPath(CaveFile cave, CavePageInfo page) => $"{cave.PageFolder}/{page.Index:d6}.chunk";
    /// <summary>A page of <see cref="CaveFile.Quads"/>: "<see cref="CaveFile.PageFolder"/>/000000.quad".</summary>
    public static string GetQuadPath(CaveFile cave, CavePageInfo page) => $"{cave.PageFolder}/{page.Index:d6}.quad";

    public static CavePage Read(CavePacking packing, ReadOnlySpan<byte> file)
    {
        if (file.Length < 4) throw new ResourceLoadException("Cave page: cut off");
        uint hash = BinaryPrimitives.ReadUInt32LittleEndian(file);
        switch (packing)
        {
            // 0x71026963f8, 0x7102696978
            case CavePacking.None:
            {
                var data = Room((uint)(file.Length - 4)); file[4..].CopyTo(data); return new(data, hash, true);
            }
            // 0x7101382e84, 0x71013864e0
            case CavePacking.Zstd:
            {
                var data = Room(McMachine.GetImageSize(file[4..]) is { } n ? (uint)n : 0); using var work = new McMachine.TxtgMemory();
                return new(data, hash, McMachine.DecodeImage(file[4..], data, work));
            }
            // game::cave::ChunkedMeshMgr::decompressMeshCodec (0x7100f8c1e0)
            case CavePacking.MeshCodec:
            {
                if (file.Length < 0x14) throw new ResourceLoadException("Cave page: cut off");
                uint Word(ReadOnlySpan<byte> f, int at) => BinaryPrimitives.ReadUInt32LittleEndian(f[at..]);
                var data = Room(Word(file, 0xc)); int result = McMachine.DecodeCavePage(file[0x14..], data, Word(file, 4), Word(file, 8), Word(file, 0x10)); return new(data, hash, result == 0);
            }
            default: throw new ResourceLoadException($"A cave whose pages are packed with {(int)packing} has no files for them");
        }

        // it is given to the loader, which wants from 1 to 0x10000000 bytes
        static byte[] Room(uint size) => size - 1 < 0x10000000 ? new byte[size] : throw new ResourceLoadException("Cave page: the file does not have the size of the page");
    }
}
