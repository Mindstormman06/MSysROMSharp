using System.Text;

namespace MSysROMSharp.Hashing;

/// <summary>
/// The CRC32 the engine uses for RSTB keys and the ares ResourceUnit tree
/// (ARMv8 <c>crc32b</c>, reflected polynomial 0x04C11DB7, init 0xFFFFFFFF, final NOT). That is
/// the standard IEEE/zlib CRC-32. An empty string hashes to 0, not to CRC("") (also 0), so the
/// engine's special case changes nothing.
/// </summary>
public static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    /// <summary>Hashes bytes up to (not including) the first NUL, as the engine's loop does.</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0 || data[0] == 0) return 0;
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            if (b == 0) break;
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return ~crc;
    }

    public static uint Compute(string s) => Compute(Encoding.UTF8.GetBytes(s));
}
