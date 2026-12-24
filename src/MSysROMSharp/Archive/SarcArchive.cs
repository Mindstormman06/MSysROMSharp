using System.Text;
using MSysROMSharp.IO;

namespace MSysROMSharp.Archive;

/// <summary>
/// sead::SharcArchiveRes, the reader TotK uses for SARC (".pack", ".sarc", ".blarc", ...).
///
/// Validation, from <c>prepareArchive_</c> (0x7102a46758):
/// "SARC", header size u16 == 0x14, BOM (bytes FF FE = little, FE FF = big, anything else is
/// treated as little), version u16 == 0x0100, "SFAT" with header size 0x0C and node count
/// top bits (&gt;&gt;14) == 0, "SFNT" with header size 8, name table start &lt;= data offset.
///
/// Lookup, from <c>convertPathToEntryIDImpl_</c> (0x7102a46bc4): hash = hash * mult + (signed char)c.
/// The engine uses its own bisection over the sorted SFAT, then walks the collision run that
/// starts at <c>index - (attr &gt;&gt; 24) + 1</c>, comparing names. An entry with attr == 0 matches
/// on hash alone. This class reproduces both quirks.
/// </summary>
public sealed class SarcArchive
{
    public readonly record struct Entry(int Index, uint Hash, uint Attributes, string? Name, int DataStart, int DataEnd)
    {
        public int Size => DataEnd - DataStart;
        public bool HasName => Attributes != 0;
    }

    private readonly ReadOnlyMemory<byte> _data;
    private readonly Entry[] _entries;
    private readonly int _nameTable;   // absolute offset of SFNT data
    private readonly int _dataOffset;  // absolute offset of file data

    public bool BigEndian { get; }
    public uint HashMultiplier { get; }
    public IReadOnlyList<Entry> Entries => _entries;
    public int Count => _entries.Length;
    public ReadOnlyMemory<byte> RawData => _data;

    public SarcArchive(ReadOnlyMemory<byte> data)
    {
        _data = data;
        var s = data.Span;
        if (s.Length < 0x14 || !s[..4].SequenceEqual("SARC"u8))
            throw new ResourceLoadException("not a SARC archive");

        // BOM handling exactly as prepareArchive_: bytes[6]=0xFF,[7]=0xFE -> little; [6]=0xFE,[7]=0xFF -> big; else little.
        BigEndian = s[6] == 0xFE && s[7] == 0xFF;
        bool be = BigEndian;

        if (Endian.U16(s, 0x10, be) != 0x100) throw new ResourceLoadException("SARC version is not 0x0100");
        int headerSize = Endian.U16(s, 4, be);
        if (headerSize != 0x14) throw new ResourceLoadException("SARC header size is not 0x14");

        int sfat = headerSize;
        if (!s.Slice(sfat, 4).SequenceEqual("SFAT"u8) || Endian.U16(s, sfat + 4, be) != 0xC)
            throw Endian.U16(s, sfat + 6, be) == 0 ? new NamesException("bad SFAT block", []) : new ResourceLoadException("bad SFAT block");
        ushort nodeWord = Endian.U16(s, sfat + 6, be);
        if ((nodeWord >> 14 & 3) != 0) throw new ResourceLoadException("SFAT node count has reserved bits set");
        int nodeCount = nodeWord;
        HashMultiplier = Endian.U32(s, sfat + 8, be);
        int nodes = sfat + 0xC; // header size of SFAT is 0xC

        int sfnt = nodes + nodeCount * 0x10;
        if (sfnt + 6 > s.Length || !s.Slice(sfnt, 4).SequenceEqual("SFNT"u8) || Endian.U16(s, sfnt + 4, be) != 8)
            throw new NamesException("bad SFNT block", Nameless(s));
        _nameTable = sfnt + 8;
        _dataOffset = (int)Endian.U32(s, 0xC, be);
        if (_dataOffset < 0) throw new ResourceLoadException("the data offset is outside of the SARC");
        if (_nameTable > _dataOffset) throw new NamesException("SFNT starts past the data offset", Nameless(s));

        uint[] Nameless(ReadOnlySpan<byte> d)
        {
            var hashes = new List<uint>(); for (int i = 0; i < nodeCount && nodes + i * 0x10 + 8 <= d.Length; i++) if (Endian.U32(d, nodes + i * 0x10 + 4, be) == 0) hashes.Add(Endian.U32(d, nodes + i * 0x10, be));
            return hashes.ToArray();
        }

        _entries = new Entry[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            int n = nodes + i * 0x10;
            uint hash = Endian.U32(s, n, be);
            uint attr = Endian.U32(s, n + 4, be);
            int start = (int)Endian.U32(s, n + 8, be);
            int end = (int)Endian.U32(s, n + 0xC, be);
            string? name = null;
            if (attr != 0)
            {
                int off = _nameTable + (int)((attr & 0xFFFFFF) << 2);
                if (off < _dataOffset) name = CString.Read(s, off);
            }
            _entries[i] = new Entry(i, hash, attr, name, start, end);
        }
    }

