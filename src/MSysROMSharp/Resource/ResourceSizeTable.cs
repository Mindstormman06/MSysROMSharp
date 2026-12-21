using System.Text;
using MSysROMSharp.Hashing;
using MSysROMSharp.IO;

namespace MSysROMSharp.Resource;

/// <summary>
/// ares::ResourceSizeTable (RSTB / RESTBL).
///
/// Parse: <c>ares::ResourceSizeTable::initialize</c> (0x7100e51d30) accepts three layouts:
/// <list type="bullet">
///   <item>"RESTBL": crc count u32 @+0x0E, name count u32 @+0x12, entries from +0x16</item>
///   <item>"RSTB": crc count u32 @+0x04, name count u32 @+0x08, entries from +0x0C</item>
///   <item>anything else: the whole buffer is a crc table of (size / 8) entries</item>
/// </list>
/// The crc table holds 8-byte {u32 crc32, u32 size} entries sorted by crc. The name table holds
/// 0xA4-byte {char name[0xA0], s32 size} entries sorted by strcmp. The engine hardcodes the
/// 0xA4 stride and ignores the RESTBL header's name-length field.
///
/// Lookup: <c>ares::ResourceSizeTable::findResourceSize</c> (0x7100d56084) binary searches the
/// crc table first and returns its size if &gt; 0, then searches the name table and returns
/// its size if &gt;= 0, otherwise 0 (not found).
/// </summary>
public sealed class ResourceSizeTable
{
    public const int NameEntrySize = 0xA4;
    public const int NameLength = 0xA0;

    public enum TableFormat { Restbl, Rstb, RawCrc }

    public readonly record struct CrcEntry(uint Crc, int Size);
    public readonly record struct NameEntry(string Name, int Size);

    private readonly CrcEntry[] _crc;
    private readonly NameEntry[] _names;
    private readonly byte[][] _nameBytes;

    public TableFormat Format { get; }
    /// <summary>RESTBL header u32 @+6 (0x01 in TotK); 0 for other formats.</summary>
    public uint Version { get; }
    /// <summary>RESTBL header u32 @+0xA (name field length, 0xA0 in TotK). Not used by the engine.</summary>
    public uint DeclaredNameLength { get; }

    public IReadOnlyList<CrcEntry> CrcEntries => _crc;
    public IReadOnlyList<NameEntry> NameEntries => _names;

    public ResourceSizeTable(ReadOnlySpan<byte> data)
    {
        int crcCount, nameCount, pos;
        if (data.Length >= 0x16 && data[..6].SequenceEqual("RESTBL"u8))
        {
            Format = TableFormat.Restbl;
            Version = Endian.U32LE(data, 6);
            DeclaredNameLength = Endian.U32LE(data, 0xA);
            crcCount = Endian.S32LE(data, 0xE);
            nameCount = Endian.S32LE(data, 0x12);
            pos = 0x16;
        }
        else if (data.Length >= 0xC && data[..4].SequenceEqual("RSTB"u8))
        {
            Format = TableFormat.Rstb;
            crcCount = Endian.S32LE(data, 4);
            nameCount = Endian.S32LE(data, 8);
            pos = 0xC;
        }
        else
        {
            Format = TableFormat.RawCrc;
            crcCount = data.Length >= 8 ? data.Length >> 3 : 0;
            nameCount = 0;
            pos = 0;
        }

        if (crcCount < 0) crcCount = 0;
        if (nameCount < 0) nameCount = 0;

        _crc = new CrcEntry[crcCount];
        for (int i = 0; i < crcCount; i++, pos += 8)
            _crc[i] = new CrcEntry(Endian.U32LE(data, pos), Endian.S32LE(data, pos + 4));

        _names = new NameEntry[nameCount];
        _nameBytes = new byte[nameCount][];
        for (int i = 0; i < nameCount; i++, pos += NameEntrySize)
        {
            var raw = data.Slice(pos, NameLength);
            int len = raw.IndexOf((byte)0);
            if (len < 0) len = NameLength;
            _nameBytes[i] = raw[..len].ToArray();
            _names[i] = new NameEntry(Encoding.UTF8.GetString(_nameBytes[i]), Endian.S32LE(data, pos + NameLength));
        }
    }

    /// <summary>
    /// Engine-exact lookup. <paramref name="resourcePath"/> is the resource name with no
    /// compression extension (e.g. "Pack/Actor/Foo.pack"). Returns 0 if absent.
    /// </summary>
    public int FindResourceSize(string resourcePath)
    {
        byte[] key = Encoding.UTF8.GetBytes(resourcePath);
        uint crc = Crc32.Compute(key);

        // Crc table: the engine's lower-bound style bisection over [0, count-1].
        int count = _crc.Length;
        if (count != 0)
        {
            int lo = 0, hi = count - 1;
            int found = -1;
            if (hi > 0)
            {
                do
                {
                    int mid = (hi + lo) >> 1;
                    uint h = _crc[mid].Crc;
                    if (h == crc) { found = mid; break; }
                    if (h < crc) lo = mid + 1; else hi = mid - 1;
                } while (lo < hi);
            }
            if (found < 0 && lo < count && _crc[lo].Crc == crc) found = lo;
            if (found >= 0 && _crc[found].Size > 0) return _crc[found].Size;
        }

        // Name table.
        int ncount = _names.Length;
        if (ncount != 0)
        {
            int lo = 0, hi = ncount - 1;
            if (hi > 0)
            {
                do
                {
                    int mid = (hi + lo) >> 1;
                    int cmp = CString.StrCmp(_nameBytes[mid], key);
                    if (cmp == 0) return _names[mid].Size >= 0 ? _names[mid].Size : 0;
                    if (cmp < 0) lo = mid + 1; else hi = mid - 1;
                } while (lo < hi);
            }
            if (lo < ncount && CString.StrCmp(_nameBytes[lo], key) == 0 && _names[lo].Size >= 0)
                return _names[lo].Size;
        }
        return 0;
    }

    /// <summary>
    /// The alignment term of <c>ares::System::prepareSize</c> (0x710087f938). With
    /// <c>u = max(|a|, 0x20)</c>: uncompressed loads use <c>a &lt; 0 ? -u : u</c>, compressed loads
    /// use <c>a &lt; 0x21 ? 0x20 : a</c>. <c>a</c> is the request alignment, which
    /// ares::ResourceMgr::scheduleLoadFile defaults to the factory's +0x7c (8 for plain sead factories).
    /// </summary>
    public static int AlignTerm(int alignment, bool compressed)
    {
        if (compressed) return alignment < 0x21 ? 0x20 : alignment;
        uint u = alignment < 0 ? (uint)-alignment : (uint)alignment;
        if (u < 0x21) u = 0x20;
        return alignment < 0 ? -(int)u : (int)u;
    }

    /// <summary>
    /// The heap size prepareSize derives from an RSTB hit: <c>alignTerm + rstbSize + 8</c>.
    /// Returns 0 when <paramref name="rstbSize"/> is 0 (no entry).
    /// </summary>
    public static int AllocationSizeFromEntry(int rstbSize, int alignTerm) => rstbSize == 0 ? 0 : alignTerm + rstbSize + 8;
}
