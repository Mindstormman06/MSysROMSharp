using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Hashing;

/// <summary>sead::Murmur2::calcStringHash64: MurmurHash64A of the UTF-8 bytes with the seed the exe uses for class names and map keys.</summary>
public static class Murmur64
{
    private const ulong M = 0xC6A4A7935BD1E995, Seed = 0xA9F63E6017234875;

    /// <summary>With another seed. Baked light has 0.</summary>
    public static ulong Hash(string s, ulong seed) => Hash(Encoding.UTF8.GetBytes(s), seed);

    public static ulong Hash(string s) => Hash(Encoding.UTF8.GetBytes(s));

    public static ulong Hash(ReadOnlySpan<byte> data) => Hash(data, Seed);
    public static ulong Hash(ReadOnlySpan<byte> data, ulong seed)
    {
        ulong h = seed ^ unchecked((ulong)data.Length * M);
        for (; data.Length >= 8; data = data[8..])
        {
            ulong k = unchecked(BinaryPrimitives.ReadUInt64LittleEndian(data) * M);
            k ^= k >> 47;
            h = unchecked((h ^ (k * M)) * M);
        }
        if (data.Length > 0)
        {
            ulong tail = 0;
            for (int i = 0; i < data.Length; i++) tail |= (ulong)data[i] << (8 * i);
            h = unchecked((h ^ tail) * M);
        }
        h = unchecked((h ^ (h >> 47)) * M);
        return h ^ (h >> 47);
    }
}