    /// <summary>The SARC filename hash (signed char accumulation, as the engine does it).</summary>
    public static uint Hash(ReadOnlySpan<byte> name, uint multiplier)
    {
        uint h = 0;
        foreach (byte b in name)
        {
            if (b == 0) break;
            h = unchecked(h * multiplier + (uint)(sbyte)b);
        }
        return h;
    }

    public uint Hash(string name) => Hash(Encoding.UTF8.GetBytes(name), HashMultiplier);

    /// <summary>
    /// Engine-exact path → entry id. Returns -1 when not found. A return &gt;= Count also means
    /// not found: the engine returns the entry count after exhausting a collision run, and
    /// getFileFastImpl_ rejects it.
    /// </summary>
    public int ConvertPathToEntryId(string path) => ConvertPathToEntryId(Encoding.UTF8.GetBytes(path));

    /// <inheritdoc cref="ConvertPathToEntryId(string)"/>
    public int ConvertPathToEntryId(ReadOnlySpan<byte> key)
    {
        uint target = Hash(key, HashMultiplier);
        int count = _entries.Length;
        if (count == 0) return -1; // engine would read node[0] out of bounds here

        int lo = 0, hi = count;
        int mid = count >> 1;
        uint h = _entries[mid].Hash;
        while (h != target)
        {
            int newLo, guard;
            if (target <= h) { guard = hi; hi = mid; newLo = lo; }
            else { guard = lo; newLo = mid; }
            lo = newLo;
            if (guard == mid) return -1;
            mid = (lo + hi) >> 1;
            h = _entries[mid].Hash;
        }

        uint attr = _entries[mid].Attributes;
        if (attr == 0) return mid;

        int i = mid - (int)(attr >> 24) + 1;
        if (i >= count) return i;
        var s = _data.Span;
        for (; i < count; i++)
        {
            if (_entries[i].Hash != target) return -1;
            uint a = _entries[i].Attributes;
            // Engine bounds check compares the raw (unscaled) name offset against the data start.
            if ((long)_dataOffset < (long)_nameTable + (a & 0xFFFFFF)) return -1;
            int off = _nameTable + (int)((a & 0xFFFFFF) << 2);
            if (CString.StrCmp(CString.Bytes(s, off), key) == 0) return i;
        }
        return count;
    }

    /// <summary>getFileFastImpl_: data for an entry id, or false when the id or range is invalid.</summary>
    public bool TryGetFile(int entryId, out ReadOnlyMemory<byte> file)
    {
        file = default;
        if (entryId < 0 || entryId >= _entries.Length) return false;
        var e = _entries[entryId];
        if (e.DataEnd < e.DataStart) return false;
        file = _data.Slice(_dataOffset + e.DataStart, e.DataEnd - e.DataStart);
        return true;
    }

    /// <summary>
    /// The name of a file as a listing of the archive gives it (readDirectoryImpl_, 0x71022290a0): its hash if it has none, and nothing if the name is past the
    /// place of the data (which the exe compares without the step of four that names have).
    /// </summary>
    internal ReadOnlySpan<byte> ListedName(Entry e)
    {
        uint at = e.Attributes & 0xFFFFFF; if (e.Attributes == 0) return Encoding.ASCII.GetBytes(e.Hash.ToString("x8")); if ((uint)_dataOffset < _nameTable + at) return default;
        var s = _data.Span[(int)Math.Min(_nameTable + 4 * at, _data.Length)..]; int end = s.IndexOf((byte)0); return end >= 0 ? s[..end] : throw new ResourceLoadException("a name of the SARC has no end");
    }

    /// <summary>The archive has no names, or no files: 0x7102a46758 turns it down, but knows its files already, and a listing goes on with empty names.</summary>
    internal sealed class NamesException(string message, uint[] nameless) : ResourceLoadException(message)
    {
        /// <summary>Those files that a listing names by their hash. The exe stops when one is read.</summary>
        internal readonly uint[] Nameless = nameless;
    }

    /// <summary>All there is from the start of a file on, for what does not look at the file's size.</summary>
    internal ReadOnlyMemory<byte> From(Entry e) => _dataOffset + (long)(uint)e.DataStart is var at && at <= _data.Length ? _data[(int)at..] : default;

    public bool TryGetFile(string path, out ReadOnlyMemory<byte> file) => TryGetFile(ConvertPathToEntryId(path), out file);

    public bool Contains(string path)
    {
        int id = ConvertPathToEntryId(path);
        return id >= 0 && id < _entries.Length;
    }

    public ReadOnlyMemory<byte> GetFile(string path) =>
        TryGetFile(path, out var f) ? f : throw new ResourceNotFoundException(path, "SARC archive");

    /// <summary>
    /// The largest power of two (at most 0x2000) that divides every member's absolute data offset.
    /// This measures the file. The engine does not read it; tools use it when rebuilding an archive.
    /// </summary>
    public int GetCommonDataAlignment()
    {
        int align = 0x2000;
        foreach (var e in _entries)
            while (align > 1 && ((_dataOffset + e.DataStart) % align) != 0) align >>= 1;
        return align;
    }
}
