using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.IO;

/// <summary>
/// Endian-aware primitive reads over spans. The engine reads every multi-byte field through
/// sead's cConvFuncTable (SARC) or inline byte swaps (BYML), so the parsers here take an explicit
/// <c>bigEndian</c> flag instead of assuming little endian.
/// </summary>
public static class Endian
{
    public static ushort U16(ReadOnlySpan<byte> s, int offset, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(s[offset..]) : BinaryPrimitives.ReadUInt16LittleEndian(s[offset..]);

    public static uint U32(ReadOnlySpan<byte> s, int offset, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(s[offset..]) : BinaryPrimitives.ReadUInt32LittleEndian(s[offset..]);

    public static int S32(ReadOnlySpan<byte> s, int offset, bool bigEndian) => unchecked((int)U32(s, offset, bigEndian));

    public static ulong U64(ReadOnlySpan<byte> s, int offset, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(s[offset..]) : BinaryPrimitives.ReadUInt64LittleEndian(s[offset..]);

    public static uint U32LE(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(s[offset..]);

    public static int S32LE(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadInt32LittleEndian(s[offset..]);

    public static ushort U16LE(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(s[offset..]);

    public static long S64LE(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadInt64LittleEndian(s[offset..]);
}

/// <summary>
/// C-string helpers that follow sead's string limits: sead::SafeString scans at most
/// 0x400000 characters (cMaximumLength) before giving up.
/// </summary>
public static class CString
{
    public const int SeadMaximumLength = 0x400000;

    /// <summary>Length of the NUL-terminated string at <paramref name="offset"/> (capped like sead).</summary>
    public static int Length(ReadOnlySpan<byte> s, int offset)
    {
        if ((uint)offset >= (uint)s.Length) return 0;
        var tail = s[offset..];
        int max = Math.Min(tail.Length, SeadMaximumLength);
        int n = tail[..max].IndexOf((byte)0);
        return n < 0 ? max : n;
    }

    public static ReadOnlySpan<byte> Bytes(ReadOnlySpan<byte> s, int offset) => s.Slice(offset, Length(s, offset));

    /// <summary>Decodes as UTF-8 (TotK paths and keys are ASCII; message strings are not read here).</summary>
    public static string Read(ReadOnlySpan<byte> s, int offset) => Encoding.UTF8.GetString(Bytes(s, offset));

    /// <summary>C strcmp: compares as unsigned bytes and returns the sign of the first difference.</summary>
    public static int StrCmp(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            int d = a[i] - b[i];
            if (d != 0) return d;
        }
        // The shorter string's NUL terminator (0) compares below any remaining byte.
        if (a.Length == b.Length) return 0;
        return a.Length < b.Length ? -b[n] : a[n];
    }
}
