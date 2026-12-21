namespace MSysROMSharp.Byml;

/// <summary>BYML node type bytes the TotK byaml:: reader handles.</summary>
public enum ByamlNodeType : byte
{
    /// <summary>0x20-0x2F: hash dictionary, key width = (type &amp; 0xF) * 4 + 4 bytes.</summary>
    HashDictionary = 0x20,
    /// <summary>0x30-0x3F: hash dictionary with an index remap table after the type bytes.</summary>
    HashDictionaryRemapped = 0x30,

    String = 0xA0,
    Binary = 0xA1,
    /// <summary>Binary with an alignment word: {u32 size, u32 alignment, data}.</summary>
    AlignedBinary = 0xA2,

    Array = 0xC0,
    Dictionary = 0xC1,
    StringTable = 0xC2,
    /// <summary>Dictionary whose entries are key-sorted, plus an index remap table (insertion order).</summary>
    DictionaryRemapped = 0xC4,
    /// <summary>String table variant: offsets are biased by an s64 read at table + offset[0].</summary>
    RelocatedStringTable = 0xC5,
    /// <summary>Mono-typed array: one element-type byte at +4, values from +8.</summary>
    MonoTypedArray = 0xC8,

    Bool = 0xD0,
    Int = 0xD1,
    Float = 0xD2,
    UInt = 0xD3,
    Int64 = 0xD4,
    UInt64 = 0xD5,
    Double = 0xD6,

    Null = 0xFF,
}

public static class ByamlNodeTypeInfo
{
    /// <summary>
    /// The engine's container test (ByamlIter ctor / getSize): 0xC0, 0xC1, 0xC4, 0xC8 (bitmask 0x113
    /// over type - 0xC0) or any 0x20-0x3F hash dictionary.
    /// </summary>
    public static bool IsContainer(byte type)
    {
        uint d = (uint)type - 0xC0;
        return (d <= 8 && ((1u << (int)d) & 0x113u) != 0) || (type & 0xE0) == 0x20;
    }

    public static bool IsHashDictionary(byte type) => (type & 0xE0) == 0x20;
    public static bool IsKeyedDictionary(byte type) => type is 0xC1 or 0xC4;
    public static bool IsArray(byte type) => (type & 0xF7) == 0xC0;

    /// <summary>Types whose 32-bit value is an offset to 8 bytes of data.</summary>
    public static bool Is64Bit(byte type) => type is 0xD4 or 0xD5 or 0xD6;
}
