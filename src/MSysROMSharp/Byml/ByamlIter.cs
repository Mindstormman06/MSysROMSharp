using System.Text;
using MSysROMSharp.IO;

namespace MSysROMSharp.Byml;

/// <summary>
/// A raw BYML item as the engine passes it around ({u32 value, u8 type}, ByamlData). For containers
/// and 64-bit/binary/string-offset types, <see cref="Value"/> is a file offset or index.
/// </summary>
public readonly record struct ByamlData(uint Value, byte Type)
{
    public ByamlNodeType NodeType => (ByamlNodeType)Type;
}

/// <summary>
/// Port of <c>byaml::ByamlIter</c> (TotK 1.2.1): a {document, offset/value, type} triple with the
/// engine's exact accessors and failure behaviour. Every getter mirrors one engine function and
/// keeps its type rules (e.g. <see cref="TryGetS32ByKey"/> accepts only 0xD1, and
/// <see cref="TryGetU32ByKey"/> accepts 0xD3 or a non-negative 0xD1).
///
/// Main functions mirrored (addresses in 1.2.1):
/// ctor 0x7100dd5a20, getArrayElementByIndex 0x71006fe65c, ByamlHashIter::getElementByIndex 0x7101435938,
/// remapArrayIndex 0x71006fe970, tryGetIterByIndex 0x71007e4348, getItemByKey 0x71007ae5ec,
/// getDictItemAndKeyByIndex 0x7100874c10, getFloatByIndex 0x71007fbc94, getArrayBoolByIndex 0x7100c4164c.
/// </summary>
public readonly struct ByamlIter
{
    private readonly ByamlDocument? _doc;

    /// <summary>For containers: node offset. For a value item: the raw 32-bit value.</summary>
    public uint Offset { get; }
    public byte Type { get; }
    public ByamlDocument? Document => _doc;
    public ByamlNodeType NodeType => (ByamlNodeType)Type;

    /// <summary>
    /// Root iterator (ByamlIter(const u8*)). A root offset of 0 gives an empty iterator. If the root
    /// node is not a container, the engine keeps that type byte and replaces the offset with the u32
    /// at root + 4. That quirk is reproduced here.
    /// </summary>
    public ByamlIter(ByamlDocument doc)
    {
        _doc = doc;
        Offset = 0;
        Type = 0;
        uint root = doc.RootOffset;
        if (root == 0) return;
        Offset = root;
        Type = doc.Span[(int)root];
        if (!ByamlNodeTypeInfo.IsContainer(Type) && Type != 0)
            Offset = doc.U32((int)root + 4);
    }

    public ByamlIter(ByamlDocument doc, uint offset, byte type)
    {
        _doc = doc;
        Offset = offset;
        Type = type;
    }

    public ByamlIter(ByamlDocument doc, ByamlData data) : this(doc, data.Value, data.Type) { }

    /// <summary>isValid: the iterator points at a document.</summary>
    public bool IsValid => _doc != null;
    public bool IsContainerNode => _doc != null && ByamlNodeTypeInfo.IsContainer(Type);
    /// <summary>isDictionary: 0xC1, 0xC4 or a hash dictionary.</summary>
    public bool IsDictionary => _doc != null && (ByamlNodeTypeInfo.IsKeyedDictionary(Type) || ByamlNodeTypeInfo.IsHashDictionary(Type));
    public bool IsArray => _doc != null && ByamlNodeTypeInfo.IsArray(Type);
    public bool IsHashDictionary => _doc != null && ByamlNodeTypeInfo.IsHashDictionary(Type);

    /// <summary>The item this iterator represents, as a ByamlData.</summary>
    public ByamlData AsData => new(Offset, Type);

    /// <summary>getSize: the 24-bit element count for containers, 0 otherwise.</summary>
    public int Size
    {
        get
        {
            if (!IsContainerNode) return 0;
            return _doc!.ContainerHeader((int)Offset).Count;
        }
    }

    // ---------------------------------------------------------------- index access

    /// <summary>
    /// Shared core of all ...ByIndex getters (arrays, keyed dictionaries with remap, hash dictionaries).
    /// Returns false for out-of-range indices or non-container iterators.
    /// </summary>
    public bool TryGetDataByIndex(int index, out ByamlData data)
    {
        data = default;
        if (_doc == null || index < 0) return false;
        var doc = _doc;
        int node = (int)Offset;
        byte t = Type;

        if (ByamlNodeTypeInfo.IsArray(t))
        {
            var (nodeType, count) = doc.ContainerHeader(node);
            if (index >= count) return false;
            byte elemType = doc.Span[node + (nodeType == 0xC8 ? 4 : index + 4)];
            uint value = nodeType == 0xC8
                ? doc.U32(node + index * 4 + 8)
                : doc.U32(node + (int)(((uint)count + 7) & 0x1FFFFFC) + index * 4);
            data = new ByamlData(value, elemType);
            return true;
        }

        if (t is 0xC1 or 0xC4)
        {
            var (nodeType, count) = doc.ContainerHeader(node);
            if (index >= count) return false;
            int i = nodeType == 0xC4 ? RemapArrayIndex(node + (count << 3 | 4), count, index) : index;
            var (_, type) = doc.DictEntryHeader(node + 4 + i * 8);
            data = new ByamlData(doc.U32(node + 8 + i * 8), type);
            return true;
        }

        if (ByamlNodeTypeInfo.IsHashDictionary(t))
            return TryGetHashElement(index, out data, out _);

        return false;
    }

    /// <summary>ByamlHashIter::getElementByIndex, also returning the key's offset.</summary>
    private bool TryGetHashElement(int index, out ByamlData data, out int keyOffset)
    {
        data = default;
        keyOffset = 0;
        var doc = _doc!;
        int node = (int)Offset;
        var (nodeType, count) = doc.ContainerHeader(node);
        if (index < 0 || index >= count) return false;
        int width = (nodeType & 0xF) * 4 + 4;
        int i = index;
        if ((nodeType & 0xF0) == 0x30)
            i = RemapArrayIndex(node + (int)(((uint)((width + 5) * count) + 7) & 0xFFFFFFFC), count, index);
        byte type = doc.Span[node + i + count * (width + 4) + 4];
        keyOffset = node + 4 + i * (width + 4);
        uint value = doc.U32(keyOffset + width);
        data = new ByamlData(value, type);
        return true;
    }

    /// <summary>remapArrayIndex: element width u8 / u16 / u32 by count (&lt; 0x100 / &lt; 0x10000 / else).</summary>
    private int RemapArrayIndex(int tableOffset, int count, int index)
    {
        var doc = _doc!;
        var s = doc.Span;
        if (count < 0x100) return s[tableOffset + index];
        if (count < 0x10000) return Endian.U16(s, tableOffset + index * 2, doc.BigEndian);
        return (int)doc.U32(tableOffset + index * 4);
    }

    /// <summary>tryGetIterByIndex.</summary>
    public bool TryGetIterByIndex(int index, out ByamlIter iter)
    {
        if (TryGetDataByIndex(index, out var d)) { iter = new ByamlIter(_doc!, d); return true; }
        iter = default;
        return false;
    }

    public ByamlIter GetIterByIndex(int index) => TryGetIterByIndex(index, out var it) ? it : default;

    /// <summary>
    /// getDictItemAndKeyByIndex, engine-exact. Only 0xC1/0xC4 dictionaries return a key (arrays and
    /// hash dictionaries fail). QUIRK: for 0xC4 the value comes from entry remap[index] but the
    /// key comes from the un-remapped entry index, so the key and value can belong to different
    /// entries. Use <see cref="TryGetKeyAndDataByIndexConsistent"/> when you need matching pairs.
    /// </summary>
    public bool TryGetDictItemAndKeyByIndex(int index, out ByamlData data, out string key)
    {
        key = "";
        if (!TryGetDataByIndex(index, out data)) return false;
        if (Type is not (0xC1 or 0xC4)) return false;
        var doc = _doc!;
        if (doc.KeyTableOffset == 0) return false;
        var (keyIndex, _) = doc.DictEntryHeader((int)Offset + 4 + index * 8);
        key = doc.GetKey(keyIndex);
        return true;
    }

    /// <summary>
    /// Iteration-order (index) key/value pair where the key always matches the value. For 0xC4 this
    /// uses remap[index] for both. For hash dictionaries the "key" is the raw hash bytes in hex.
    /// This is a library helper, not an engine function.
    /// </summary>
    public bool TryGetKeyAndDataByIndexConsistent(int index, out ByamlData data, out string key)
    {
        key = "";
        data = default;
        if (_doc == null) return false;
        var doc = _doc;
        int node = (int)Offset;
        if (Type is 0xC1 or 0xC4)
        {
            var (nodeType, count) = doc.ContainerHeader(node);
            if (index < 0 || index >= count) return false;
            int i = nodeType == 0xC4 ? RemapArrayIndex(node + (count << 3 | 4), count, index) : index;
            var (keyIndex, type) = doc.DictEntryHeader(node + 4 + i * 8);
            data = new ByamlData(doc.U32(node + 8 + i * 8), type);
            key = doc.GetKey(keyIndex);
            return true;
        }
        if (ByamlNodeTypeInfo.IsHashDictionary(Type))
        {
            if (!TryGetHashElement(index, out data, out int keyOff)) return false;
            int width = (Type & 0xF) * 4 + 4;
            key = Convert.ToHexString(doc.Span.Slice(keyOff, width));
            return true;
        }
        return false;
    }

    /// <summary>Raw hash key bytes for a hash-dictionary element (iteration order).</summary>
    public bool TryGetHashKeyByIndex(int index, out ReadOnlyMemory<byte> hashKey, out ByamlData data)
    {
        hashKey = default;
        data = default;
        if (!IsHashDictionary) return false;
        if (!TryGetHashElement(index, out data, out int keyOff)) return false;
        int width = (Type & 0xF) * 4 + 4;
        hashKey = _doc!.Data.Slice(keyOff, width);
        return true;
    }

    // ---------------------------------------------------------------- key access

    /// <summary>
    /// getItemByKey: binary search with strcmp(query, key) over the key-sorted entries. Only valid on
    /// 0xC1/0xC4 dictionaries (hash dictionaries and arrays always fail). No remap is applied.
    /// </summary>
    public bool TryGetDataByKey(string key, out ByamlData data)
    {
        data = default;
        if (_doc == null || Type is not (0xC1 or 0xC4)) return false;
        var doc = _doc;
        if (doc.KeyTableOffset == 0) return false;
        byte[] q = Encoding.UTF8.GetBytes(key);
        int node = (int)Offset;
        int count = doc.ContainerHeader(node).Count;
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            int entry = node + 4 + mid * 8;
            var (keyIndex, type) = doc.DictEntryHeader(entry);
            int cmp = CString.StrCmp(q, doc.KeyBytes(keyIndex));
            if (cmp == 0)
            {
                data = new ByamlData(doc.U32(entry + 4), type);
                return true;
            }
            if (cmp > 0) lo = mid + 1; else hi = mid;
        }
        return false;
    }

    /// <summary>tryGetIterByKey.</summary>
    public bool TryGetIterByKey(string key, out ByamlIter iter)
    {
        if (TryGetDataByKey(key, out var d)) { iter = new ByamlIter(_doc!, d); return true; }
        iter = default;
        return false;
    }

    /// <summary>getIterByKey: an invalid (default) iterator when absent.</summary>
    public ByamlIter GetIterByKey(string key) => TryGetIterByKey(key, out var it) ? it : default;

    public ByamlIter this[string key] => GetIterByKey(key);
    public ByamlIter this[int index] => GetIterByIndex(index);

    public bool IsExistKey(string key) => TryGetDataByKey(key, out _);

    // ---------------------------------------------------------------- typed conversion (engine rules)

    public static bool TryGetBool(ByamlData d, out bool value)
    {
        value = d.Type == 0xD0 && d.Value != 0;
        return d.Type == 0xD0;
    }

    /// <summary>S32: 0xD1 only.</summary>
    public static bool TryGetS32(ByamlData d, out int value)
    {
        value = d.Type == 0xD1 ? unchecked((int)d.Value) : 0;
        return d.Type == 0xD1;
    }

    /// <summary>U32: 0xD3, or 0xD1 when it is non-negative.</summary>
    public static bool TryGetU32(ByamlData d, out uint value)
    {
        value = 0;
        if (d.Type == 0xD3) { value = d.Value; return true; }
        if (d.Type == 0xD1 && (int)d.Value >= 0) { value = d.Value; return true; }
        return false;
    }

    /// <summary>Float: 0xD2 only (no int → float promotion).</summary>
    public static bool TryGetFloat(ByamlData d, out float value)
    {
        value = d.Type == 0xD2 ? BitConverter.UInt32BitsToSingle(d.Value) : 0f;
        return d.Type == 0xD2;
    }

    /// <summary>
    /// S64: 0xD1 (sign-extended), 0xD3, 0xD4 (64-bit at offset). Library extension: the TotK 1.2.1 exe
    /// has no signed 64-bit ByamlIter getter (only tryGetU64ByKey / tryGetUInt64ByIndex).
    /// </summary>
    public bool TryGetS64(ByamlData d, out long value)
    {
        value = 0;
        switch (d.Type)
        {
            case 0xD1: value = unchecked((int)d.Value); return true;
            case 0xD3: value = d.Value; return true;
            case 0xD4: if (_doc == null) return false; value = unchecked((long)_doc.U64((int)d.Value)); return true;
            default: return false;
        }
    }

    /// <summary>
    /// U64, as byaml::ByamlIter::tryGetU64ByKey (0x7100cbc8ec) / tryGetUInt64ByIndex (0x7100c3d630):
    /// 0xD1 if non-negative, 0xD3, 0xD4 if non-negative, 0xD5.
    /// </summary>
    public bool TryGetU64(ByamlData d, out ulong value)
    {
        value = 0;
        switch (d.Type)
        {
            case 0xD1: if ((int)d.Value < 0) return false; value = d.Value; return true;
            case 0xD3: value = d.Value; return true;
            case 0xD4:
            {
                if (_doc == null) return false;
                long v = unchecked((long)_doc.U64((int)d.Value));
                if (v < 0) return false;
                value = (ulong)v; return true;
            }
            case 0xD5: if (_doc == null) return false; value = _doc.U64((int)d.Value); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Double: 0xD6 (64-bit at offset). Library extension: the TotK 1.2.1 exe has no double getter.
    /// Floats are not promoted, matching tryGetFloatByKey (0x7100a8f1b4), which accepts 0xD2 only.
    /// </summary>
    public bool TryGetDouble(ByamlData d, out double value)
    {
        value = 0;
        if (d.Type != 0xD6 || _doc == null) return false;
        value = BitConverter.UInt64BitsToDouble(_doc.U64((int)d.Value));
        return true;
    }

    /// <summary>String: 0xA0, value = string table index.</summary>
    public bool TryGetString(ByamlData d, out string value)
    {
        value = "";
        if (d.Type != 0xA0 || _doc == null || _doc.StringTableOffset == 0) return false;
        value = _doc.GetString((int)d.Value);
        return true;
    }

    /// <summary>Binary: 0xA1 {u32 size, data} or 0xA2 {u32 size, u32 alignment, data}.</summary>
    public bool TryGetBinary(ByamlData d, out ReadOnlyMemory<byte> value, out uint alignment)
    {
        value = default;
        alignment = 0;
        if (_doc == null) return false;
        int off = (int)d.Value;
        if (d.Type == 0xA1)
        {
            int size = (int)_doc.U32(off);
            value = _doc.Data.Slice(off + 4, size);
            return true;
        }
        if (d.Type == 0xA2)
        {
            int size = (int)_doc.U32(off);
            alignment = _doc.U32(off + 4);
            value = _doc.Data.Slice(off + 8, size);
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- convenience (key / index typed)

    public bool TryGetBoolByKey(string key, out bool v) { v = false; return TryGetDataByKey(key, out var d) && TryGetBool(d, out v); }
    public bool TryGetS32ByKey(string key, out int v) { v = 0; return TryGetDataByKey(key, out var d) && TryGetS32(d, out v); }
    public bool TryGetU32ByKey(string key, out uint v) { v = 0; return TryGetDataByKey(key, out var d) && TryGetU32(d, out v); }
    public bool TryGetFloatByKey(string key, out float v) { v = 0; return TryGetDataByKey(key, out var d) && TryGetFloat(d, out v); }
    public bool TryGetS64ByKey(string key, out long v) { v = 0; return TryGetDataByKey(key, out var d) && TryGetS64(d, out v); }
    public bool TryGetU64ByKey(string key, out ulong v) { v = 0; return TryGetDataByKey(key, out var d) && TryGetU64(d, out v); }
    public bool TryGetDoubleByKey(string key, out double v) { v = 0; return TryGetDataByKey(key, out var d) && TryGetDouble(d, out v); }
    public bool TryGetStringByKey(string key, out string v) { v = ""; return TryGetDataByKey(key, out var d) && TryGetString(d, out v); }
    public bool TryGetBinaryByKey(string key, out ReadOnlyMemory<byte> v) { v = default; return TryGetDataByKey(key, out var d) && TryGetBinary(d, out v, out _); }

    public bool TryGetBoolByIndex(int i, out bool v) { v = false; return TryGetDataByIndex(i, out var d) && TryGetBool(d, out v); }
    public bool TryGetS32ByIndex(int i, out int v) { v = 0; return TryGetDataByIndex(i, out var d) && TryGetS32(d, out v); }
    public bool TryGetU32ByIndex(int i, out uint v) { v = 0; return TryGetDataByIndex(i, out var d) && TryGetU32(d, out v); }
    public bool TryGetFloatByIndex(int i, out float v) { v = 0; return TryGetDataByIndex(i, out var d) && TryGetFloat(d, out v); }
    public bool TryGetS64ByIndex(int i, out long v) { v = 0; return TryGetDataByIndex(i, out var d) && TryGetS64(d, out v); }
    public bool TryGetU64ByIndex(int i, out ulong v) { v = 0; return TryGetDataByIndex(i, out var d) && TryGetU64(d, out v); }
    public bool TryGetDoubleByIndex(int i, out double v) { v = 0; return TryGetDataByIndex(i, out var d) && TryGetDouble(d, out v); }
    public bool TryGetStringByIndex(int i, out string v) { v = ""; return TryGetDataByIndex(i, out var d) && TryGetString(d, out v); }

    /// <summary>getStringByIndex: "" on failure (engine returns an empty string, not null).</summary>
    public string GetStringByIndex(int i) => TryGetStringByIndex(i, out var s) ? s : "";

    // ---------------------------------------------------------------- this iterator's own value

    public bool TryGetBool(out bool v) => TryGetBool(AsData, out v);
    public bool TryGetS32(out int v) => TryGetS32(AsData, out v);
    public bool TryGetU32(out uint v) => TryGetU32(AsData, out v);
    public bool TryGetFloat(out float v) => TryGetFloat(AsData, out v);
    public bool TryGetS64(out long v) => TryGetS64(AsData, out v);
    public bool TryGetU64(out ulong v) => TryGetU64(AsData, out v);
    public bool TryGetDouble(out double v) => TryGetDouble(AsData, out v);
    public bool TryGetString(out string v) => TryGetString(AsData, out v);

    public IEnumerable<ByamlIter> Elements()
    {
        int n = Size;
        for (int i = 0; i < n; i++)
            if (TryGetIterByIndex(i, out var it)) yield return it;
    }

    /// <summary>Key/value pairs in index order (consistent pairing; see <see cref="TryGetKeyAndDataByIndexConsistent"/>).</summary>
    public IEnumerable<KeyValuePair<string, ByamlIter>> Pairs()
    {
        int n = Size;
        var doc = _doc;
        for (int i = 0; i < n; i++)
            if (TryGetKeyAndDataByIndexConsistent(i, out var d, out var k))
                yield return new(k, new ByamlIter(doc!, d));
    }

    public override string ToString() => $"ByamlIter(type=0x{Type:X2}, offset=0x{Offset:X})";
}
