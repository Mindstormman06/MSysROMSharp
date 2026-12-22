using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.Hashing;

/// <summary>
/// MurmurHash3 (32 bit, seed 0) of the UTF-8 bytes. The exe has it as a constant in each parameter class (virtual function
/// +0x68), and a GameParameterTable is sorted and searched by it.
/// </summary>
public static class Murmur3
{
    public static uint Hash(string s) => Hash(Encoding.UTF8.GetBytes(s));

    public static uint Hash(ReadOnlySpan<byte> data)
    {
        unchecked
        {
            uint h = 0, length = (uint)data.Length;
            for (; data.Length >= 4; data = data[4..])
                h = BitOperations.RotateLeft(h ^ Mix(BinaryPrimitives.ReadUInt32LittleEndian(data)), 13) * 5 + 0xE6546B64;
            uint rest = 0;
            for (int i = 0; i < data.Length; i++) rest |= (uint)data[i] << (8 * i);
            h ^= Mix(rest) ^ length;
            h = (h ^ (h >> 16)) * 0x85EBCA6B;
            h = (h ^ (h >> 13)) * 0xC2B2AE35;
            return h ^ (h >> 16);
        }
        static uint Mix(uint k) => unchecked(BitOperations.RotateLeft(k * 0xCC9E2D51, 15) * 0x1B873593);
    }
}
