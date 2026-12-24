using System.Text;
using MSysROMSharp.IO;

namespace MSysROMSharp.Audio;

/// <summary>
/// A list of sounds by the hashes of their names (.blal; aal::LoopAssetListReader 0x7100f2a8f4). The exe can take one that says which sounds are loops, but the romfs has none. The only file
/// of the kind is Sound/Debug/SendPlayReportAssetList.blal in Pack/Bootup.Nin_NX_NVN.pack, and the exe has no name for that one.
/// </summary>
public sealed class SoundNameList
{
    /// <summary>The CRC32 of each name, in rising order.</summary>
    public IReadOnlyList<uint> Hashes { get; }

    public SoundNameList(ReadOnlyMemory<byte> data)
    {
        var f = new FileData(data, "list of sounds"); if (f.U32(0) != 0x4c414c42 || f.U8(4) != 0xff || f.U8(5) != 0xfe) throw f.Broken("not BLAL");
        var h = new uint[Math.Max(f.I32(8), 0)]; for (int i = 0; i < h.Length; i++) h[i] = f.U32(12 + 4L * i); Hashes = h;
    }

    /// <summary>If a sound is in the list (0x71007d00c0).</summary>
    public bool Contains(string name)
    {
        uint hash = Hashing.Crc32.Compute(Encoding.UTF8.GetBytes(name)); int low = 0, high = Hashes.Count; while (low < high) { int m = (low + high) >> 1; if (Hashes[m] == hash) return true; if (Hashes[m] < hash) low = m + 1; else high = m; }
        return false;
    }
}
